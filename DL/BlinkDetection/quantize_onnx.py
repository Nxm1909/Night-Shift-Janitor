"""INT8 post-training static quantization (ONNX Runtime, QDQ) of an exported model, then FP32 vs INT8 comparison.

Calibration uses validation images of all datasets (clean and darkened, so dark-room activations are represented);
test images are only used for the final comparison. INT8 is kept only if it is actually faster without losing
accuracy - small models with a batch of two eyes can be dominated by overhead.

Example:
  python export_onnx.py --run rt_aug2_s42 --out models/candidate.onnx
  python quantize_onnx.py --onnx models/candidate.onnx
"""
import argparse
import json
import time
from pathlib import Path

import numpy as np
import onnxruntime as ort
import torch
from onnxruntime.quantization import CalibrationDataReader, QuantFormat, QuantType, quantize_static
from onnxruntime.quantization.shape_inference import quant_pre_process
from sklearn.metrics import f1_score

from data import corrupt, load_processed, split_indices, to_float

DOMAINS = ("mrl", "cew", "rtbene")


class Reader(CalibrationDataReader):
    def __init__(self, batches):
        self.it = iter(batches)

    def get_next(self):
        x = next(self.it, None)
        return None if x is None else {"eyes": x}


def as_input(images, idx, size, corruption="clean"):
    x = to_float(torch.from_numpy(images[idx]), size)
    if corruption != "clean":
        x = corrupt(x, corruption, seed=0)
    return x.numpy().astype(np.float32)


def run(session, x, batch=512):
    return np.concatenate([session.run(["p_closed"], {"eyes": x[s:s + batch]})[0] for s in range(0, len(x), batch)])


def latency(session, size, runs=300):
    pair = np.random.rand(2, 1, size, size).astype(np.float32)
    for _ in range(30):
        session.run(["p_closed"], {"eyes": pair})
    t0 = time.perf_counter()
    for _ in range(runs):
        session.run(["p_closed"], {"eyes": pair})
    return (time.perf_counter() - t0) / runs * 1000


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--onnx", type=Path, required=True)
    ap.add_argument("--calib", type=int, default=1500, help="calibration images")
    args = ap.parse_args()
    info = json.loads(args.onnx.with_suffix(".json").read_text(encoding="utf-8"))
    size, threshold = info["input_size"], info["threshold"]

    images, meta = load_processed()
    rng = np.random.default_rng(0)
    calib_idx = np.concatenate([rng.choice(split_indices(meta, "val", dataset=d), args.calib // 3, replace=False) for d in DOMAINS])
    half = len(calib_idx) // 2
    calib = np.concatenate([as_input(images, calib_idx[:half], size), as_input(images, calib_idx[half:], size, "dark")])
    batches = [calib[s:s + 64] for s in range(0, len(calib), 64)]

    pre = args.onnx.with_name(args.onnx.stem + "_pre.onnx")
    out = args.onnx.with_name(args.onnx.stem + "_int8.onnx")
    quant_pre_process(str(args.onnx), str(pre))
    quantize_static(str(pre), str(out), Reader(batches), quant_format=QuantFormat.QDQ, per_channel=True,
                    activation_type=QuantType.QUInt8, weight_type=QuantType.QInt8)
    pre.unlink(missing_ok=True)

    opts = ort.SessionOptions()
    opts.intra_op_num_threads = 4
    sessions = {"fp32": ort.InferenceSession(str(args.onnx), opts, providers=["CPUExecutionProvider"]),
                "int8": ort.InferenceSession(str(out), opts, providers=["CPUExecutionProvider"])}
    result = {"onnx": str(args.onnx.name), "int8": str(out.name), "size_kb": {}, "latency_ms_2eyes": {}, "f1": {}}
    result["size_kb"] = {"fp32": args.onnx.stat().st_size // 1024, "int8": out.stat().st_size // 1024}
    for name, s in sessions.items():
        result["latency_ms_2eyes"][name] = round(latency(s, size), 3)
        result["f1"][name] = {}
        for d in DOMAINS:
            idx = split_indices(meta, "test", dataset=d)
            y = meta["label_closed"].to_numpy()[idx]
            for corruption in ("clean", "very_dark"):
                p = run(s, as_input(images, idx, size, corruption))
                result["f1"][name][f"{d}_{corruption}"] = round(float(f1_score(y, p >= threshold)), 4)
    (args.onnx.with_name(args.onnx.stem + "_int8_report.json")).write_text(json.dumps(result, indent=2), encoding="utf-8")
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
