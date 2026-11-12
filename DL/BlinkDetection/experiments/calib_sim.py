"""Does a per-player calibration fix the subjects with many false closures? Calibrate on the first third of each
subject's frames (median open p, median closed p -> thresholds, like live_test's C key), evaluate on the rest."""
import sys
sys.path.insert(0, ".")
import numpy as np
from blink_filter import BlinkFilter, thresholds_from_calibration
from common import RTBENE_SEQ
FPS = 30.0
z = np.load(RTBENE_SEQ)
sel = np.isin(z["split"], ["val", "test"])
LAB, FRM, SUB = z["label"][sel], z["frame"][sel], z["subject"][sel]
PE = np.load(sys.argv[1])
def runs(b):
    e, start = [], None
    for i, v in enumerate(list(b) + [False]):
        if v and start is None: start = i
        if not v and start is not None: e.append((start, i)); start = None
    return e
def replay(ps, fr, lab, close, open_, adaptive):
    f = BlinkFilter(close, open_, adaptive=adaptive); closed = np.zeros(len(ps), bool)
    for i in range(len(ps)):
        if i and fr[i] - fr[i - 1] > 3: f.reset()
        f.update(float(ps[i]), fr[i] / FPS); closed[i] = f.closed
    gt = [(a, b) for a, b in runs(lab > 0) if (lab[a:b] == 1).any()]
    amb = [(a, b) for a, b in runs(lab > 0) if not (lab[a:b] == 1).any()]
    hit = set(); fp = ff = 0
    for a, b in runs(closed):
        g = [k for k, (c, d) in enumerate(gt) if a < d and c < b]
        if g: hit.update(g)
        elif not any(a < d and c < b for c, d in amb): fp += 1; ff += b - a
    return len(hit), len(gt), fp, ff / FPS
tot = {}
for fusion in ("mean", "min"):
    p = PE.mean(1) if fusion == "mean" else PE.min(1)
    print(f"--- fusion {fusion}: subject | open p median/p90/p99 | closed p median | default -> calibrated (evaluated on last 2/3)")
    for s in np.unique(SUB):
        m = np.where(SUB == s)[0]; m = m[np.argsort(FRM[m])]
        fr, lab, ps = FRM[m], LAB[m], p[m]
        k = len(m) // 3
        o, c = ps[:k][lab[:k] == 0], ps[:k][lab[:k] == 1]
        th = thresholds_from_calibration(o, c) if len(c) >= 10 else None
        q = np.percentile(ps[lab == 0], [50, 90, 99])
        mins = (len(m) - k) / FPS / 60
        d = replay(ps[k:], fr[k:], lab[k:], 0.48, 0.28, True)
        line = f"{s} | {q[0]:.2f}/{q[1]:.2f}/{q[2]:.2f} | {np.median(ps[lab == 1]):.2f} | default hit {d[0]}/{d[1]} false {d[2]} ({d[2] / mins:.1f}/min, {d[3]:.1f}s)"
        for key, v in (("default", d),): 
            t = tot.setdefault((fusion, key), [0, 0, 0, 0.0, 0.0]); t[0] += v[0]; t[1] += v[1]; t[2] += v[2]; t[3] += v[3]; t[4] += mins
        if th:
            cgt = replay(ps[k:], fr[k:], lab[k:], th["close"], th["open"], False)
            line += f" -> calib close {th['close']:.2f} open {th['open']:.2f}: hit {cgt[0]}/{cgt[1]} false {cgt[2]} ({cgt[2] / mins:.1f}/min, {cgt[3]:.1f}s)"
        else:
            cgt = d; line += " -> calibration impossible (too few closed samples), keeps default"
        t = tot.setdefault((fusion, "calib"), [0, 0, 0, 0.0, 0.0]); t[0] += cgt[0]; t[1] += cgt[1]; t[2] += cgt[2]; t[3] += cgt[3]; t[4] += mins
        print(line)
for k, t in tot.items():
    print(k, f"recall {t[0] / t[1]:.2f} precision {t[0] / (t[0] + t[2]):.2f} false/min {t[2] / t[4]:.2f} falseClosed s/min {t[3] / t[4]:.3f}")
