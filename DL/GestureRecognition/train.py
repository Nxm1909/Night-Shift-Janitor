"""Train the landmark gesture classifier (MLP on canonical hand landmarks).

    python train.py                       # default run, ~2 min on an RTX 5060
    python train.py --epochs 40 --hidden 256 128

Writes runs/<timestamp>/ (best.pt, metrics.json, confusion.png) and copies the best model to
models/gesture_mlp.pt for export_onnx.py.
"""
from __future__ import annotations

import argparse
import json
import shutil
import time

import numpy as np
import torch
import torch.nn as nn
import torch.nn.functional as F

from common import CLASSES, MODELS, NUM_FEATURES, PROCESSED, RUNS, canonicalize, rule_baseline

WRIST, INDEX_MCP, MIDDLE_MCP, PINKY_MCP = 0, 5, 9, 17


class GestureMLP(nn.Module):
    def __init__(self, hidden=(128, 64), dropout=0.2):
        super().__init__()
        layers, width = [], NUM_FEATURES
        for size in hidden:
            layers += [nn.Linear(width, size), nn.BatchNorm1d(size), nn.ReLU(), nn.Dropout(dropout)]
            width = size
        layers.append(nn.Linear(width, len(CLASSES)))
        self.net = nn.Sequential(*layers)

    def forward(self, x):
        return self.net(x)


def canonicalize_torch(p: torch.Tensor) -> torch.Tensor:
    """Torch twin of common.canonicalize, used for on-GPU augmentation. (B, 21, 2) -> (B, 42)."""
    p = p - p[:, WRIST:WRIST + 1]
    v = p[:, MIDDLE_MCP]
    length = v.norm(dim=-1).clamp_min(1e-6)
    alpha = -torch.pi / 2 - torch.atan2(v[:, 1], v[:, 0])
    c, s = torch.cos(alpha)[:, None], torch.sin(alpha)[:, None]
    x, y = p[..., 0], p[..., 1]
    p = torch.stack([x * c - y * s, x * s + y * c], dim=-1) / length[:, None, None]
    flip = p[:, INDEX_MCP, 0] > p[:, PINKY_MCP, 0]
    p = torch.cat([torch.where(flip[:, None, None], -p[..., :1], p[..., :1]), p[..., 1:]], dim=-1)
    return p.reshape(len(p), NUM_FEATURES)


def augment(points: torch.Tensor) -> torch.Tensor:
    """Raw HaGRID points (normalised by an unknown image width/height) -> perturbed points.

    - aspect: x is scaled by a random factor because the source image aspect is unknown and the phone
      camera image is landscape while HaGRID photos are mostly portrait;
    - shear / foreshortening: a hand seen from above (phone on a stand) is squashed along one axis;
    - jitter: BlazeHand landmarks are noisier than HaGRID's MediaPipe annotations.
    """
    b = len(points)
    dev = points.device
    aspect = torch.exp(torch.empty(b, device=dev).uniform_(np.log(0.5), np.log(2.0)))
    p = points.clone()
    p[..., 0] *= aspect[:, None]
    theta = torch.empty(b, device=dev).uniform_(-np.pi, np.pi)          # squash along a random axis
    squash = torch.empty(b, device=dev).uniform_(0.65, 1.0)
    d = torch.stack([torch.cos(theta), torch.sin(theta)], dim=-1)        # (b, 2)
    centre = p.mean(dim=1, keepdim=True)
    rel = p - centre
    along = (rel * d[:, None]).sum(-1, keepdim=True)
    p = centre + rel - along * d[:, None] * (1 - squash[:, None, None])
    scale = (p[:, MIDDLE_MCP] - p[:, WRIST]).norm(dim=-1).clamp_min(1e-6)
    p = p + torch.randn_like(p) * 0.04 * scale[:, None, None]
    return p


def macro_f1(conf: np.ndarray) -> float:
    tp = np.diag(conf).astype(float)
    precision = tp / np.maximum(conf.sum(0), 1)
    recall = tp / np.maximum(conf.sum(1), 1)
    f1 = 2 * precision * recall / np.maximum(precision + recall, 1e-9)
    return float(f1.mean())


def confusion(y_true: np.ndarray, y_pred: np.ndarray) -> np.ndarray:
    k = len(CLASSES)
    return np.bincount(y_true * k + y_pred, minlength=k * k).reshape(k, k)


@torch.no_grad()
def predict(model: nn.Module, features: np.ndarray, device: str) -> np.ndarray:
    model.eval()
    out = []
    for i in range(0, len(features), 8192):
        out.append(model(torch.from_numpy(features[i:i + 8192]).to(device)).argmax(-1).cpu().numpy())
    return np.concatenate(out)


def save_confusion_png(conf: np.ndarray, path, title: str) -> None:
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    norm = conf / np.maximum(conf.sum(1, keepdims=True), 1)
    fig, ax = plt.subplots(figsize=(4.6, 4))
    ax.imshow(norm, cmap="Blues", vmin=0, vmax=1)
    ax.set_xticks(range(len(CLASSES)), CLASSES)
    ax.set_yticks(range(len(CLASSES)), CLASSES)
    ax.set_xlabel("predicted")
    ax.set_ylabel("true")
    ax.set_title(title)
    for i in range(len(CLASSES)):
        for j in range(len(CLASSES)):
            ax.text(j, i, f"{norm[i, j]:.2f}", ha="center", va="center", color="white" if norm[i, j] > 0.5 else "black")
    fig.tight_layout()
    fig.savefig(path, dpi=150)
    plt.close(fig)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--epochs", type=int, default=30)
    parser.add_argument("--batch", type=int, default=2048)
    parser.add_argument("--lr", type=float, default=2e-3)
    parser.add_argument("--hidden", type=int, nargs="+", default=[128, 64])
    parser.add_argument("--dropout", type=float, default=0.2)
    parser.add_argument("--seed", type=int, default=0)
    args = parser.parse_args()

    torch.manual_seed(args.seed)
    np.random.seed(args.seed)
    device = "cuda" if torch.cuda.is_available() else "cpu"
    data = {s: np.load(PROCESSED / f"{s}.npz") for s in ("train", "val", "test")}
    train_points = torch.from_numpy(data["train"]["points"]).to(device)
    train_labels = torch.from_numpy(data["train"]["labels"]).to(device)
    val_x, val_y = canonicalize(data["val"]["points"]), data["val"]["labels"]
    test_x, test_y = canonicalize(data["test"]["points"]), data["test"]["labels"]

    counts = np.bincount(data["train"]["labels"], minlength=len(CLASSES))
    weights = torch.tensor(counts.sum() / (len(CLASSES) * counts), dtype=torch.float32, device=device)
    model = GestureMLP(tuple(args.hidden), args.dropout).to(device)
    optimiser = torch.optim.AdamW(model.parameters(), lr=args.lr, weight_decay=1e-4)
    steps = args.epochs * ((len(train_labels) + args.batch - 1) // args.batch)
    scheduler = torch.optim.lr_scheduler.OneCycleLR(optimiser, max_lr=args.lr, total_steps=steps)

    run = RUNS / time.strftime("%Y%m%d-%H%M%S")
    run.mkdir(parents=True, exist_ok=True)
    best_f1, history = -1.0, []
    started = time.time()
    for epoch in range(1, args.epochs + 1):
        model.train()
        order = torch.randperm(len(train_labels), device=device)
        total = 0.0
        for i in range(0, len(order), args.batch):
            idx = order[i:i + args.batch]
            x = canonicalize_torch(augment(train_points[idx]))
            loss = F.cross_entropy(model(x), train_labels[idx], weight=weights, label_smoothing=0.05)
            optimiser.zero_grad(set_to_none=True)
            loss.backward()
            optimiser.step()
            scheduler.step()
            total += loss.item() * len(idx)
        val_conf = confusion(val_y, predict(model, val_x, device))
        val_f1 = macro_f1(val_conf)
        history.append({"epoch": epoch, "loss": total / len(order), "val_macro_f1": val_f1})
        print(f"epoch {epoch:3d}  loss {total / len(order):.4f}  val macro-F1 {val_f1:.4f}")
        if val_f1 > best_f1:
            best_f1 = val_f1
            torch.save({"state_dict": model.state_dict(), "hidden": args.hidden, "dropout": args.dropout,
                        "classes": CLASSES}, run / "best.pt")

    checkpoint = torch.load(run / "best.pt", map_location=device)
    model.load_state_dict(checkpoint["state_dict"])
    test_conf = confusion(test_y, predict(model, test_x, device))
    rule_conf = confusion(test_y, rule_baseline(test_x))
    # The same test hands seen through a wide landscape camera (x stretched): robustness check.
    stretched = data["test"]["points"].copy()
    stretched[..., 0] *= 1.78
    stretched_conf = confusion(test_y, predict(model, canonicalize(stretched), device))
    with torch.no_grad():
        params = sum(p.numel() for p in model.parameters())

    def summary(conf):
        return {"accuracy": float(np.trace(conf) / conf.sum()), "macro_f1": macro_f1(conf),
                "per_class_recall": {c: float(conf[i, i] / max(conf[i].sum(), 1)) for i, c in enumerate(CLASSES)},
                "confusion": conf.tolist()}

    metrics = {"args": vars(args), "parameters": params, "train_seconds": round(time.time() - started, 1),
               "best_val_macro_f1": best_f1, "test_mlp": summary(test_conf),
               "test_rule_baseline": summary(rule_conf), "test_mlp_landscape_stretch": summary(stretched_conf),
               "history": history}
    (run / "metrics.json").write_text(json.dumps(metrics, indent=2), encoding="utf-8")
    save_confusion_png(test_conf, run / "confusion.png", "MLP – HaGRIDv2 test")
    save_confusion_png(rule_conf, run / "confusion_rule.png", "Threshold rule – HaGRIDv2 test")
    MODELS.mkdir(exist_ok=True)
    shutil.copy(run / "best.pt", MODELS / "gesture_mlp.pt")
    shutil.copy(run / "metrics.json", MODELS / "gesture_mlp_metrics.json")
    print(json.dumps({k: metrics[k] for k in ("parameters", "best_val_macro_f1")}, indent=2))
    for name in ("test_mlp", "test_rule_baseline", "test_mlp_landscape_stretch"):
        m = metrics[name]
        print(f"{name:28s} acc {m['accuracy']:.4f}  macro-F1 {m['macro_f1']:.4f}  recall {m['per_class_recall']}")
    print("run:", run)


if __name__ == "__main__":
    main()
