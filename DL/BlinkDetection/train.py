"""Phase 2 - Train / fine-tune the eye-state deep learning model on MRL + CEW (GPU).

Progress is shown live in the terminal (tqdm bar per epoch + one summary line per epoch) and in TensorBoard
(runs/<name>/tb). Results are written to runs/<name>/: best.pt, log.csv, curves.png, train_summary.json.

The best epoch is chosen by the mean validation F1 of the two domains (MRL near-infrared, CEW visible light),
so a model cannot win by being good on one camera type only. The decision threshold is tuned the same way.

Recommended recipe (two-stage transfer learning):
  1) python train.py --model effnet --name effnet                                   ImageNet -> MRL + CEW
  2) python train.py --model effnet --name effnet_ft --init effnet --epochs 8 --lr 1e-4 --cew-repeat 10 --mrl-frac 0.4
                                                                                   fine-tune towards webcam-like images
Baselines:
  python train.py --model cnn --name cnn_v2           same data and augmentation, small custom CNN
  python train.py --model cnn --aug basic --no-cew --name cnn_v1   original recipe (MRL only, basic augmentation)
Quick smoke test:
  python train.py --model effnet --epochs 1 --limit 4000 --name smoke
"""
import argparse
import csv
import json
import math
import random
import time

import numpy as np
import torch
import torch.nn as nn
import torch.nn.functional as F
from sklearn.metrics import f1_score, roc_auc_score
from tqdm import tqdm

from common import RUNS, STORE_SIZE
from data import GpuAugment, clahe, corrupt, load_processed, split_indices, to_float
from models import MODELS, build_model, count_parameters

DOMAINS = ("mrl", "cew", "rtbene")


def set_seed(seed):
    random.seed(seed)
    np.random.seed(seed)
    torch.manual_seed(seed)
    torch.cuda.manual_seed_all(seed)


@torch.no_grad()
def predict(model, images_gpu, idx, device, amp_dtype, size, corruption="clean", batch=1024, tta=False, use_clahe=False):
    """P(closed) for images_gpu[idx]; optional corruption (robustness benchmark), CLAHE preprocessing (applied after
    the corruption, as it would be on a live crop) and flip test-time augmentation."""
    model.eval()
    probs = []
    for start in range(0, len(idx), batch):
        sel = torch.as_tensor(idx[start:start + batch], device=device)
        x = corrupt(to_float(images_gpu[sel]), corruption, seed=start)
        if use_clahe:
            x = clahe(x)
        if size != x.shape[-1]:
            x = F.interpolate(x, size=(size, size), mode="bilinear", align_corners=False, antialias=True)
        with torch.autocast("cuda", dtype=amp_dtype, enabled=amp_dtype is not None and device.type == "cuda"):
            logits = model(x).float()
            if tta:
                logits = (logits + model(torch.flip(x, dims=[3])).float()) / 2
        probs.append(torch.sigmoid(logits).cpu())
    return torch.cat(probs).numpy()


def domain_metrics(labels, probs, domains, threshold):
    out = {}
    for d in DOMAINS:
        m = domains == d
        if m.sum() == 0:
            continue
        y, p = labels[m], probs[m]
        eps = 1e-7
        out[d] = {"loss": float(-np.mean(y * np.log(p + eps) + (1 - y) * np.log(1 - p + eps))),
                  "acc": float(((p >= threshold) == y).mean()),
                  "f1": float(f1_score(y, p >= threshold, zero_division=0)),
                  "auc": float(roc_auc_score(y, p)) if len(np.unique(y)) > 1 else float("nan")}
    out["mean_f1"] = float(np.mean([out[d]["f1"] for d in DOMAINS if d in out]))
    out["loss"] = float(np.mean([out[d]["loss"] for d in DOMAINS if d in out]))
    out["acc"] = float(np.mean([out[d]["acc"] for d in DOMAINS if d in out]))
    return out


def best_threshold(labels, probs, domains):
    """Threshold on P(closed) maximising the mean F1 over domains."""
    best_t, best = 0.5, -1.0
    for t in np.arange(0.05, 0.96, 0.01):
        score = domain_metrics(labels, probs, domains, t)["mean_f1"]
        if score > best:
            best_t, best = float(t), score
    return round(best_t, 2), best


def plot_curves(rows, out_path):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt

    ep = [r["epoch"] for r in rows]
    fig, axes = plt.subplots(1, 3, figsize=(15, 4))
    axes[0].plot(ep, [r["train_loss"] for r in rows], label="train")
    axes[0].plot(ep, [r["val_loss"] for r in rows], label="val")
    axes[0].set_title("Loss (BCE)")
    axes[1].plot(ep, [r["train_acc"] for r in rows], label="train (augmented)")
    axes[1].plot(ep, [r["val_acc"] for r in rows], label="val")
    axes[1].set_title("Accuracy")
    for key, label in (("val_f1_mrl", "val F1 MRL"), ("val_f1_cew", "val F1 CEW"), ("val_f1_rtbene", "val F1 RT-BENE"),
                       ("val_mean_f1", "val mean F1")):
        if key in rows[0]:
            axes[2].plot(ep, [r[key] for r in rows], label=label)
    axes[2].set_title("Validation F1")
    for ax in axes:
        ax.set_xlabel("epoch")
        ax.grid(alpha=0.3)
        ax.legend()
    fig.tight_layout()
    fig.savefig(out_path, dpi=120)
    plt.close(fig)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--model", choices=MODELS, default="effnet")
    ap.add_argument("--name", help="run folder name (default: model name)")
    ap.add_argument("--init", help="run folder to start from (fine-tuning)")
    ap.add_argument("--epochs", type=int, default=15)
    ap.add_argument("--batch", type=int, default=256)
    ap.add_argument("--lr", type=float, help="default 1e-3 (cnn) / 6e-4 (pretrained)")
    ap.add_argument("--wd", type=float, default=1e-4)
    ap.add_argument("--aug", choices=["strong2", "strong", "basic"], default="strong")
    ap.add_argument("--cew-repeat", type=int, default=4, help="times the CEW train set is repeated per epoch")
    ap.add_argument("--mrl-frac", type=float, default=1.0, help="fraction of MRL train images used per epoch")
    ap.add_argument("--no-cew", action="store_true", help="train on MRL only")
    ap.add_argument("--no-rtbene-train", action="store_true",
                    help="do not train on RT-BENE (it is still used for validation when present, like for every run)")
    ap.add_argument("--no-rtbene-val", action="store_true",
                    help="original recipe: validate (model selection, threshold) on MRL + CEW only")
    ap.add_argument("--rt-frac", type=float, default=1.0, help="fraction of RT-BENE open train images used per epoch")
    ap.add_argument("--rt-closed-repeat", type=int, default=2, help="times RT-BENE blink images are repeated per epoch")
    ap.add_argument("--init-backbone", help="run folder whose matching weights (e.g. the first EfficientNet stages) "
                                            "initialise this model")
    ap.add_argument("--teacher", help="run folder of the teacher model for knowledge distillation")
    ap.add_argument("--kd-alpha", type=float, default=0.5, help="weight of the distillation loss (0..1)")
    ap.add_argument("--kd-T", type=float, default=2.0, help="distillation temperature")
    ap.add_argument("--clahe-p", type=float, default=0.0, help="probability of CLAHE on a training image (after augmentation)")
    ap.add_argument("--label-smoothing", type=float, default=0.05)
    ap.add_argument("--patience", type=int, default=5, help="early stopping on validation mean F1")
    ap.add_argument("--limit", type=int, help="use only N MRL training images (smoke test)")
    ap.add_argument("--seed", type=int, default=42)
    ap.add_argument("--no-amp", action="store_true")
    ap.add_argument("--no-tensorboard", action="store_true")
    args = ap.parse_args()

    if not torch.cuda.is_available():
        raise SystemExit("CUDA GPU not available. Install the cu128 build of torch (see README.md).")
    device = torch.device("cuda")
    torch.backends.cudnn.benchmark = True
    set_seed(args.seed)
    amp_dtype = None if args.no_amp else (torch.bfloat16 if torch.cuda.is_bf16_supported() else torch.float16)

    run_dir = RUNS / (args.name or args.model)
    run_dir.mkdir(parents=True, exist_ok=True)

    images, meta = load_processed()
    labels_np = meta["label_closed"].to_numpy().astype(np.float32)
    domains_np = meta["dataset"].to_numpy()
    mrl_train = split_indices(meta, "train", args.limit, args.seed, dataset="mrl")
    cew_train = np.array([], dtype=np.int64) if args.no_cew else split_indices(meta, "train", dataset="cew")
    empty = np.array([], dtype=np.int64)
    rt_all = empty if args.no_rtbene_train else split_indices(meta, "train", dataset="rtbene")
    rt_closed = rt_all[labels_np[rt_all] == 1]
    rt_open = rt_all[labels_np[rt_all] == 0]
    val_idx = np.concatenate([split_indices(meta, "val", args.limit // 4 if args.limit else None, args.seed, dataset="mrl"),
                              empty if args.no_cew else split_indices(meta, "val", dataset="cew"),
                              empty if args.no_rtbene_val else split_indices(meta, "val", dataset="rtbene")])

    def epoch_indices(rng):
        mrl = mrl_train if args.mrl_frac >= 1 else rng.choice(mrl_train, int(len(mrl_train) * args.mrl_frac), replace=False)
        rt_o = rt_open if args.rt_frac >= 1 else rng.choice(rt_open, int(len(rt_open) * args.rt_frac), replace=False)
        return rng.permutation(np.concatenate([mrl] + [cew_train] * args.cew_repeat + [rt_o] + [rt_closed] * args.rt_closed_repeat))

    images_gpu = torch.from_numpy(images).to(device)          # ~0.8 GB uint8 at 96x96, stays on the GPU
    labels_gpu = torch.from_numpy(labels_np).to(device)
    augment = GpuAugment(device, args.aug)

    model = build_model(args.model).to(device)
    size = model.input_size
    if args.init:
        init = torch.load(RUNS / args.init / "best.pt", map_location="cpu", weights_only=False)
        if init["model"] != args.model:
            raise SystemExit(f"--init run is a '{init['model']}' model, not '{args.model}'.")
        model.load_state_dict(init["state_dict"])
    if args.init_backbone:
        src = torch.load(RUNS / args.init_backbone / "best.pt", map_location="cpu", weights_only=False)["state_dict"]
        own = model.state_dict()
        matched = {k: v for k, v in src.items() if k in own and own[k].shape == v.shape}
        model.load_state_dict(matched, strict=False)
        print(f" Init      : {len(matched)}/{len(own)} tensors copied from runs/{args.init_backbone}")
    teacher = None
    if args.teacher:
        tck = torch.load(RUNS / args.teacher / "best.pt", map_location="cpu", weights_only=False)
        teacher = build_model(tck["model"], pretrained=False)
        teacher.load_state_dict(tck["state_dict"])
        teacher = teacher.to(device).eval().to(memory_format=torch.channels_last)
        for p in teacher.parameters():
            p.requires_grad_(False)
        teacher_size = tck.get("input_size", teacher.input_size)
    model = model.to(memory_format=torch.channels_last)
    lr = args.lr or (1e-3 if args.model == "cnn" else 6e-4)
    groups = [{"params": g["params"], "lr": lr * g["lr_scale"]} for g in model.parameter_groups()]
    optimizer = torch.optim.AdamW(groups, lr=lr, weight_decay=args.wd)
    rng = np.random.default_rng(args.seed)
    steps_per_epoch = math.ceil(len(epoch_indices(np.random.default_rng(0))) / args.batch)
    total_steps = steps_per_epoch * args.epochs
    warmup = steps_per_epoch if not args.init else steps_per_epoch // 4

    def lr_lambda(step):
        if step < warmup:
            return (step + 1) / warmup
        return 0.5 * (1 + math.cos(math.pi * (step - warmup) / max(1, total_steps - warmup)))

    scheduler = torch.optim.lr_scheduler.LambdaLR(optimizer, lr_lambda)
    scaler = torch.amp.GradScaler("cuda", enabled=amp_dtype == torch.float16)
    criterion = nn.BCEWithLogitsLoss()

    writer = None
    if not args.no_tensorboard:
        try:
            from torch.utils.tensorboard import SummaryWriter
            writer = SummaryWriter(str(run_dir / "tb"))
        except ImportError:
            print("tensorboard not installed; continuing without it")

    print("=" * 110)
    print(f" Model     : {args.model} ({count_parameters(model):,} params, input {size}x{size})"
          + (f" | fine-tuning from runs/{args.init}" if args.init else " | ImageNet init" if args.model != "cnn" else " | from scratch"))
    print(f" GPU       : {torch.cuda.get_device_name(0)}   AMP: {amp_dtype}")
    print(f" Data      : MRL train {len(mrl_train):,} x frac {args.mrl_frac} + CEW train {len(cew_train):,} x {args.cew_repeat} "
          f"+ RT-BENE open {len(rt_open):,} x frac {args.rt_frac} + blink {len(rt_closed):,} x {args.rt_closed_repeat} "
          f"-> {steps_per_epoch * args.batch:,}/epoch | val {len(val_idx):,} ({', '.join(sorted(set(domains_np[val_idx])))})")
    print(f" Training  : AdamW lr={lr:g} (backbone x0.3) wd={args.wd:g} | batch {args.batch} | {args.epochs} epochs | "
          f"aug {args.aug} | label smoothing {args.label_smoothing} | early stop {args.patience} | seed {args.seed}"
          + (f" | CLAHE p={args.clahe_p}" if args.clahe_p else "")
          + (f" | KD from runs/{args.teacher} alpha={args.kd_alpha} T={args.kd_T}" if args.teacher else ""))
    print(f" Output    : {run_dir}")
    print("=" * 110)

    rows, best_score, best_epoch, bad_epochs = [], -1.0, 0, 0
    for epoch in range(1, args.epochs + 1):
        model.train()
        t0 = time.time()
        perm = torch.as_tensor(epoch_indices(rng), device=device)
        loss_sum = correct = seen = 0.0
        bar = tqdm(range(steps_per_epoch), desc=f"Epoch {epoch:02d}/{args.epochs}", unit="batch",
                   dynamic_ncols=True, leave=False)
        for step in bar:
            sel = perm[step * args.batch:(step + 1) * args.batch]
            if len(sel) == 0:
                break
            x = augment(to_float(images_gpu[sel]))
            if args.clahe_p > 0:
                m = torch.rand(len(sel), device=device) < args.clahe_p
                if m.any():
                    x[m] = clahe(x[m])
            x_full = x
            if size != STORE_SIZE:
                x = F.interpolate(x, size=(size, size), mode="bilinear", align_corners=False, antialias=True)
            x = x.contiguous(memory_format=torch.channels_last)
            y = labels_gpu[sel]
            y_smooth = y * (1 - args.label_smoothing) + 0.5 * args.label_smoothing
            with torch.autocast("cuda", dtype=amp_dtype, enabled=amp_dtype is not None):
                logits = model(x)
                loss = criterion(logits.float(), y_smooth)
                if teacher is not None:
                    with torch.no_grad():
                        xt = x_full if teacher_size == STORE_SIZE else F.interpolate(
                            x_full, size=(teacher_size, teacher_size), mode="bilinear", align_corners=False, antialias=True)
                        t_logits = teacher(xt.contiguous(memory_format=torch.channels_last)).float()
                    T = args.kd_T
                    kd = F.binary_cross_entropy_with_logits(logits.float() / T, torch.sigmoid(t_logits / T)) * T * T
                    loss = (1 - args.kd_alpha) * loss + args.kd_alpha * kd
            optimizer.zero_grad(set_to_none=True)
            scaler.scale(loss).backward()
            scaler.unscale_(optimizer)
            nn.utils.clip_grad_norm_(model.parameters(), 2.0)
            scaler.step(optimizer)
            scaler.update()
            scheduler.step()

            n = len(sel)
            loss_sum += loss.item() * n
            correct += ((logits.detach() > 0).float() == y).sum().item()
            seen += n
            if step % 10 == 0:
                bar.set_postfix(loss=f"{loss_sum / seen:.4f}", acc=f"{100 * correct / seen:.2f}%",
                                lr=f"{scheduler.get_last_lr()[-1]:.2e}")
        bar.close()

        train_loss, train_acc = loss_sum / seen, correct / seen
        val_probs = predict(model, images_gpu, val_idx, device, amp_dtype, size)
        val = domain_metrics(labels_np[val_idx], val_probs, domains_np[val_idx], 0.5)
        elapsed = time.time() - t0
        improved = val["mean_f1"] > best_score
        row = {"epoch": epoch, "train_loss": train_loss, "train_acc": train_acc, "val_loss": val["loss"],
               "val_acc": val["acc"], "val_mean_f1": val["mean_f1"], "lr": scheduler.get_last_lr()[-1], "seconds": elapsed}
        for d in DOMAINS:
            if d in val:
                row[f"val_f1_{d}"] = val[d]["f1"]
                row[f"val_auc_{d}"] = val[d]["auc"]
        rows.append(row)
        per_domain = " ".join(f"{d.upper()} F1 {val[d]['f1']:.4f}" for d in DOMAINS if d in val)
        print(f"Epoch {epoch:02d}/{args.epochs} | train loss {train_loss:.4f} acc {100 * train_acc:6.2f}% | "
              f"val loss {val['loss']:.4f} acc {100 * val['acc']:6.2f}% | {per_domain} | mean F1 {val['mean_f1']:.4f} | "
              f"{elapsed:5.1f}s" + ("  * best" if improved else ""))

        if writer:
            writer.add_scalars("loss", {"train": train_loss, "val": val["loss"]}, epoch)
            writer.add_scalars("accuracy", {"train": train_acc, "val": val["acc"]}, epoch)
            writer.add_scalars("val_f1", {d: val[d]["f1"] for d in DOMAINS if d in val} | {"mean": val["mean_f1"]}, epoch)
            writer.add_scalar("lr", row["lr"], epoch)
            writer.flush()
        with open(run_dir / "log.csv", "w", newline="", encoding="utf-8") as f:
            w = csv.DictWriter(f, fieldnames=list(rows[0].keys()))
            w.writeheader()
            w.writerows(rows)

        if improved:
            best_score, best_epoch, bad_epochs = val["mean_f1"], epoch, 0
            threshold, score_at_t = best_threshold(labels_np[val_idx], val_probs, domains_np[val_idx])
            torch.save({"model": args.model, "state_dict": model.state_dict(), "epoch": epoch, "input_size": size,
                        "threshold": threshold, "val_mean_f1_at_threshold": score_at_t, "val": val,
                        "args": vars(args)}, run_dir / "best.pt")
        else:
            bad_epochs += 1
            if bad_epochs >= args.patience:
                print(f"Early stopping: validation mean F1 has not improved for {args.patience} epochs.")
                break

    if writer:
        writer.close()
    plot_curves(rows, run_dir / "curves.png")
    ckpt = torch.load(run_dir / "best.pt", map_location="cpu", weights_only=False)
    summary = {"model": args.model, "init": args.init, "best_epoch": best_epoch, "best_val_mean_f1": best_score,
               "threshold": ckpt["threshold"], "val_mean_f1_at_threshold": ckpt["val_mean_f1_at_threshold"],
               "parameters": count_parameters(model), "epochs_run": len(rows), "input_size": size}
    (run_dir / "train_summary.json").write_text(json.dumps(summary, indent=2), encoding="utf-8")
    print("=" * 110)
    print(f" Best epoch {best_epoch}: val mean F1 {best_score:.4f} | tuned threshold {ckpt['threshold']} "
          f"(val mean F1 {ckpt['val_mean_f1_at_threshold']:.4f})")
    print(f" Saved: {run_dir / 'best.pt'}, log.csv, curves.png")
    print(f" Next : python evaluate.py --run {run_dir.name}   then   python export_onnx.py --run {run_dir.name}")
    print("=" * 110)


if __name__ == "__main__":
    main()
