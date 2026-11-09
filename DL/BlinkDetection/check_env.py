"""Phase 0 - Check GPU, webcam and MediaPipe before training / live tests."""
import argparse
import time

import cv2
import numpy as np
import torch

from common import DEFAULT_ONNX, FACE_LANDMARKER


def check_gpu():
    if not torch.cuda.is_available():
        return False, "torch.cuda.is_available() is False (install torch from the cu128 index)"
    name = torch.cuda.get_device_name(0)
    cap = torch.cuda.get_device_capability(0)
    a = torch.randn(2048, 2048, device="cuda")
    torch.cuda.synchronize()
    t0 = time.perf_counter()
    for _ in range(20):
        a @ a
    torch.cuda.synchronize()
    ms = (time.perf_counter() - t0) / 20 * 1000
    return True, f"{name}, compute capability {cap}, torch {torch.__version__} (CUDA {torch.version.cuda}), matmul 2048^2 {ms:.2f} ms"


def check_camera(index):
    from pipeline import open_camera
    cap = open_camera(index)
    t0, frames = time.perf_counter(), 0
    frame = None
    while frames < 60:
        ok, frame = cap.read()
        if not ok:
            break
        frames += 1
    elapsed = time.perf_counter() - t0
    cap.release()
    if frames < 60:
        return False, f"only {frames} frames read", None
    return True, f"camera {index}: {frame.shape[1]}x{frame.shape[0]} at {frames / elapsed:.1f} fps", frame


def check_mediapipe(frame):
    from eye_crop import EyeCropper
    cropper = EyeCropper(FACE_LANDMARKER)
    obs = None
    for i in range(5):     # a few frames so VIDEO-mode tracking settles
        obs = cropper.process(frame, i * 33)
    cropper.close()
    if not obs.face:
        return True, "loaded, but no face in the test frame (sit in front of the camera and re-run)"
    return True, f"face found, EAR {obs.ear:.3f}, eyeBlink {obs.blend:.2f}"


def main():
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--camera", type=int, default=0)
    args = ap.parse_args()

    ok, msg = check_gpu()
    print(f"[{'OK' if ok else 'FAIL'}] GPU        {msg}")
    try:
        ok_cam, msg, frame = check_camera(args.camera)
    except SystemExit as e:
        ok_cam, msg, frame = False, str(e), None
    print(f"[{'OK' if ok_cam else 'FAIL'}] Webcam     {msg}")
    if frame is not None:
        ok_mp, msg = check_mediapipe(frame)
        print(f"[{'OK' if ok_mp else 'FAIL'}] MediaPipe  {msg}")
    else:
        print("[SKIP] MediaPipe  no camera frame")
    print(f"[{'OK' if DEFAULT_ONNX.exists() else '..'}] Model      "
          + (f"{DEFAULT_ONNX.name} present" if DEFAULT_ONNX.exists() else "blink_cnn.onnx not exported yet (train first)"))


if __name__ == "__main__":
    main()
