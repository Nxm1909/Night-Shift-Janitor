"""Retrain the gesture MLP with low-light robustness and write report charts.

    python train_v2.py                 # train, evaluate, charts -> runs/<timestamp>-v2/
    python train_v2.py --promote       # also copy the model to models/gesture_mlp.pt (then run export_onnx.py --unity)

In a dark room BlazeHand still finds the hand, but its 21 landmarks get noisy (fingertips jump the most). The classifier
never sees pixels, so low light reaches it only as landmark noise. This run trains on that noise (stronger jitter, extra
fingertip jitter) and measures accuracy as the noise grows, against the current model.
"""
from __future__ import annotations

import argparse
import json
import shutil
import time

import numpy as np
import torch
import torch.nn.functional as F

from common import CLASSES, MODELS, PROCESSED, RUNS, canonicalize, rule_baseline
from train import GestureMLP, augment, canonicalize_torch, confusion, macro_f1

LABELS_VI = ["Khác", "Mở", "Nắm", "Chụm"]
TIPS = [4, 8, 12, 16, 20]
NOISE_LEVELS = [0.0, 0.02, 0.04, 0.06, 0.08, 0.10, 0.12, 0.15]


def lowlight_noise(p: torch.Tensor, sigma: torch.Tensor) -> torch.Tensor:
    """Landmark noise of a dim, grainy frame: Gaussian jitter scaled by palm length, fingertips 1.6x."""
    scale = (p[:, 9] - p[:, 0]).norm(dim=-1).clamp_min(1e-6)
    s = (sigma * scale)[:, None, None]
    w = torch.ones(p.shape[1], device=p.device)
    w[TIPS] = 1.6
    return p + torch.randn_like(p) * s * w[None, :, None]


def train_augment(points: torch.Tensor, p_dark: float, max_sigma: float) -> torch.Tensor:
    p = augment(points)
    b = len(p)
    dark = torch.rand(b, device=p.device) < p_dark
    sigma = torch.empty(b, device=p.device).uniform_(0.02, max_sigma) * dark
    return lowlight_noise(p, sigma)


@torch.no_grad()
def evaluate(model, x: np.ndarray, y: np.ndarray, device, weights=None):
    model.eval()
    logits = []
    for i in range(0, len(x), 16384):
        logits.append(model(torch.from_numpy(x[i:i + 16384]).to(device)))
    logits = torch.cat(logits)
    yt = torch.from_numpy(y).to(device).long()
    loss = F.cross_entropy(logits, yt, weight=weights).item()
    pred = logits.argmax(-1).cpu().numpy()
    return loss, pred


@torch.no_grad()
def noisy_features(points: np.ndarray, sigma: float, seed: int, device) -> np.ndarray:
    g = torch.Generator(device=device).manual_seed(seed)
    p = torch.from_numpy(points).to(device)
    scale = (p[:, 9] - p[:, 0]).norm(dim=-1).clamp_min(1e-6)
    w = torch.ones(21, device=device)
    w[TIPS] = 1.6
    noise = torch.randn(p.shape, generator=g, device=device) * (sigma * scale)[:, None, None] * w[None, :, None]
    return canonicalize_torch(p + noise).cpu().numpy()


def load_model(path, device):
    ck = torch.load(path, map_location=device)
    m = GestureMLP(tuple(ck["hidden"]), ck.get("dropout", 0.2)).to(device)
    m.load_state_dict(ck["state_dict"])
    m.eval()
    return m


def per_class(conf: np.ndarray):
    tp = np.diag(conf).astype(float)
    prec = tp / np.maximum(conf.sum(0), 1)
    rec = tp / np.maximum(conf.sum(1), 1)
    f1 = 2 * prec * rec / np.maximum(prec + rec, 1e-9)
    return prec, rec, f1


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--epochs", type=int, default=60)
    ap.add_argument("--patience", type=int, default=12)
    ap.add_argument("--batch", type=int, default=2048)
    ap.add_argument("--lr", type=float, default=2e-3)
    ap.add_argument("--hidden", type=int, nargs="+", default=[128, 64])
    ap.add_argument("--dropout", type=float, default=0.2)
    ap.add_argument("--p-dark", type=float, default=0.5)
    ap.add_argument("--max-sigma", type=float, default=0.12)
    ap.add_argument("--seed", type=int, default=0)
    ap.add_argument("--promote", action="store_true")
    args = ap.parse_args()

    torch.manual_seed(args.seed)
    np.random.seed(args.seed)
    device = "cuda" if torch.cuda.is_available() else "cpu"
    data = {s: np.load(PROCESSED / f"{s}.npz") for s in ("train", "val", "test")}
    train_points = torch.from_numpy(data["train"]["points"]).to(device)
    train_labels = torch.from_numpy(data["train"]["labels"]).to(device).long()
    val_x, val_y = canonicalize(data["val"]["points"]), data["val"]["labels"]
    val_noisy = noisy_features(data["val"]["points"], 0.08, 1, device)
    test_x, test_y = canonicalize(data["test"]["points"]), data["test"]["labels"]
    sub = np.random.default_rng(0).choice(len(data["train"]["labels"]), 50000, replace=False)
    train_eval_x, train_eval_y = canonicalize(data["train"]["points"][sub]), data["train"]["labels"][sub]

    counts = np.bincount(data["train"]["labels"], minlength=len(CLASSES))
    weights = torch.tensor(counts.sum() / (len(CLASSES) * counts), dtype=torch.float32, device=device)
    model = GestureMLP(tuple(args.hidden), args.dropout).to(device)
    opt = torch.optim.AdamW(model.parameters(), lr=args.lr, weight_decay=1e-4)
    steps_per_epoch = (len(train_labels) + args.batch - 1) // args.batch
    sched = torch.optim.lr_scheduler.OneCycleLR(opt, max_lr=args.lr, total_steps=args.epochs * steps_per_epoch)

    run = RUNS / (time.strftime("%Y%m%d-%H%M%S") + "-v2")
    charts = run / "charts"
    charts.mkdir(parents=True, exist_ok=True)
    best_f1, best_epoch, since_best, history = -1.0, 0, 0, []
    started = time.time()
    for epoch in range(1, args.epochs + 1):
        model.train()
        order = torch.randperm(len(train_labels), device=device)
        tot_loss, tot_ok = 0.0, 0
        for i in range(0, len(order), args.batch):
            idx = order[i:i + args.batch]
            x = canonicalize_torch(train_augment(train_points[idx], args.p_dark, args.max_sigma))
            out = model(x)
            loss = F.cross_entropy(out, train_labels[idx], weight=weights, label_smoothing=0.05)
            opt.zero_grad(set_to_none=True)
            loss.backward()
            opt.step()
            sched.step()
            tot_loss += loss.item() * len(idx)
            tot_ok += (out.argmax(-1) == train_labels[idx]).sum().item()
        val_loss, val_pred = evaluate(model, val_x, val_y, device, weights)
        train_eval_loss, train_eval_pred = evaluate(model, train_eval_x, train_eval_y, device, weights)
        _, noisy_pred = evaluate(model, val_noisy, val_y, device, weights)
        vconf = confusion(val_y, val_pred)
        rec = {"epoch": epoch, "train_loss": train_eval_loss, "train_acc": float((train_eval_pred == train_eval_y).mean()),
               "train_loss_augmented": tot_loss / len(order), "train_acc_augmented": tot_ok / len(order),
               "val_loss": val_loss, "val_acc": float((val_pred == val_y).mean()), "val_macro_f1": macro_f1(vconf),
               "val_noisy_acc": float((noisy_pred == val_y).mean())}
        history.append(rec)
        print(f"epoch {epoch:3d}  train_loss {rec['train_loss']:.4f}  val_loss {val_loss:.4f}  "
              f"val_acc {rec['val_acc']:.4f}  val_F1 {rec['val_macro_f1']:.4f}  val_noisy_acc {rec['val_noisy_acc']:.4f}")
        score = rec["val_macro_f1"] + rec["val_noisy_acc"]   # clean quality + low-light robustness
        if score > best_f1:
            best_f1, best_epoch, since_best = score, epoch, 0
            torch.save({"state_dict": model.state_dict(), "hidden": args.hidden, "dropout": args.dropout,
                        "classes": CLASSES}, run / "best.pt")
        else:
            since_best += 1
            if since_best >= args.patience:
                print(f"early stop at epoch {epoch} (best {best_epoch})")
                break
    train_seconds = time.time() - started

    model = load_model(run / "best.pt", device)
    old = load_model(MODELS / "gesture_mlp.pt", device)
    _, test_pred = evaluate(model, test_x, test_y, device)
    _, old_pred = evaluate(old, test_x, test_y, device)
    tconf, oconf = confusion(test_y, test_pred), confusion(test_y, old_pred)
    rconf = confusion(test_y, rule_baseline(test_x))

    robust = {"levels": NOISE_LEVELS, "new": [], "old": [], "new_f1": [], "old_f1": []}
    for s in NOISE_LEVELS:
        accs = {"new": [], "old": []}
        f1s = {"new": [], "old": []}
        for seed in range(3):
            xf = noisy_features(data["test"]["points"], s, 100 + seed, device)
            for name, m in (("new", model), ("old", old)):
                _, pr = evaluate(m, xf, test_y, device)
                accs[name].append(float((pr == test_y).mean()))
                f1s[name].append(macro_f1(confusion(test_y, pr)))
        for name in ("new", "old"):
            robust[name].append(float(np.mean(accs[name])))
            robust[name + "_f1"].append(float(np.mean(f1s[name])))

    def summary(conf):
        p, r, f = per_class(conf)
        return {"accuracy": float(np.trace(conf) / conf.sum()), "macro_f1": float(f.mean()),
                "precision": dict(zip(CLASSES, map(float, p))), "recall": dict(zip(CLASSES, map(float, r))),
                "f1": dict(zip(CLASSES, map(float, f))), "confusion": conf.tolist()}

    train_x_eval = canonicalize(data["train"]["points"])
    _, train_pred = evaluate(model, train_x_eval, data["train"]["labels"], device)
    _, val_pred = evaluate(model, val_x, val_y, device)
    metrics = {"args": vars(args), "parameters": sum(p.numel() for p in model.parameters()),
               "train_seconds": round(train_seconds, 1), "epochs_run": len(history), "best_epoch": best_epoch,
               "train": summary(confusion(data["train"]["labels"], train_pred)),
               "val": summary(confusion(val_y, val_pred)),
               "test_new": summary(tconf), "test_old": summary(oconf), "test_rule": summary(rconf),
               "lowlight_robustness": robust, "history": history}
    (run / "metrics.json").write_text(json.dumps(metrics, indent=2), encoding="utf-8")
    make_charts(charts, history, best_epoch, metrics)

    print(json.dumps({k: metrics[k] for k in ("parameters", "train_seconds", "epochs_run", "best_epoch")}))
    for k in ("train", "val", "test_new", "test_old", "test_rule"):
        print(f"{k:10s} acc {metrics[k]['accuracy']:.4f}  macro-F1 {metrics[k]['macro_f1']:.4f}")
    print("noise  ", " ".join(f"{s:.2f}" for s in NOISE_LEVELS))
    print("old acc", " ".join(f"{a:.3f}" for a in robust["old"]))
    print("new acc", " ".join(f"{a:.3f}" for a in robust["new"]))
    if args.promote:
        shutil.copy(run / "best.pt", MODELS / "gesture_mlp.pt")
        shutil.copy(run / "metrics.json", MODELS / "gesture_mlp_metrics.json")
        print("promoted to", MODELS / "gesture_mlp.pt")
    print("run:", run)


def make_charts(out, history, best_epoch, m) -> None:
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    plt.rcParams.update({"font.family": "DejaVu Sans", "font.size": 10, "axes.spines.top": False,
                         "axes.spines.right": False, "axes.grid": True, "grid.alpha": 0.25})
    blue, orange, green, grey = "#2563eb", "#ea580c", "#16a34a", "#6b7280"
    ep = [h["epoch"] for h in history]

    fig, ax = plt.subplots(figsize=(6.4, 3.8))
    ax.plot(ep, [h["train_loss"] for h in history], color=blue, label="Train loss")
    ax.plot(ep, [h["val_loss"] for h in history], color=orange, label="Val loss")
    ax.axvline(best_epoch, color=grey, ls="--", lw=1, label=f"Epoch tốt nhất ({best_epoch})")
    ax.set_xlabel("Epoch"); ax.set_ylabel("Cross-entropy loss"); ax.set_title("Loss khi huấn luyện")
    ax.legend(frameon=False); fig.tight_layout(); fig.savefig(out / "1_loss.png", dpi=200); plt.close(fig)

    fig, ax = plt.subplots(figsize=(6.4, 3.8))
    ax.plot(ep, [h["train_acc"] for h in history], color=blue, label="Train accuracy")
    ax.plot(ep, [h["val_acc"] for h in history], color=orange, label="Val accuracy")
    ax.plot(ep, [h["val_macro_f1"] for h in history], color=green, label="Val macro-F1")
    ax.plot(ep, [h["val_noisy_acc"] for h in history], color=grey, ls=":", label="Val accuracy (nhiễu thiếu sáng)")
    ax.axvline(best_epoch, color=grey, ls="--", lw=1)
    ax.set_xlabel("Epoch"); ax.set_ylabel("Giá trị"); ax.set_title("Accuracy và F1 theo epoch")
    lo = min(min(h["val_noisy_acc"] for h in history), min(h["train_acc"] for h in history))
    ax.set_ylim(max(0.0, lo - 0.02), 1.0)
    ax.legend(frameon=False, loc="lower right"); fig.tight_layout(); fig.savefig(out / "2_accuracy.png", dpi=200); plt.close(fig)

    conf = np.array(m["test_new"]["confusion"], dtype=float)
    norm = conf / np.maximum(conf.sum(1, keepdims=True), 1)
    fig, ax = plt.subplots(figsize=(4.6, 4.0))
    ax.imshow(norm, cmap="Blues", vmin=0, vmax=1)
    ax.grid(False)
    ax.set_xticks(range(4), LABELS_VI); ax.set_yticks(range(4), LABELS_VI)
    ax.set_xlabel("Dự đoán"); ax.set_ylabel("Thực tế"); ax.set_title("Ma trận nhầm lẫn (tập test)")
    for i in range(4):
        for j in range(4):
            ax.text(j, i, f"{norm[i, j] * 100:.1f}%", ha="center", va="center",
                    color="white" if norm[i, j] > 0.5 else "black", fontsize=9)
    fig.tight_layout(); fig.savefig(out / "3_confusion.png", dpi=200); plt.close(fig)

    t = m["test_new"]
    x = np.arange(4); w = 0.26
    fig, ax = plt.subplots(figsize=(6.4, 3.6))
    for k, (key, col, lab) in enumerate((("precision", blue, "Precision"), ("recall", orange, "Recall"), ("f1", green, "F1"))):
        vals = [t[key][c] for c in CLASSES]
        bars = ax.bar(x + (k - 1) * w, vals, w, color=col, label=lab)
        for b, v in zip(bars, vals):
            ax.text(b.get_x() + b.get_width() / 2, v + 0.003, f"{v * 100:.1f}", ha="center", va="bottom", fontsize=7)
    ax.set_xticks(x, LABELS_VI); ax.set_ylim(0.9, 1.012); ax.set_ylabel("Giá trị")
    ax.set_title("Precision, Recall, F1 theo lớp (tập test)", pad=22)
    ax.legend(frameon=False, ncol=3, loc="lower center", bbox_to_anchor=(0.5, 0.995)); fig.tight_layout(); fig.savefig(out / "4_per_class.png", dpi=200); plt.close(fig)

    fig, ax = plt.subplots(figsize=(5.4, 3.6))
    names = ["Luật ngưỡng\n(không DL)", "MLP"]
    acc = [m["test_rule"]["accuracy"], m["test_new"]["accuracy"]]
    f1 = [m["test_rule"]["macro_f1"], m["test_new"]["macro_f1"]]
    x = np.arange(2); w = 0.34
    for k, (vals, col, lab) in enumerate(((acc, blue, "Accuracy"), (f1, green, "Macro-F1"))):
        bars = ax.bar(x + (k - 0.5) * w, vals, w, color=col, label=lab)
        for b, v in zip(bars, vals):
            ax.text(b.get_x() + b.get_width() / 2, v + 0.01, f"{v * 100:.1f}%", ha="center", va="bottom", fontsize=8)
    ax.set_xticks(x, names); ax.set_ylim(0, 1.1); ax.set_ylabel("Giá trị")
    ax.set_title("So sánh MLP với luật ngưỡng thủ công")
    ax.legend(frameon=False, loc="upper left"); fig.tight_layout(); fig.savefig(out / "5_baseline.png", dpi=200); plt.close(fig)

    r = m["lowlight_robustness"]
    fig, ax = plt.subplots(figsize=(6.4, 3.8))
    lv = [s * 100 for s in r["levels"]]
    ax.plot(lv, r["old"], "o--", color=grey, label="Model cũ")
    ax.plot(lv, r["new"], "o-", color=blue, label="Model mới")
    ax.set_xlabel("Độ nhiễu điểm khớp (% chiều dài lòng bàn tay)"); ax.set_ylabel("Accuracy (tập test)")
    ax.set_title("Độ bền khi thiếu sáng (điểm khớp bị nhiễu)")
    ax.legend(frameon=False); fig.tight_layout(); fig.savefig(out / "6_lowlight.png", dpi=200); plt.close(fig)


if __name__ == "__main__":
    main()
