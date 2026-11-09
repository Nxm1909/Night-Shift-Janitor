"""Phase 3 - Evaluate trained runs on the held-out test sets and compare them.

For every run:
  * MRL test (5 unseen subjects): accuracy / precision / recall / F1 / AUC, broken down by lighting, glasses, reflections
  * CEW test (unseen faces, visible-light in-the-wild photos)
  * Robustness benchmark: the same test images under controlled conditions (dark, very dark, glare, glasses,
    narrow eye, head angle, low resolution, blur, noise) -> F1 per condition (MRL and CEW pooled)
  * CPU latency per frame (two eyes)
Writes runs/<name>/metrics.json, report.md, confusion.png; with several runs also runs/comparison.md.

Examples:
  python evaluate.py --run effnet_ft
  python evaluate.py --run cnn --run cnn_v2 --run effnet --run effnet_ft
"""
import argparse
import json
import time

import numpy as np
import torch
from sklearn.metrics import confusion_matrix, f1_score, precision_score, recall_score, roc_auc_score

from common import RUNS
from data import CORRUPTIONS, load_processed, split_indices
from models import build_model, count_parameters
from train import predict

GROUPS = {
    "lighting": {0: "bad light", 1: "good light"},
    "glasses": {0: "no glasses", 1: "glasses"},
    "reflections": {0: "no reflection", 1: "low reflection", 2: "high reflection"},
}


def metrics(y, probs, threshold):
    pred = probs >= threshold
    return {
        "images": int(len(y)),
        "accuracy": float((pred == y).mean()),
        "precision": float(precision_score(y, pred, zero_division=0)),
        "recall": float(recall_score(y, pred, zero_division=0)),
        "f1": float(f1_score(y, pred, zero_division=0)),
        "auc": float(roc_auc_score(y, probs)) if len(np.unique(y)) > 1 else float("nan"),
    }


def plot_confusion(cm, out_path, title):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt

    fig, ax = plt.subplots(figsize=(4.2, 3.8))
    ax.imshow(cm, cmap="Blues")
    labels = ["open", "closed"]
    ax.set_xticks([0, 1], labels)
    ax.set_yticks([0, 1], labels)
    ax.set_xlabel("predicted")
    ax.set_ylabel("true")
    ax.set_title(title)
    for i in range(2):
        for j in range(2):
            ax.text(j, i, f"{cm[i, j]:,}", ha="center", va="center", color="white" if cm[i, j] > cm.max() / 2 else "black")
    fig.tight_layout()
    fig.savefig(out_path, dpi=130)
    plt.close(fig)


def latency(model, size, runs=200):
    """CPU milliseconds to classify one frame (two eye crops), single thread like the live pipeline's ONNX run."""
    x = torch.rand(2, 1, size, size)
    model = model.cpu().eval()
    threads = torch.get_num_threads()
    torch.set_num_threads(4)
    with torch.no_grad():
        for _ in range(20):
            model(x)
        t0 = time.perf_counter()
        for _ in range(runs):
            model(x)
    torch.set_num_threads(threads)
    return (time.perf_counter() - t0) / runs * 1000


def evaluate_run(name, images_gpu, meta, labels, tta):
    run_dir = RUNS / name
    ckpt = torch.load(run_dir / "best.pt", map_location="cpu", weights_only=False)
    model = build_model(ckpt["model"], pretrained=False)
    model.load_state_dict(ckpt["state_dict"])
    size = ckpt.get("input_size", model.input_size)
    threshold = ckpt["threshold"]
    device = images_gpu.device
    model = model.to(device)
    amp = torch.bfloat16 if device.type == "cuda" and torch.cuda.is_bf16_supported() else None

    train_args = ckpt.get("args", {})
    result = {"run": name, "model": ckpt["model"], "parameters": count_parameters(model), "input_size": size,
              "best_epoch": ckpt["epoch"], "threshold": threshold,
              "trained_on_cew": "cew_repeat" in train_args and not train_args.get("no_cew", False),
              "tta": tta, "datasets": {}, "by_group": {}, "robustness": {}}

    mrl_test = split_indices(meta, "test", dataset="mrl")
    cew_test = split_indices(meta, "test", dataset="cew")
    probs_mrl = predict(model, images_gpu, mrl_test, device, amp, size, tta=tta)
    result["datasets"]["mrl"] = metrics(labels[mrl_test], probs_mrl, threshold)
    if len(cew_test):
        probs_cew = predict(model, images_gpu, cew_test, device, amp, size, tta=tta)
        result["datasets"]["cew"] = metrics(labels[cew_test], probs_cew, threshold)

    test_meta = meta.iloc[mrl_test].reset_index(drop=True)
    for column, names in GROUPS.items():
        for value, label in names.items():
            mask = (test_meta[column] == value).to_numpy()
            if mask.sum() > 0:
                result["by_group"][label] = metrics(labels[mrl_test][mask], probs_mrl[mask], threshold)

    pooled = np.concatenate([mrl_test, cew_test])
    for kind in CORRUPTIONS:
        p = predict(model, images_gpu, pooled, device, amp, size, corruption=kind, tta=tta)
        # equal weight for both datasets: mean of the two F1 scores
        f1s = [f1_score(labels[idx], p[sl] >= threshold, zero_division=0)
               for idx, sl in ((mrl_test, slice(0, len(mrl_test))), (cew_test, slice(len(mrl_test), None))) if len(idx)]
        result["robustness"][kind] = float(np.mean(f1s))
    result["robustness_mean"] = float(np.mean([v for k, v in result["robustness"].items() if k != "clean"]))

    cm = confusion_matrix(np.concatenate([labels[mrl_test], labels[cew_test]]),
                          np.concatenate([probs_mrl, probs_cew if len(cew_test) else []]) >= threshold)
    result["confusion_matrix"] = cm.tolist()
    plot_confusion(cm, run_dir / "confusion.png", f"{name} test (MRL+CEW), t={threshold}")
    result["latency_ms_cpu"] = latency(model, size)

    (run_dir / "metrics.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
    write_report(result, run_dir / "report.md")
    return result


def fmt(m):
    return (f"{m['images']:>7,} | {100 * m['accuracy']:6.2f}% | {m['precision']:.4f} | {m['recall']:.4f} | "
            f"{m['f1']:.4f} | {m['auc']:.4f}")


def write_report(r, path):
    lines = [f"# Test report: {r['run']} ({r['model']}, {r['parameters']:,} params, input {r['input_size']})", "",
             f"Decision threshold (tuned on validation): {r['threshold']}" + ("  · flip TTA" if r["tta"] else ""), "",
             "| Test set | Images | Accuracy | Precision | Recall | F1 | AUC |", "|---|---|---|---|---|---|---|"]
    for d, m in r["datasets"].items():
        lines.append(f"| **{d.upper()}** | " + fmt(m) + " |")
    for label, m in r["by_group"].items():
        lines.append(f"| MRL · {label} | " + fmt(m) + " |")
    lines += ["", "## Robustness (F1, mean of MRL and CEW test sets under each condition)", "",
              "| " + " | ".join(CORRUPTIONS) + " | mean (non-clean) |", "|" + "---|" * (len(CORRUPTIONS) + 1),
              "| " + " | ".join(f"{r['robustness'][k]:.4f}" for k in CORRUPTIONS) + f" | **{r['robustness_mean']:.4f}** |", "",
              f"CPU latency per frame (2 eyes): {r['latency_ms_cpu']:.2f} ms", "",
              f"Confusion matrix (MRL+CEW test; rows true open/closed, columns predicted): {r['confusion_matrix']}"]
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def comparison_table(results):
    head = ["Run", "Model", "Params", "MRL F1", "CEW F1", "Good light", "Glasses"] + [k for k in CORRUPTIONS if k != "clean"] + ["Robust mean", "CPU ms"]
    rows = []
    for r in results:
        cew = r["datasets"].get("cew", {}).get("f1", float("nan"))
        rows.append([r["run"], r["model"], f"{r['parameters'] / 1e6:.2f}M", f"{r['datasets']['mrl']['f1']:.4f}", f"{cew:.4f}",
                     f"{r['by_group'].get('good light', {}).get('f1', float('nan')):.4f}",
                     f"{r['by_group'].get('glasses', {}).get('f1', float('nan')):.4f}"]
                    + [f"{r['robustness'][k]:.3f}" for k in CORRUPTIONS if k != "clean"]
                    + [f"{r['robustness_mean']:.4f}", f"{r['latency_ms_cpu']:.1f}"])
    return head, rows


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--run", action="append", required=True, help="run folder under runs/ (repeatable)")
    ap.add_argument("--tta", action="store_true", help="average predictions of the image and its mirror")
    args = ap.parse_args()

    images, meta = load_processed()
    labels = meta["label_closed"].to_numpy()
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    images_gpu = torch.from_numpy(images).to(device)
    results = []
    for name in args.run:
        print(f"Evaluating {name} ...")
        results.append(evaluate_run(name, images_gpu, meta, labels, args.tta))

    for r in results:
        print("=" * 96)
        print(f" {r['run']} ({r['model']}, {r['parameters']:,} params, input {r['input_size']}) | threshold {r['threshold']} | "
              f"CPU {r['latency_ms_cpu']:.2f} ms/frame")
        print("=" * 96)
        print(f"{'test set':<22} | {'images':>7} | {'acc':>7} | {'prec':>6} | {'recall':>6} | {'F1':>6} | {'AUC':>6}")
        for d, m in r["datasets"].items():
            print(f"{d.upper():<22} | " + fmt(m))
        for label, m in r["by_group"].items():
            print(f"{'MRL ' + label:<22} | " + fmt(m))
        print("robustness F1: " + "  ".join(f"{k} {v:.3f}" for k, v in r["robustness"].items())
              + f"  | mean {r['robustness_mean']:.4f}")
        print(f"saved: {RUNS / r['run'] / 'report.md'}\n")

    if len(results) > 1:
        head, rows = comparison_table(results)
        md = ["# Model comparison (test sets, unseen people)", "", "| " + " | ".join(head) + " |",
              "|" + "---|" * len(head)] + ["| " + " | ".join(row) + " |" for row in rows]
        (RUNS / "comparison.md").write_text("\n".join(md) + "\n", encoding="utf-8")
        widths = [max(len(h), *(len(row[i]) for row in rows)) for i, h in enumerate(head)]
        print("Comparison")
        print(" | ".join(h.ljust(w) for h, w in zip(head, widths)))
        for row in rows:
            print(" | ".join(c.ljust(w) for c, w in zip(row, widths)))
        print(f"\nsaved: {RUNS / 'comparison.md'}")


if __name__ == "__main__":
    main()
