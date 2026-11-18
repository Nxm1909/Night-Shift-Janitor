"""Phase 3 - Export a trained run to ONNX and verify it against PyTorch.

Input  "eyes"     float32 [N, 1, S, S], grayscale eye crops in [0, 1] (S = the model's input size, 64 or 96)
Output "p_closed" float32 [N], probability that each eye is closed
Opset 15 keeps the model loadable by Unity Inference Engine later. The sidecar JSON tells the live pipeline the
input size, decision threshold and crop scale.

Example:
  python export_onnx.py --run effnet_ft                -> models/blink_cnn.onnx + models/blink_cnn.json (used live)
  python export_onnx.py --run cnn_v2 --out models/blink_cnn_small.onnx
"""
import argparse
import json
import time
import warnings
from pathlib import Path

import numpy as np
import onnxruntime as ort
import torch

from common import DEFAULT_CROP_SCALE, DEFAULT_ONNX, RUNS
from data import load_processed, split_indices, to_float
from models import ProbabilityHead, build_model


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--run", default="effnet_ft")
    ap.add_argument("--out", type=Path, default=DEFAULT_ONNX)
    ap.add_argument("--opset", type=int, default=15)
    args = ap.parse_args()

    run_dir = RUNS / args.run
    ckpt = torch.load(run_dir / "best.pt", map_location="cpu", weights_only=False)
    model = build_model(ckpt["model"], pretrained=False)
    model.load_state_dict(ckpt["state_dict"])
    size = ckpt.get("input_size", model.input_size)
    wrapped = ProbabilityHead(model).eval()

    args.out.parent.mkdir(parents=True, exist_ok=True)
    dummy = torch.rand(2, 1, size, size)
    with warnings.catch_warnings():  # the TorchScript exporter is deprecated but gives a plain opset-15 graph
        warnings.simplefilter("ignore")
        torch.onnx.export(wrapped, (dummy,), str(args.out), input_names=["eyes"], output_names=["p_closed"],
                          dynamic_axes={"eyes": {0: "n"}, "p_closed": {0: "n"}}, opset_version=args.opset, dynamo=False)
    print(f"Exported {args.out} ({args.out.stat().st_size / 1024:.0f} KB, opset {args.opset}, input {size}x{size})")

    images, meta = load_processed()
    idx = np.concatenate([split_indices(meta, "test", limit=800, dataset="mrl"), split_indices(meta, "test", limit=200, dataset="cew")])
    x = to_float(torch.from_numpy(images[idx]), size).numpy().astype(np.float32)
    with torch.no_grad():
        ref = wrapped(torch.from_numpy(x)).numpy()
    session = ort.InferenceSession(str(args.out), providers=["CPUExecutionProvider"])
    out = session.run(["p_closed"], {"eyes": x})[0]
    max_diff = float(np.abs(out - ref).max())
    agree = float(((out >= ckpt["threshold"]) == (ref >= ckpt["threshold"])).mean())
    pair = x[:2]
    for _ in range(20):
        session.run(["p_closed"], {"eyes": pair})
    t0 = time.perf_counter()
    for _ in range(200):
        session.run(["p_closed"], {"eyes": pair})
    ms = (time.perf_counter() - t0) / 200 * 1000
    print(f"PyTorch vs ONNX Runtime on {len(idx)} test images: max |diff| = {max_diff:.2e}, "
          f"decision agreement = {100 * agree:.2f}% | ONNX Runtime CPU {ms:.2f} ms per frame (2 eyes)")
    if max_diff > 1e-3 or agree < 0.999:
        raise SystemExit("Verification failed: ONNX output differs from PyTorch.")

    info = {"model": ckpt["model"], "run": args.run, "epoch": ckpt["epoch"], "threshold": ckpt["threshold"],
            "input_size": size,
            "input": {"name": "eyes", "shape": ["N", 1, size, size], "range": [0, 1],
                      "format": "grayscale eye crop, eye corners horizontal, square side = crop_scale x corner distance"},
            "output": {"name": "p_closed", "shape": ["N"], "meaning": "probability that the eye is closed"},
            "crop_scale": DEFAULT_CROP_SCALE, "opset": args.opset, "onnx_cpu_ms_per_frame": round(ms, 2)}
    metrics_path = run_dir / "metrics.json"
    if metrics_path.exists():
        m = json.loads(metrics_path.read_text(encoding="utf-8"))
        info["test_metrics"] = {"datasets": m.get("datasets"), "robustness": m.get("robustness"),
                                "robustness_mean": m.get("robustness_mean")}
    info_path = args.out.with_suffix(".json")
    info_path.write_text(json.dumps(info, indent=2), encoding="utf-8")
    print(f"Wrote {info_path}")
    if args.out.resolve() == DEFAULT_ONNX.resolve():
        print("Verification OK. The live pipeline (live_test.py / blink_bridge.py / Unity Play) now uses this model.")
    else:
        print(f"Verification OK. Use it live with: blink_bridge.py --model {args.out}")


if __name__ == "__main__":
    main()
