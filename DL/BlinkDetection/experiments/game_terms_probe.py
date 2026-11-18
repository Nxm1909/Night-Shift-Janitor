"""Game-terms evaluation of the deployed blink model on RT-BENE val+test sequences (subjects not trained on).

Replays both-eye sequences through the live BlinkFilter (default thresholds, adaptive) and reports, per condition:
event precision / recall, false closures per minute, falsely-closed seconds per minute (what an honest player is
punished for), recall by blink length, onset delay. Conditions: clean, darker rooms, webcam gain noise, lower fps.
"""
import sys, json
sys.path.insert(0, ".")
import numpy as np, torch
from blink_filter import BlinkFilter
from common import RTBENE_SEQ, RUNS
from models import ProbabilityHead, build_model

RUN, FPS = "s5_kd_T2_a06_s42", 30.0
ck = torch.load(RUNS / RUN / "best.pt", map_location="cpu", weights_only=False)
net = build_model(ck["model"], pretrained=False); net.load_state_dict(ck["state_dict"])
net = ProbabilityHead(net).eval().cuda()
TH = float(ck["threshold"]); CLOSE, OPEN = min(0.95, TH + 0.1), max(0.05, TH - 0.1)

z = np.load(RTBENE_SEQ)
sel = np.isin(z["split"], ["val", "test"])
IMG, LAB, FRM, SUB = z["images"][sel], z["label"][sel], z["frame"][sel], z["subject"][sel]
print(f"model {RUN} th {TH} close {CLOSE:.2f} open {OPEN:.2f} | frames {len(LAB)} = {len(LAB)/FPS/60:.1f} min, subjects {len(np.unique(SUB))}")

def corrupt(x, kind, g):
    """x float [N,1,96,96] in 0..1 on GPU."""
    def photo(x, gamma, contrast, bright):
        x = x.clamp(1e-4, 1).pow(gamma); m = x.mean(dim=(1, 2, 3), keepdim=True)
        return ((x - m) * contrast + m) * bright
    def noise(x, s): return x + torch.randn(x.shape, generator=g, device=x.device) * s
    if kind == "clean": return x
    if kind == "dark": return noise(photo(x, 1.6, 0.8, 0.35), 0.03)
    if kind == "very_dark": return noise(photo(x, 2.2, 0.7, 0.18), 0.05)
    if kind.startswith("very_dark+gain"):          # same, then a simple exposure fix: scale to mean 0.35
        y = noise(photo(x, 2.2, 0.7, 0.18), 0.05)
        return y * (0.35 / y.mean(dim=(1, 2, 3), keepdim=True).clamp_min(1e-3))
    if kind.startswith("gain_noise"):               # webcam auto-gain in the dark: brightness kept, noise amplified
        return noise(x, float(kind.split("_")[-1]))
    raise ValueError(kind)

@torch.no_grad()
def probs(kind):
    g = torch.Generator(device="cuda").manual_seed(0); out = []
    for i in range(0, len(IMG), 1024):
        x = torch.from_numpy(IMG[i:i + 1024]).cuda().float().div_(255).view(-1, 1, 96, 96)
        x = corrupt(x, kind, g).clamp(0, 1)
        out.append(net(x).float().view(-1, 2).mean(1).cpu().numpy())
    return np.concatenate(out)

def runs(b):
    e, start = [], None
    for i, v in enumerate(list(b) + [False]):
        if v and start is None: start = i
        if not v and start is not None: e.append((start, i)); start = None
    return e

def replay(p, step=1):
    """step: use every step-th frame (30/step fps). Returns dict of game-terms metrics."""
    tp = fp = fn = 0; false_frames = 0; total = 0; delays = []; by_len = {}
    for s in np.unique(SUB):
        m = np.where(SUB == s)[0]; m = m[np.argsort(FRM[m])]
        fr, lab, ps = FRM[m], LAB[m], p[m]
        f = BlinkFilter(CLOSE, OPEN); closed = np.zeros(len(m), bool); state = False
        for i in range(len(m)):
            if i and fr[i] - fr[i - 1] > 3: f.reset(); state = False
            if i % step == 0:
                f.update(float(ps[i]), fr[i] / FPS); state = f.closed
            closed[i] = state
        gt = [(a, b) for a, b in runs(lab > 0) if (lab[a:b] == 1).any()]
        amb = [(a, b) for a, b in runs(lab > 0) if not (lab[a:b] == 1).any()]
        pr = runs(closed); hit = {}
        for a, b in pr:
            g = [k for k, (c, d) in enumerate(gt) if a < d and c < b]
            if g:
                for k in g: hit.setdefault(k, a)
            elif not any(a < d and c < b for c, d in amb):
                fp += 1; false_frames += b - a
        for k, (c, d) in enumerate(gt):
            L = d - c; key = "<=4f (<=133ms)" if L <= 4 else "5-8f" if L <= 8 else "9-15f" if L <= 15 else ">15f (>0.5s)"
            n, h = by_len.get(key, (0, 0)); by_len[key] = (n + 1, h + (k in hit))
            if k in hit: delays.append(hit[k] - c)
        tp += len(hit); fn += len(gt) - len(hit); total += len(m)
    minutes = total / FPS / 60
    prec, rec = tp / max(1, tp + fp), tp / max(1, tp + fn)
    return {"precision": round(prec, 3), "recall": round(rec, 3), "blinks": tp + fn,
            "false_closures_per_min": round(fp / minutes, 2), "false_closed_sec_per_min": round(false_frames / FPS / minutes, 3),
            "onset_delay_frames_median": float(np.median(delays)) if delays else None,
            "onset_delay_frames_p90": float(np.percentile(delays, 90)) if delays else None,
            "recall_by_len": {k: f"{h}/{n} = {h / n:.2f}" for k, (n, h) in sorted(by_len.items())}}

res = {}
P = {}
for kind in ("clean", "dark", "very_dark", "very_dark+gain", "gain_noise_0.05", "gain_noise_0.10", "gain_noise_0.15", "gain_noise_0.25"):
    P[kind] = probs(kind)
    lab = LAB
    o, c = P[kind][lab == 0], P[kind][lab == 1]
    r = replay(P[kind]); r["mean_p_open"] = round(float(o.mean()), 3); r["mean_p_closed"] = round(float(c.mean()), 3)
    res[kind] = r
    print(f"{kind:16s} P {r['precision']:.2f} R {r['recall']:.2f} false/min {r['false_closures_per_min']:5.2f} falseClosed s/min {r['false_closed_sec_per_min']:.3f} "
          f"onset med {r['onset_delay_frames_median']} p90 {r['onset_delay_frames_p90']} | p open {r['mean_p_open']:.2f} closed {r['mean_p_closed']:.2f}")
print("recall by blink length (clean):", res["clean"]["recall_by_len"])
for step in (2, 3, 4):
    r = replay(P["clean"], step); res[f"fps_{30 // step if 30 % step == 0 else round(30 / step, 1)}"] = r
    print(f"fps {30 / step:4.1f}  P {r['precision']:.2f} R {r['recall']:.2f} false/min {r['false_closures_per_min']:5.2f} onset med {r['onset_delay_frames_median']} | {r['recall_by_len']}")
json.dump(res, open(sys.argv[1], "w"), indent=1)
