"""Phase 5 - Send the player's eye state to Unity over UDP (localhost) while the game runs.

Every camera frame (~30 Hz) one JSON line is sent to 127.0.0.1:5065, read by PlayerBlinkInput.cs:
  {"seq": 1234, "t": 41.27, "backend": "cnn", "face": true, "closed": false, "held": false, "pose_ok": true,
   "p": 0.12, "blinks": 17, "long_closures": 2}
No face in view -> face=false, closed=false (treated as eyes open).
Uses the calibration and crop size saved by live_test.py (runs/calibration.json) when present.

Examples:
  python blink_bridge.py                      CNN, no window
  python blink_bridge.py --preview            with a small preview window
  python blink_bridge.py --backend ear        geometry baseline instead of the CNN
"""
import argparse
import json
import socket
import sys
import time
from pathlib import Path

import cv2

from common import DEFAULT_ONNX, UDP_HOST, UDP_PORT
from pipeline import BACKENDS, BlinkPipeline, open_camera


class StageProfile:
    """Collects per-frame stage timings and prints p50 / p95 every `period` seconds."""

    def __init__(self, period):
        self.period, self.rows, self.last = period, [], time.perf_counter()

    def add(self, cam_ms, reading):
        stage = reading.stage_ms or {}
        self.rows.append({"camera": cam_ms, **stage, "pipeline": reading.process_ms,
                          "frame": cam_ms + reading.process_ms, "face": float(reading.face)})
        if time.perf_counter() - self.last < self.period:
            return
        import numpy as np
        keys = [k for k in self.rows[0] if k != "face"]
        parts = []
        for k in keys:
            v = np.array([r[k] for r in self.rows if k in r])
            parts.append(f"{k} {np.percentile(v, 50):.1f}/{np.percentile(v, 95):.1f}")
        coverage = 100 * np.mean([r["face"] for r in self.rows])
        sys.stdout.write(f"\n[profile ms p50/p95, {len(self.rows)} frames, face {coverage:.0f}%] "
                         + " | ".join(parts) + "\n")
        self.rows, self.last = [], time.perf_counter()


class HandFrameShare:
    """Shares raw camera frames with Unity's hand-sigil panel (WebcamHandTracker.cs) through named shared memory.

    Unity cannot read the OBS Virtual Camera through WebCamTexture (black frames), while this process already owns
    the camera, so frames are copied only while Unity asks for them (it refreshes `requestMs` every frame).
    Layout (little endian): 0 int32 version | 8 int64 requestMs | 16 int64 seq (odd while writing) |
    24 int32 width | 28 int32 height | 32 int32 channels | 64.. RGB24 rows bottom-up (Texture2D layout).
    """
    NAME = "NSJ_HandFrames"
    HEADER = 64
    CAPACITY = HEADER + 1280 * 720 * 3

    def __init__(self):
        import mmap
        self.mem = mmap.mmap(-1, self.CAPACITY, tagname=self.NAME)
        self.mem[0:4] = (1).to_bytes(4, "little")
        self.seq = 0

    def wanted(self):
        request = int.from_bytes(self.mem[8:16], "little", signed=True)
        return 0 <= time.time() * 1000 - request < 1000

    def publish(self, frame):
        height, width = frame.shape[:2]
        size = width * height * 3
        if self.HEADER + size > self.CAPACITY:
            return
        rgb = frame[::-1, :, ::-1].tobytes()   # BGR top-down -> RGB bottom-up
        self.seq += 1                          # odd: writing
        self.mem[16:24] = self.seq.to_bytes(8, "little")
        self.mem[24:36] = width.to_bytes(4, "little") + height.to_bytes(4, "little") + (3).to_bytes(4, "little")
        self.mem[self.HEADER:self.HEADER + size] = rgb
        self.seq += 1                          # even: complete
        self.mem[16:24] = self.seq.to_bytes(8, "little")

    def close(self):
        self.mem.close()


def send(sock, packet, target):
    """Fire-and-forget. On Windows a UDP send to a port nobody listens on (Unity not in Play mode yet)
    makes the next socket call raise ConnectionResetError; that must not stop the bridge."""
    try:
        sock.sendto(json.dumps(packet).encode("utf-8"), target)
    except OSError:
        pass


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--backend", choices=BACKENDS, default="cnn")
    ap.add_argument("--model", type=Path, default=DEFAULT_ONNX)
    ap.add_argument("--camera", type=int, default=0)
    ap.add_argument("--host", default=UDP_HOST)
    ap.add_argument("--port", type=int, default=UDP_PORT)
    ap.add_argument("--crop-scale", type=float)
    ap.add_argument("--preview", action="store_true")
    ap.add_argument("--tta", action="store_true", help="also classify the mirrored eye and average (slower)")
    ap.add_argument("--profile", type=float, default=0, metavar="SECONDS",
                    help="print p50 / p95 time of every pipeline stage every SECONDS (camera, MediaPipe, crop, model, ...)")
    args = ap.parse_args()

    pipe = BlinkPipeline(args.model, args.crop_scale, tta=args.tta)
    cap = open_camera(args.camera)
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    target = (args.host, args.port)
    filt = pipe.filters[args.backend]
    model = f"{pipe.classifier.name} {pipe.classifier.input_size}px" if args.backend == "cnn" else args.backend
    print(f"Blink bridge -> udp://{args.host}:{args.port} | method {args.backend} ({model}) | "
          f"close>{filt.close_th:.2f} open<{filt.open_th:.2f} | "
          f"{'adaptive baseline' if filt.adaptive else 'calibrated'} | crop {pipe.crop_scale:.2f}")
    print("Start Play Mode in Unity. Ctrl+C to stop.\n")

    seq, frames, last_report = 0, 0, time.perf_counter()
    profile = StageProfile(args.profile)
    hand_frames = HandFrameShare()
    try:
        while True:
            t_cam = time.perf_counter()
            ok, frame = cap.read()
            cam_ms = (time.perf_counter() - t_cam) * 1000
            if not ok:
                print("\nCamera frame lost.")
                break
            if hand_frames.wanted():
                hand_frames.publish(frame)
            r = pipe.step(frame)
            if args.profile:
                profile.add(cam_ms, r)
            closed = bool(r.face and filt.closed)
            packet = {"seq": seq, "t": round(r.t, 3), "backend": args.backend, "face": bool(r.face),
                      "closed": closed, "held": bool(r.face and filt.held), "pose_ok": bool(r.reliable),
                      "p": round(r.p[args.backend], 3) if r.face else 0.0, "blinks": filt.blinks,
                      "long_closures": filt.long_closures, "smile": round(filt.smile_level, 2) if r.face else 0.0}
            send(sock, packet, target)
            seq += 1
            frames += 1
            if r.events[args.backend] == "blink":
                sys.stdout.write(f"\r[{r.t:7.2f}s] blink #{filt.blinks}{' ' * 40}\n")

            now = time.perf_counter()
            if now - last_report >= 0.5:
                fps = frames / (now - last_report)
                frames, last_report = 0, now
                state = filt.state if r.face else "NO FACE"
                sys.stdout.write(f"\r{fps:5.1f} fps | face {'yes' if r.face else 'no '} | "
                                 f"p={packet['p']:.2f} | {state:<7} | blinks {filt.blinks:<4} | {r.process_ms:4.1f} ms ")
                sys.stdout.flush()

            if args.preview:
                view = cv2.flip(frame, 1)
                state = filt.state if r.face else "NO FACE"
                color = (90, 200, 90) if state == "OPEN" else (60, 60, 255) if r.face else (150, 150, 150)
                cv2.putText(view, f"{state}  p={packet['p']:.2f}  blinks {filt.blinks}", (10, 30),
                            cv2.FONT_HERSHEY_SIMPLEX, 0.8, color, 2, cv2.LINE_AA)
                cv2.imshow("Blink bridge", view)
                if cv2.waitKey(1) & 0xFF in (ord("q"), 27):
                    break
    except KeyboardInterrupt:
        pass
    finally:
        send(sock, {"seq": seq, "t": 0, "backend": args.backend, "face": False, "closed": False,
                    "held": False, "p": 0.0, "blinks": filt.blinks}, target)
        sock.close()
        hand_frames.close()
        cap.release()
        cv2.destroyAllWindows()
        pipe.close()
        print("\nBridge stopped.")


if __name__ == "__main__":
    main()
