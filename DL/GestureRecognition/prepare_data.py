"""Turn the HaGRIDv2 landmark annotations into compact landmark arrays.

Input : data/hagrid/annotations.zip  (HaGRIDv2 "annotations_with_landmarks", ~720 MB, no images needed)
Output: data/processed/{train,val,test}.npz with
          points (N, 21, 2) float32 - landmarks in normalised image coordinates (x right, y down)
          labels (N,)       int64   - index into common.CLASSES
          source (N,)       str     - original HaGRID label (for per-gesture error analysis)

Every annotated hand is a sample: the gesture hand carries the gesture label and the other hand in
the frame is "no_gesture". HaGRID's own train / val / test split is kept (it is split by person).

    python prepare_data.py [--none-per-label 2500] [--seed 0]
"""
from __future__ import annotations

import argparse
import json
import zipfile
from collections import Counter

import numpy as np

from common import CLASSES, HAGRID_ZIP, LABEL_TO_CLASS, PROCESSED


def load_split(archive: zipfile.ZipFile, split: str, none_per_label: int, rng: np.random.Generator):
    points, labels, sources = [], [], []
    files = sorted(n for n in archive.namelist()
                   if n.startswith(f"annotations/{split}/") and n.endswith(".json") and "checkpoint" not in n)
    for name in files:
        records = json.loads(archive.read(name))
        per_file = Counter()
        hands = []
        for record in records.values():
            for label, landmarks in zip(record.get("labels", []), record.get("hand_landmarks", [])):
                game_class = LABEL_TO_CLASS.get(label)
                if game_class is None or not landmarks or len(landmarks) != 21:
                    continue
                hands.append((np.asarray(landmarks, dtype=np.float32), label, game_class))
        # "none" comes from ~25 HaGRID gestures: keep a slice of each so no single pose dominates.
        rng.shuffle(hands)
        for pts, label, game_class in hands:
            if game_class == "none" and per_file[label] >= none_per_label:
                continue
            per_file[label] += 1
            points.append(pts)
            labels.append(CLASSES.index(game_class))
            sources.append(label)
        print(f"  {split:5s} {name.rsplit('/', 1)[-1]:24s} kept {sum(per_file.values()):6d}")
    return np.stack(points), np.asarray(labels, dtype=np.int64), np.asarray(sources)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--none-per-label", type=int, default=2500,
                        help="cap per HaGRID label feeding the 'none' class (train); val/test use a fifth")
    parser.add_argument("--seed", type=int, default=0)
    args = parser.parse_args()

    if not HAGRID_ZIP.exists():
        raise SystemExit(f"Missing {HAGRID_ZIP}. See README.md for the download command.")
    PROCESSED.mkdir(parents=True, exist_ok=True)
    rng = np.random.default_rng(args.seed)
    with zipfile.ZipFile(HAGRID_ZIP) as archive:
        for split in ("train", "val", "test"):
            cap = args.none_per_label if split == "train" else max(1, args.none_per_label // 5)
            points, labels, sources = load_split(archive, split, cap, rng)
            np.savez_compressed(PROCESSED / f"{split}.npz", points=points, labels=labels, sources=sources)
            counts = {CLASSES[i]: int((labels == i).sum()) for i in range(len(CLASSES))}
            print(f"{split}: {len(labels)} hands {counts}")


if __name__ == "__main__":
    main()
