"""Combine several training seeds per configuration and test whether differences are real.

For every configuration (a group of runs that differ only by seed): mean +- std over seeds of the test metrics
written by evaluate.py (runs/<run>/metrics.json). For every configuration compared with the baseline: a paired
bootstrap over test *groups* (MRL / RT-BENE subjects, CEW faces) of the difference in F1, averaged over seeds.
Groups are resampled per dataset, so the confidence interval reflects how much the result depends on which people
are in the test set. MRL has only 5 and RT-BENE 4 test subjects: their intervals are coarse.

Example:
  python aggregate.py --group base=base_s42,base_s1,base_s2 --group rt=rt_s42,rt_s1,rt_s2 --baseline base --out seeds.md
"""
import argparse
import sys
import json

import numpy as np

from common import RUNS

DOMAINS = ("mrl", "cew", "rtbene")
METRICS = [("mrl", "MRL F1"), ("cew", "CEW F1"), ("rtbene", "RT-BENE F1"), ("mean_f1", "Mean F1"),
           ("robustness_mean", "Robust A"), ("very_dark", "very_dark"), ("heldout_mean", "Held-out B"),
           ("latency_ms_cpu", "CPU ms")]


def metric(m, key):
    if key in DOMAINS:
        return m["datasets"][key]["f1"]
    if key == "very_dark":
        return m["robustness"]["very_dark"]
    return m[key]


def group_counts(run, domain, suffix=""):
    """Per test group: TP, FP, FN at the run's threshold."""
    z = np.load(RUNS / run / f"test_probs{suffix}.npz")
    th = json.loads((RUNS / run / f"metrics{suffix}.json").read_text(encoding="utf-8"))["threshold"]
    p, y, g = z[f"{domain}_p"], z[f"{domain}_y"].astype(bool), z[f"{domain}_group"]
    pred = p >= th
    groups, inv = np.unique(g, return_inverse=True)
    tp = np.bincount(inv, weights=pred & y, minlength=len(groups))
    fp = np.bincount(inv, weights=pred & ~y, minlength=len(groups))
    fn = np.bincount(inv, weights=~pred & y, minlength=len(groups))
    return groups, np.stack([tp, fp, fn], 1)


def f1_from(c):
    tp, fp, fn = c[..., 0], c[..., 1], c[..., 2]
    return 2 * tp / np.maximum(1e-9, 2 * tp + fp + fn)


def bootstrap_delta(runs_a, runs_b, n_boot=2000, seed=0):
    rng = np.random.default_rng(seed)
    out = {}
    deltas_mean = np.zeros(n_boot)
    for d in DOMAINS:
        ca = [group_counts(r, d) for r in runs_a]
        cb = [group_counts(r, d) for r in runs_b]
        groups = ca[0][0]
        assert all((c[0] == groups).all() for c in ca + cb)
        A = np.stack([c[1] for c in ca])          # [seeds, groups, 3]
        B = np.stack([c[1] for c in cb])
        idx = rng.integers(0, len(groups), size=(n_boot, len(groups)))
        fa = f1_from(A[:, idx].sum(2)).mean(0)     # [n_boot], averaged over seeds
        fb = f1_from(B[:, idx].sum(2)).mean(0)
        delta = fb - fa
        point = f1_from(B.sum(1)).mean() - f1_from(A.sum(1)).mean()
        out[d] = (float(point), float(np.percentile(delta, 2.5)), float(np.percentile(delta, 97.5)), len(groups))
        deltas_mean += delta / len(DOMAINS)
    pa = np.mean([out[d][0] for d in DOMAINS])
    out["mean_f1"] = (float(pa), float(np.percentile(deltas_mean, 2.5)), float(np.percentile(deltas_mean, 97.5)), None)
    return out


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--group", action="append", required=True, help="name=run1,run2,...")
    ap.add_argument("--baseline", help="group name to compare the others with")
    ap.add_argument("--out", default="seeds.md")
    args = ap.parse_args()
    groups = {}
    for g in args.group:
        name, runs = g.split("=")
        groups[name] = runs.split(",")

    lines = ["# Seed-averaged results (test sets, mean ± std over seeds)", "",
             "| Config | Seeds | " + " | ".join(label for _, label in METRICS) + " |", "|" + "---|" * (len(METRICS) + 2)]
    for name, runs in groups.items():
        ms = [json.loads((RUNS / r / "metrics.json").read_text(encoding="utf-8")) for r in runs]
        cells = []
        for key, _ in METRICS:
            v = np.array([metric(m, key) for m in ms])
            cells.append(f"{v.mean():.1f} ± {v.std():.1f}" if key == "latency_ms_cpu" else f"{v.mean():.4f} ± {v.std():.4f}")
        lines.append(f"| {name} | {len(runs)} | " + " | ".join(cells) + " |")

    if args.baseline:
        lines += ["", f"## Difference vs `{args.baseline}` (F1, seed-averaged; 95% bootstrap CI over test people / faces)", "",
                  "| Config | " + " | ".join(f"Δ {d.upper()} F1" for d in DOMAINS) + " | Δ Mean F1 |", "|---|---|---|---|---|"]
        for name, runs in groups.items():
            if name == args.baseline:
                continue
            res = bootstrap_delta(groups[args.baseline], runs)
            cells = []
            for d in DOMAINS + ("mean_f1",):
                pt, lo, hi, n = res[d]
                star = " ✱" if lo > 0 or hi < 0 else ""
                cells.append(f"{pt:+.4f} [{lo:+.4f}, {hi:+.4f}]{star}")
            lines.append(f"| {name} | " + " | ".join(cells) + " |")
        lines += ["", "✱ = the 95% interval excludes 0. Test groups: MRL 5 subjects, CEW 363 faces, RT-BENE 4 subjects "
                      "(intervals over 4-5 people are coarse)."]
    (RUNS / args.out).write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("\n".join(lines))


if __name__ == "__main__":
    main()
