"""Phase 1 - Public eye datasets -> one grayscale array + metadata with leakage-free splits.

Datasets (both public, downloaded into data/raw/):
  MRL Eye Dataset  data/raw/mrlEyes_2018_01/   84,898 near-infrared eye crops, 37 subjects, labelled glasses /
                   reflections / lighting.  File name: s0001_00001_0_0_0_0_0_01.png
                   (subject, image id, gender, glasses, eye state 0=closed 1=open, reflections, lighting, sensor)
  CEW (Closed Eyes in the Wild)  data/raw/cew/{closed,open}{Left,Right}Eyes/   4,846 visible-light eye
                   crops (24x24) from in-the-wild photos: varied people, poses, lighting and image quality.

Splits: MRL by subject (5 val, 5 test subjects, chosen for balance); CEW by source face (left and right eye of
the same face always stay in the same split), 70 / 15 / 15.

Outputs (data/processed/):
  images.npy   uint8 [N, 96, 96]   (models resize to their own input size on the GPU)
  meta.csv     dataset, subject/group, labels, split, label_closed (1 = eye closed)
  split.json   subjects / groups of each split
  samples.png  random MRL and CEW images with labels
"""
import argparse
import json
import random
import re
from concurrent.futures import ThreadPoolExecutor

import cv2
import numpy as np
import pandas as pd
from tqdm import tqdm

from common import DATA_PROCESSED, DATA_RAW, DATA_RAW_CEW, STORE_SIZE

FIELDS = ["subject", "image_id", "gender", "glasses", "eye_state", "reflections", "lighting", "sensor"]
CEW_FOLDERS = {"closedLeftEyes": 1, "closedRightEyes": 1, "openLeftEyes": 0, "openRightEyes": 0}


def parse_mrl(path):
    parts = path.stem.split("_")
    if len(parts) != 8:
        raise ValueError(f"Unexpected MRL file name: {path.name}")
    row = dict(zip(FIELDS, parts))
    for key in FIELDS[2:]:
        row[key] = int(row[key])
    row["image_id"] = int(row["image_id"])
    row["path"] = "mrl/" + str(path.relative_to(DATA_RAW)).replace("\\", "/")
    row["dataset"] = "mrl"
    row["label_closed"] = 1 - row["eye_state"]
    return row


def parse_cew(path, closed):
    # closed_eye_0001.jpg_face_1_L.jpg -> group "closed_eye_0001.jpg_face_1" (left/right eye of one face)
    group = re.sub(r"_[LR]$", "", path.stem)
    return {"subject": "cew_" + group, "image_id": -1, "gender": -1, "glasses": -1, "eye_state": 1 - closed,
            "reflections": -1, "lighting": -1, "sensor": -1, "dataset": "cew", "label_closed": closed,
            "path": "cew/" + path.parent.name + "/" + path.name}


def load_image(path):
    img = cv2.imread(str(path), cv2.IMREAD_GRAYSCALE)
    if img is None:
        raise IOError(f"Cannot read {path}")
    interp = cv2.INTER_AREA if min(img.shape) >= STORE_SIZE else cv2.INTER_CUBIC
    return cv2.resize(img, (STORE_SIZE, STORE_SIZE), interpolation=interp)


def choose_mrl_split(meta, n_val, n_test, seed, attempts=5000):
    """MRL subjects differ a lot (image count, lighting, closed ratio), so many random subject splits are scored
    and the most balanced one is kept: val/test close to 50 % closed, at least ~30 % good light, some glasses
    wearers, and 6-15 % of the images each."""
    counts = meta.groupby("subject").agg(n=("path", "size"), closed=("label_closed", "sum"),
                                         good=("lighting", "sum"), glasses=("glasses", "sum"))
    subjects = sorted(counts.index)
    total = counts["n"].sum()

    def score(group):
        g = counts.loc[group].sum()
        closed, good, glasses, share = g["closed"] / g["n"], g["good"] / g["n"], g["glasses"] / g["n"], g["n"] / total
        return (abs(closed - 0.5) * 2 + max(0.0, 0.3 - good) * 3 + (0 if glasses > 0.05 else 1)
                + max(0.0, 0.06 - share) * 10 + max(0.0, share - 0.15) * 10)

    rng = random.Random(seed)
    best = None
    for _ in range(attempts):
        shuffled = subjects[:]
        rng.shuffle(shuffled)
        test, val, train = shuffled[:n_test], shuffled[n_test:n_test + n_val], shuffled[n_test + n_val:]
        s = score(test) + score(val)
        if best is None or s < best[0]:
            best = (s, train, val, test)
    return {"train": sorted(best[1]), "val": sorted(best[2]), "test": sorted(best[3]), "balance_score": round(float(best[0]), 4)}


def choose_group_split(groups, seed, val=0.15, test=0.15):
    groups = sorted(groups)
    random.Random(seed).shuffle(groups)
    n_test, n_val = round(len(groups) * test), round(len(groups) * val)
    return {"test": sorted(groups[:n_test]), "val": sorted(groups[n_test:n_test + n_val]),
            "train": sorted(groups[n_test + n_val:])}


def save_samples(images, meta, out_path, seed=0):
    rng = np.random.default_rng(seed)
    picks = list(rng.choice(np.flatnonzero(meta.dataset == "mrl"), 16, replace=False)) + \
        list(rng.choice(np.flatnonzero(meta.dataset == "cew"), 16, replace=False))
    cell = 96
    grid = np.zeros((4 * (cell + 18), 8 * cell), np.uint8)
    for k, i in enumerate(picks):
        r, c = divmod(k, 8)
        y = r * (cell + 18)
        grid[y:y + cell, c * cell:(c + 1) * cell] = images[i]
        label = ("CLOSED" if meta.label_closed.iloc[i] else "open") + " " + meta.dataset.iloc[i]
        cv2.putText(grid, label, (c * cell + 4, y + cell + 13), cv2.FONT_HERSHEY_SIMPLEX, 0.38, 255, 1, cv2.LINE_AA)
    cv2.imwrite(str(out_path), grid)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--val-subjects", type=int, default=5)
    ap.add_argument("--test-subjects", type=int, default=5)
    ap.add_argument("--seed", type=int, default=42)
    ap.add_argument("--threads", type=int, default=12)
    args = ap.parse_args()

    if not DATA_RAW.exists():
        raise SystemExit(f"MRL not found at {DATA_RAW}. Download and extract mrlEyes_2018_01.zip first.")
    rows, files = [], []
    mrl_files = sorted(DATA_RAW.rglob("*.png"))
    rows += [parse_mrl(p) for p in mrl_files]
    files += mrl_files
    print(f"[1/4] MRL: {len(mrl_files):,} images")
    if DATA_RAW_CEW.exists():
        n = 0
        for folder, closed in CEW_FOLDERS.items():
            for p in sorted((DATA_RAW_CEW / folder).glob("*.jpg")):
                rows.append(parse_cew(p, closed))
                files.append(p)
                n += 1
        print(f"      CEW: {n:,} images")
    else:
        print(f"      CEW not found at {DATA_RAW_CEW} (training continues with MRL only)")
    meta = pd.DataFrame(rows)

    print(f"[2/4] Loading and resizing to {STORE_SIZE}x{STORE_SIZE} grayscale ({args.threads} threads)")
    images = np.empty((len(files), STORE_SIZE, STORE_SIZE), np.uint8)
    with ThreadPoolExecutor(args.threads) as pool:
        for i, img in enumerate(tqdm(pool.map(load_image, files, chunksize=256), total=len(files), unit="img")):
            images[i] = img

    print("[3/4] Splitting (MRL by subject, CEW by face; nothing shared between splits)")
    mrl = meta[meta.dataset == "mrl"]
    mrl_split = choose_mrl_split(mrl, args.val_subjects, args.test_subjects, args.seed)
    split_of = {s: name for name in ("train", "val", "test") for s in mrl_split[name]}
    split = {"mrl": mrl_split, "seed": args.seed}
    if (meta.dataset == "cew").any():
        cew_split = choose_group_split(meta.loc[meta.dataset == "cew", "subject"].unique().tolist(), args.seed)
        split_of.update({g: name for name in ("train", "val", "test") for g in cew_split[name]})
        split["cew"] = {k: len(v) for k, v in cew_split.items()}
    meta["split"] = meta["subject"].map(split_of)

    DATA_PROCESSED.mkdir(parents=True, exist_ok=True)
    np.save(DATA_PROCESSED / "images.npy", images)
    meta.to_csv(DATA_PROCESSED / "meta.csv", index=False)
    (DATA_PROCESSED / "split.json").write_text(json.dumps(split, indent=2), encoding="utf-8")
    save_samples(images, meta, DATA_PROCESSED / "samples.png")

    print("[4/4] Summary")
    summary = meta.groupby(["dataset", "split"]).agg(
        images=("path", "size"), groups=("subject", "nunique"),
        closed_pct=("label_closed", lambda s: round(100 * s.mean(), 1))).reindex(
        [(d, s) for d in ("mrl", "cew") for s in ("train", "val", "test")]).dropna()
    print(summary.to_string())
    print(f"\nSaved to {DATA_PROCESSED}")
    print("Next: python train.py --model effnet")


if __name__ == "__main__":
    main()
