"""Phase 4 - Temporal models on RT-BENE frame sequences: does a small causal network beat the tuned EMA filter?

The eye-state encoder (a trained run, frozen) turns every frame of rtbene_seq.npz into two logits (left, right eye).
On top of these per-frame logits, causal methods (each output at frame t only uses frames <= t) are compared:

  frame      mean P(closed) of both eyes > threshold                     (no temporal model)
  ema        BlinkFilter as used live: time-based EMA + hysteresis       (tau and thresholds tuned on val)
  ema_adapt  same + per-player adaptive open-eye baseline
  conv       causal Conv1D, 2 layers, kernel 3 (receptive field 5 frames) + hysteresis
  gru        GRU, 32 hidden units + hysteresis

Splits follow prepare_data.py (RT-BENE subjects: train / val / test). Hyper-parameters and thresholds are tuned on
the validation subjects; the test subjects are touched once. Frames labelled 0.5 (annotator disagreement) are
ignored in the loss and in frame metrics. RT-BENE's frame rate is not documented: time-based quantities assume
--fps (default 30) and the event metrics are also reported per 1000 frames.

Event metrics: a ground-truth blink is a run of frames labelled 1, a predicted event a run of frames in state
CLOSED. A prediction matches a blink when they overlap (and, stricter, when temporal IoU >= 0.5). Reported:
event precision / recall / F1, false events per 1000 frames, onset / offset delay of matched events (frames),
frame F1 and the fraction of open frames reported as closed ("false-closed frames", i.e. time the monster would
move unfairly).

Example:
  python train_temporal.py --encoder base_s42 --name temporal_base
"""
import argparse
import json
import time

import numpy as np
import torch
import torch.nn as nn
import torch.nn.functional as F

from blink_filter import BlinkFilter
from common import RTBENE_SEQ, RUNS
from models import build_model

GAP_SPLIT = 3          # frame-index gaps larger than this start a new segment


# ------------------------------------------------------------------------------------------- data
@torch.no_grad()
def encode(run, images, device, batch=512):
    ck = torch.load(RUNS / run / "best.pt", map_location="cpu", weights_only=False)
    model = build_model(ck["model"], pretrained=False)
    model.load_state_dict(ck["state_dict"])
    model = model.to(device).eval()
    size = ck.get("input_size", model.input_size)
    out = np.empty((len(images), 2), np.float32)
    for s in range(0, len(images), batch):
        x = torch.from_numpy(images[s:s + batch]).to(device).float().div_(255).view(-1, 1, 96, 96)
        if size != 96:
            x = F.interpolate(x, size=(size, size), mode="bilinear", align_corners=False, antialias=True)
        with torch.autocast("cuda", dtype=torch.bfloat16):
            out[s:s + batch] = model(x).float().view(-1, 2).cpu().numpy()
    a = ck.get("args", {})
    saw_rtbene = "rt_frac" in a and not a.get("no_rtbene_train", False)
    return out, ck["threshold"], saw_rtbene


def segments(subject, frame, split):
    """List of (split, index array) of contiguous frame runs per subject."""
    segs, start = [], 0
    for i in range(1, len(frame) + 1):
        if i == len(frame) or subject[i] != subject[start] or frame[i] - frame[i - 1] > GAP_SPLIT:
            segs.append((split[start], np.arange(start, i)))
            start = i
    return segs


# ------------------------------------------------------------------------------------------- events / metrics
def runs_of(mask):
    """[(start, end_exclusive)] of True runs."""
    m = np.concatenate([[False], mask, [False]]).astype(np.int8)
    d = np.diff(m)
    return list(zip(np.flatnonzero(d == 1), np.flatnonzero(d == -1)))


def evaluate_states(states, labels, segs):
    """states: bool closed per frame (all frames); labels: 0 / 0.5 / 1."""
    tp = fp = fn = tp50 = fp50 = 0
    onset, offset = [], []
    for _, idx in segs:
        lab = labels[idx]
        # ground-truth events: runs of non-open frames (1 or 0.5) that contain at least one blink frame (1);
        # runs made only of disagreement frames (0.5) are ambiguous: overlapping them is neither right nor wrong
        runs = runs_of(lab > 0)
        gt = [(s, e) for s, e in runs if np.any(lab[s:e] == 1)]
        ambiguous = [(s, e) for s, e in runs if not np.any(lab[s:e] == 1)]
        pr = runs_of(states[idx])
        used = set()
        for ps, pe in pr:
            best, best_iou, best_j = None, 0.0, -1
            for j, (gs, ge) in enumerate(gt):
                inter = min(pe, ge) - max(ps, gs)
                if inter > 0:
                    iou = inter / (max(pe, ge) - min(ps, gs))
                    if iou > best_iou:
                        best, best_iou, best_j = (gs, ge), iou, j
            if best is None and any(min(pe, ae) > max(ps, as_) for as_, ae in ambiguous):
                continue
            if best is None or best_j in used:      # closure on open eyes, or a second fragment of the same blink
                fp += 1
                fp50 += 1
                continue
            used.add(best_j)
            tp += 1
            onset.append(ps - best[0])
            offset.append(pe - best[1])
            if best_iou >= 0.5:
                tp50 += 1
            else:
                fp50 += 1
        fn += len(gt) - len(used)
    n_gt = tp + fn
    prec = tp / max(1, tp + fp)
    rec = tp / max(1, n_gt)
    f1 = 2 * prec * rec / max(1e-9, prec + rec)
    prec50, rec50 = tp50 / max(1, tp50 + fp50), tp50 / max(1, n_gt)
    valid = labels != 0.5
    y, s = labels[valid] == 1, states[valid]
    frame_tp = np.sum(y & s)
    frame_f1 = 2 * frame_tp / max(1, np.sum(y) + np.sum(s))
    n_frames = sum(len(i) for _, i in segs)
    return {"event_precision": prec, "event_recall": rec, "event_f1": f1,
            "event_f1_iou50": 2 * prec50 * rec50 / max(1e-9, prec50 + rec50),
            "false_events_per_1000_frames": 1000 * fp / max(1, n_frames),
            "onset_delay_frames_median": float(np.median(onset)) if onset else float("nan"),
            "offset_delay_frames_median": float(np.median(offset)) if offset else float("nan"),
            "frame_f1": float(frame_f1), "false_closed_frames_pct": float(100 * np.mean(s[~y])) if np.any(~y) else 0.0,
            "blinks": int(n_gt), "frames": int(n_frames)}


# ------------------------------------------------------------------------------------------- methods
def hysteresis(p, close_th, open_th, segs):
    states = np.zeros(len(p), bool)
    for _, idx in segs:
        closed = False
        for i in idx:
            if not closed and p[i] >= close_th:
                closed = True
            elif closed and p[i] <= open_th:
                closed = False
            states[i] = closed
    return states


def run_filter(p, segs, fps, tau, close_th, open_th, adaptive):
    states = np.zeros(len(p), bool)
    for _, idx in segs:
        f = BlinkFilter(close_th, open_th, tau=tau, adaptive=adaptive)
        for k, i in enumerate(idx):
            f.update(float(p[i]), k / fps)
            states[i] = f.closed
    return states


def subset(segs, name):
    return [s for s in segs if s[0] == name]


def tune_hysteresis(p, labels, val_segs, objective="event_f1"):
    best = None
    for close_th in np.arange(0.2, 0.96, 0.05):
        for gap in (0.0, 0.1, 0.2, 0.3):
            open_th = close_th - gap
            if open_th < 0.02:
                continue
            m = evaluate_states(hysteresis(p, close_th, open_th, val_segs), labels, val_segs)
            if best is None or m[objective] > best[0]:
                best = (m[objective], float(close_th), float(open_th))
    return best[1], best[2]


def tune_filter(p, labels, val_segs, fps, adaptive, objective="event_f1"):
    best = None
    for tau in (0.0, 0.02, 0.036, 0.06, 0.1):
        for close_th in np.arange(0.2, 0.96, 0.05):
            for gap in (0.1, 0.2, 0.3):
                open_th = close_th - gap
                if open_th < 0.02:
                    continue
                m = evaluate_states(run_filter(p, val_segs, fps, tau, close_th, open_th, adaptive), labels, val_segs)
                if best is None or m[objective] > best[0]:
                    best = (m[objective], tau, float(close_th), float(open_th))
    return best[1:]


class CausalConv(nn.Module):
    def __init__(self, cin, hidden=32, k=3, layers=2):
        super().__init__()
        self.k = k
        convs, c = [], cin
        for _ in range(layers):
            convs.append(nn.Conv1d(c, hidden, k))
            c = hidden
        self.convs = nn.ModuleList(convs)
        self.out = nn.Conv1d(hidden, 1, 1)

    def forward(self, x):                    # x [B, T, C] -> logits [B, T]
        h = x.transpose(1, 2)
        for conv in self.convs:
            h = F.relu(conv(F.pad(h, (self.k - 1, 0))))      # left padding only: causal
        return self.out(h).squeeze(1)


class CausalGRU(nn.Module):
    def __init__(self, cin, hidden=32):
        super().__init__()
        self.gru = nn.GRU(cin, hidden, batch_first=True)
        self.out = nn.Linear(hidden, 1)

    def forward(self, x):
        return self.out(self.gru(x)[0]).squeeze(-1)


def features(logits):
    """Per-frame inputs: both eye logits (clipped) and their mean."""
    l = np.clip(logits, -8, 8) / 4
    return np.concatenate([l, l.mean(1, keepdims=True)], 1).astype(np.float32)


def train_net(kind, feats, labels, segs, device, seed, epochs=40, window=96, batch=64):
    torch.manual_seed(seed)
    rng = np.random.default_rng(seed)
    net = (CausalConv(feats.shape[1]) if kind == "conv" else CausalGRU(feats.shape[1])).to(device)
    opt = torch.optim.AdamW(net.parameters(), lr=2e-3, weight_decay=1e-4)
    train = [idx for split, idx in segs if split == "train" and len(idx) >= 8]
    lengths = np.array([len(i) for i in train], float)
    y_all = labels
    pos = np.mean(y_all[np.concatenate(train)] == 1)
    pos_weight = torch.tensor((1 - pos) / max(pos, 1e-3), device=device).clamp(max=10)
    steps = int(sum(lengths) / (window * batch) * 4) + 1
    val = [idx for split, idx in segs if split == "val"]
    best = (float("inf"), None)
    for epoch in range(epochs):
        net.train()
        for _ in range(steps):
            xs, ys = [], []
            for j in rng.choice(len(train), batch, p=lengths / lengths.sum()):
                idx = train[j]
                w = min(window, len(idx))
                s = rng.integers(0, len(idx) - w + 1)
                sel = idx[s:s + w]
                x = np.zeros((window, feats.shape[1]), np.float32)
                y = np.full(window, 0.5, np.float32)
                x[window - w:], y[window - w:] = feats[sel], y_all[sel]
                xs.append(x)
                ys.append(y)
            x = torch.from_numpy(np.stack(xs)).to(device)
            y = torch.from_numpy(np.stack(ys)).to(device)
            mask = (y != 0.5).float()
            loss = (F.binary_cross_entropy_with_logits(net(x), (y == 1).float(), pos_weight=pos_weight, reduction="none")
                    * mask).sum() / mask.sum()
            opt.zero_grad()
            loss.backward()
            opt.step()
        p_val = net_probs(net, feats, val, device)
        v = np.concatenate(val)
        m = y_all[v] != 0.5
        y = (y_all[v][m] == 1).astype(np.float32)
        pv = np.clip(p_val[v][m], 1e-6, 1 - 1e-6)
        val_loss = float(-np.mean(y * np.log(pv) * float(pos_weight) + (1 - y) * np.log(1 - pv)))
        if val_loss < best[0]:
            best = (val_loss, {k: t.detach().clone() for k, t in net.state_dict().items()})
    net.load_state_dict(best[1])
    return net


@torch.no_grad()
def net_probs(net, feats, idx_list, device):
    net.eval()
    p = np.full(len(feats), np.nan, np.float32)
    for idx in idx_list:
        x = torch.from_numpy(feats[idx][None]).to(device)
        p[idx] = torch.sigmoid(net(x)).cpu().numpy()[0]
    return p


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--encoder", required=True, help="run folder of the frozen eye-state model")
    ap.add_argument("--name", default=None)
    ap.add_argument("--fps", type=float, default=30.0)
    ap.add_argument("--seeds", type=int, nargs="+", default=[42, 1, 2])
    ap.add_argument("--epochs", type=int, default=40)
    args = ap.parse_args()
    device = torch.device("cuda")
    out_dir = RUNS / (args.name or f"temporal_{args.encoder}")
    out_dir.mkdir(parents=True, exist_ok=True)

    z = np.load(RTBENE_SEQ)
    labels, frame, subject, split = z["label"], z["frame"], z["subject"], z["split"]
    t0 = time.time()
    logits, enc_threshold, saw_rtbene = encode(args.encoder, z["images"], device)
    print(f"Encoded {len(logits):,} frames x 2 eyes with runs/{args.encoder} in {time.time() - t0:.0f}s")
    segs = segments(subject, frame, split)
    val_segs, test_segs = subset(segs, "val"), subset(segs, "test")
    # Hand-tuned filters have no learned weights: when the encoder never saw RT-BENE, their few parameters are tuned on
    # train + val subjects (12 people, more stable than 2). Otherwise the encoder's train-subject outputs are
    # in-sample, so only the validation subjects are used. Learned temporal nets always pick thresholds on val.
    tune_segs = val_segs if saw_rtbene else subset(segs, "train") + val_segs
    print(f"Filter tuning on {'val' if saw_rtbene else 'train+val'} subjects ({len(tune_segs)} segments)")
    p_frame = 1 / (1 + np.exp(-logits)).astype(np.float64)
    p_mean = p_frame.mean(1)

    results = {"encoder": args.encoder, "encoder_saw_rtbene": saw_rtbene, "fps_assumed": args.fps, "segments": {s: len(subset(segs, s)) for s in ("train", "val", "test")},
               "methods": {}}

    def report(name, states, params):
        m = evaluate_states(states, labels, test_segs)
        results["methods"][name] = {"test": m, "params": params}
        print(f"{name:<10} event F1 {m['event_f1']:.3f} (IoU50 {m['event_f1_iou50']:.3f}) P {m['event_precision']:.3f} "
              f"R {m['event_recall']:.3f} | false ev/1k fr {m['false_events_per_1000_frames']:.2f} | onset "
              f"{m['onset_delay_frames_median']:+.1f} offset {m['offset_delay_frames_median']:+.1f} fr | frame F1 "
              f"{m['frame_f1']:.3f} | false-closed {m['false_closed_frames_pct']:.2f}%  {params}")

    th = enc_threshold
    report("frame_raw", hysteresis(p_mean, th, th, test_segs), {"threshold": th, "note": "encoder threshold, no tuning"})
    c, o = tune_hysteresis(p_mean, labels, tune_segs)
    report("frame", hysteresis(p_mean, c, o, test_segs), {"close": c, "open": o})
    live = BlinkFilter(min(0.95, th + 0.1), max(0.05, th - 0.1))
    report("ema_live", run_filter(p_mean, test_segs, args.fps, live.tau, live.close_th, live.open_th, True),
           {"tau": live.tau, "close": live.close_th, "open": live.open_th, "note": "live defaults, adaptive"})
    tau, c, o = tune_filter(p_mean, labels, tune_segs, args.fps, adaptive=False)
    report("ema", run_filter(p_mean, test_segs, args.fps, tau, c, o, False), {"tau": tau, "close": c, "open": o})
    tau, c, o = tune_filter(p_mean, labels, tune_segs, args.fps, adaptive=True)
    report("ema_adapt", run_filter(p_mean, test_segs, args.fps, tau, c, o, True), {"tau": tau, "close": c, "open": o})

    feats = features(logits)
    for kind in ("conv", "gru"):
        per_seed = []
        for seed in args.seeds:
            net = train_net(kind, feats, labels, segs, device, seed, epochs=args.epochs)
            p_all = net_probs(net, feats, [i for _, i in segs], device)
            c, o = tune_hysteresis(p_all, labels, val_segs)
            states = hysteresis(p_all, c, o, test_segs)
            report(f"{kind}_s{seed}", states, {"close": c, "open": o, "parameters": sum(q.numel() for q in net.parameters())})
            per_seed.append(results["methods"][f"{kind}_s{seed}"]["test"])
        results["methods"][kind] = {"test_mean": {k: float(np.mean([m[k] for m in per_seed])) for k in per_seed[0]},
                                    "test_std": {k: float(np.std([m[k] for m in per_seed])) for k in per_seed[0]}}
    (out_dir / "temporal_metrics.json").write_text(json.dumps(results, indent=2), encoding="utf-8")
    print(f"saved {out_dir / 'temporal_metrics.json'}")


if __name__ == "__main__":
    main()
