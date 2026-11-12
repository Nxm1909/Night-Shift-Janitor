"""Fairness-first operating point: sweep the live filter on RT-BENE val+test (clean) with per-eye probabilities.
Compares mean / min / max of the two eyes, close thresholds, and a minimum closed time before the game reacts."""
import sys
sys.path.insert(0, ".")
import numpy as np, torch
from blink_filter import BlinkFilter
from common import RTBENE_SEQ, RUNS
from models import ProbabilityHead, build_model
FPS = 30.0
z = np.load(RTBENE_SEQ)
sel = np.isin(z["split"], ["val", "test"])
IMG, LAB, FRM, SUB = z["images"][sel], z["label"][sel], z["frame"][sel], z["subject"][sel]
ck = torch.load(RUNS / "s5_kd_T2_a06_s42" / "best.pt", map_location="cpu", weights_only=False)
net = build_model(ck["model"], pretrained=False); net.load_state_dict(ck["state_dict"]); net = ProbabilityHead(net).eval().cuda()
with torch.no_grad():
    PE = np.concatenate([net(torch.from_numpy(IMG[i:i + 1024]).cuda().float().div_(255).view(-1, 1, 96, 96)).float().view(-1, 2).cpu().numpy()
                         for i in range(0, len(IMG), 1024)])
np.save(sys.argv[1], PE)
def runs(b):
    e, start = [], None
    for i, v in enumerate(list(b) + [False]):
        if v and start is None: start = i
        if not v and start is not None: e.append((start, i)); start = None
    return e
def replay(p, close, open_, hold=0, per_subject=False):
    tp = fp = fn = 0; ff = 0; total = 0; rows = []
    for s in np.unique(SUB):
        m = np.where(SUB == s)[0]; m = m[np.argsort(FRM[m])]
        fr, lab, ps = FRM[m], LAB[m], p[m]
        f = BlinkFilter(close, open_); closed = np.zeros(len(m), bool)
        for i in range(len(m)):
            if i and fr[i] - fr[i - 1] > 3: f.reset()
            f.update(float(ps[i]), fr[i] / FPS)
            closed[i] = f.closed and (fr[i] / FPS - f.closed_since) >= hold / FPS - 1e-6
        gt = [(a, b) for a, b in runs(lab > 0) if (lab[a:b] == 1).any()]
        amb = [(a, b) for a, b in runs(lab > 0) if not (lab[a:b] == 1).any()]
        hit = set(); sfp = sff = 0
        for a, b in runs(closed):
            g = [k for k, (c, d) in enumerate(gt) if a < d and c < b]
            if g: hit.update(g)
            elif not any(a < d and c < b for c, d in amb): sfp += 1; sff += b - a
        tp += len(hit); fn += len(gt) - len(hit); fp += sfp; ff += sff; total += len(m)
        rows.append((s, len(m) / FPS / 60, len(gt), len(hit), sfp, sff / FPS))
    mins = total / FPS / 60
    out = (tp / max(1, tp + fp), tp / max(1, tp + fn), fp / mins, ff / FPS / mins)
    return (out, rows) if per_subject else out
(_, rows) = replay(PE.mean(1), 0.48, 0.28, per_subject=True)
print("per subject (deployed settings): subject, minutes, blinks, detected, false closures, false closed s")
for r in rows: print(f"  {r[0]}  {r[1]:.1f} min  blinks {r[2]:3d} hit {r[3]:3d}  false {r[4]:3d} ({r[4] / r[1]:.1f}/min)  {r[5]:.1f}s")
print("fusion  close open hold | precision recall false/min falseClosed s/min")
for name, p in (("mean", PE.mean(1)), ("min", PE.min(1)), ("max", PE.max(1))):
    for close, open_ in ((0.48, 0.28), (0.6, 0.3), (0.7, 0.35), (0.8, 0.4)):
        for hold in (0, 2, 3):
            pr, rc, fm, fs = replay(p, close, open_, hold)
            print(f"{name:5s} {close:.2f} {open_:.2f} {hold} | {pr:.2f} {rc:.2f} {fm:5.2f} {fs:.3f}")
