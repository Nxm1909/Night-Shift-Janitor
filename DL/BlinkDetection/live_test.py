"""Phase 4 - Live webcam test of the blink detector with an on-screen debug view.

Shows the mirrored webcam image, both eye crops fed to the CNN, and P(closed) / state / blink count
for three methods side by side: our CNN, EAR (geometry baseline) and MediaPipe's eyeBlink blendshape.

Keys:
  Q / Esc  quit                     C  calibrate (3 s eyes open, then 3 s eyes closed; beeps guide you)
  S        save current eye crops    R  reset blink counters
  [ / ]    crop size -/+ 0.1         1 / 2 / 3  primary method: CNN / EAR / blendshape
Calibration and crop size are saved to runs/calibration.json and reused by blink_bridge.py.
"""
import argparse
import threading
import time
from pathlib import Path

import cv2
import numpy as np

from blink_filter import thresholds_from_calibration
from common import DEFAULT_ONNX, RUNS
from pipeline import BACKENDS, BlinkPipeline, open_camera, save_calibration

LABELS = {"cnn": "DL model (ours)", "ear": "EAR baseline", "blendshape": "MediaPipe blend"}
COLORS = {"OPEN": (90, 200, 90), "CLOSED": (60, 160, 255), "HELD": (60, 60, 255), "NO FACE": (150, 150, 150)}
PANEL_W = 330


def beep(freq=880, ms=150):
    def run():
        try:
            import winsound
            winsound.Beep(freq, ms)
        except Exception:
            pass
    threading.Thread(target=run, daemon=True).start()


class Calibration:
    PHASES = (("open", 3.0, "KEEP EYES OPEN, look at the screen"), ("closed", 3.0, "CLOSE YOUR EYES (wait for beep)"))

    def __init__(self):
        self.phase = -1
        self.samples = {b: {"open": [], "closed": []} for b in BACKENDS}
        self.started = 0.0

    @property
    def active(self):
        return self.phase >= 0

    def start(self):
        self.phase, self.started = 0, time.perf_counter()
        self.samples = {b: {"open": [], "closed": []} for b in BACKENDS}
        beep(660)

    def message(self):
        if not self.active:
            return None
        name, duration, text = self.PHASES[self.phase]
        left = duration - (time.perf_counter() - self.started)
        return f"CALIBRATING: {text}  {max(0, left):.1f}s"

    def feed(self, reading):
        """Collect samples; returns the result dict when finished."""
        if not self.active:
            return None
        name, duration, _ = self.PHASES[self.phase]
        elapsed = time.perf_counter() - self.started
        if reading.face and elapsed > 0.5:         # skip the reaction time at the start of each phase
            for b in BACKENDS:
                self.samples[b][name].append(reading.p[b])
        if elapsed < duration:
            return None
        self.phase += 1
        self.started = time.perf_counter()
        if self.phase < len(self.PHASES):
            beep(880)
            return None
        self.phase = -1
        beep(1200, 250)
        return {b: thresholds_from_calibration(s["open"], s["closed"]) for b, s in self.samples.items()}


def draw_bar(img, x, y, w, h, p, close_th, open_th, color):
    cv2.rectangle(img, (x, y), (x + w, y + h), (60, 60, 60), -1)
    if np.isfinite(p):
        cv2.rectangle(img, (x, y), (x + int(w * float(np.clip(p, 0, 1))), y + h), color, -1)
    for th, c in ((close_th, (0, 0, 255)), (open_th, (0, 200, 255))):
        tx = x + int(w * th)
        cv2.line(img, (tx, y - 3), (tx, y + h + 3), c, 2)


def render(frame, reading, pipe, primary, fps, message):
    h, w = frame.shape[:2]
    view = frame.copy()
    if reading.face:
        for quad in reading.obs.quads:
            cv2.polylines(view, [quad.reshape(-1, 1, 2)], True, (0, 255, 255), 1, cv2.LINE_AA)
    view = cv2.flip(view, 1)    # mirror like a selfie camera

    panel = np.full((h, PANEL_W, 3), 24, np.uint8)
    y = 12
    if reading.face:
        for i, crop in enumerate(reading.obs.crops):
            big = cv2.cvtColor(cv2.resize(crop, (128, 128), interpolation=cv2.INTER_AREA), cv2.COLOR_GRAY2BGR)
            x = 18 + i * 150
            panel[y:y + 128, x:x + 128] = big
            p = reading.eye_p[i]
            cv2.putText(panel, f"{'R' if i == 0 else 'L'} eye p={p:.2f}", (x, y + 146),
                        cv2.FONT_HERSHEY_SIMPLEX, 0.45, (220, 220, 220), 1, cv2.LINE_AA)
    else:
        cv2.putText(panel, "NO FACE", (110, 80), cv2.FONT_HERSHEY_SIMPLEX, 0.8, COLORS["NO FACE"], 2, cv2.LINE_AA)
    y = 175
    for b in BACKENDS:
        f = pipe.filters[b]
        state = f.state if reading.face else "NO FACE"
        color = COLORS[state]
        label = ("> " if b == primary else "  ") + LABELS[b]
        cv2.putText(panel, label, (10, y), cv2.FONT_HERSHEY_SIMPLEX, 0.5,
                    (255, 255, 255) if b == primary else (170, 170, 170), 1, cv2.LINE_AA)
        cv2.putText(panel, f"blinks {f.blinks}", (240, y), cv2.FONT_HERSHEY_SIMPLEX, 0.45, (220, 220, 220), 1, cv2.LINE_AA)
        draw_bar(panel, 18, y + 10, 200, 14, reading.p[b], f.effective_close, f.effective_open, color)
        cv2.putText(panel, state, (230, y + 23), cv2.FONT_HERSHEY_SIMPLEX, 0.5, color, 2, cv2.LINE_AA)
        y += 58
    f = pipe.filters["cnn"]
    if reading.face and pipe.pose_baseline is not None:
        dy, dp = reading.obs.yaw - pipe.pose_baseline[0], reading.obs.pitch - pipe.pose_baseline[1]
        pose = f"head d-yaw {dy:+5.1f} d-pitch {dp:+5.1f} " + ("ok" if reading.reliable else "IGNORED")
    else:
        pose = "head pose -"
    base = f"open baseline {f.baseline:.2f}" if f.adaptive and f.baseline is not None else ("calibrated" if not f.adaptive else "learning...")
    info = [f"FPS {fps:4.1f}   process {reading.process_ms:4.1f} ms", pose,
            f"{pipe.classifier.name} {pipe.classifier.input_size}px | {base}",
            f"crop scale {pipe.crop_scale:.2f}  ([ / ])", "C calib  S save  R reset  1/2/3  Q quit"]
    for line in info:
        cv2.putText(panel, line, (10, y), cv2.FONT_HERSHEY_SIMPLEX, 0.45, (200, 200, 200), 1, cv2.LINE_AA)
        y += 22

    out = np.hstack([view, panel])
    state = pipe.filters[primary].state if reading.face else "NO FACE"
    cv2.rectangle(out, (0, 0), (w, 34), (0, 0, 0), -1)
    cv2.putText(out, f"{LABELS[primary]}: {state}", (10, 24), cv2.FONT_HERSHEY_SIMPLEX, 0.75, COLORS[state], 2, cv2.LINE_AA)
    if message:
        cv2.rectangle(out, (0, h - 40), (w, h), (0, 0, 0), -1)
        cv2.putText(out, message, (10, h - 14), cv2.FONT_HERSHEY_SIMPLEX, 0.6, (0, 220, 255), 2, cv2.LINE_AA)
    return out


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--model", type=Path, default=DEFAULT_ONNX)
    ap.add_argument("--camera", type=int, default=0)
    ap.add_argument("--width", type=int, default=640)
    ap.add_argument("--height", type=int, default=480)
    ap.add_argument("--crop-scale", type=float)
    ap.add_argument("--backend", choices=BACKENDS, default="cnn", help="method highlighted as primary")
    ap.add_argument("--no-calibration", action="store_true", help="ignore runs/calibration.json")
    ap.add_argument("--tta", action="store_true", help="also classify the mirrored eye and average (slower)")
    ap.add_argument("--no-adaptive", action="store_true", help="disable the per-player open-eye baseline")
    args = ap.parse_args()

    pipe = BlinkPipeline(args.model, args.crop_scale, use_calibration=not args.no_calibration, tta=args.tta,
                         adaptive=not args.no_adaptive)
    cap = open_camera(args.camera, args.width, args.height)
    calibration = Calibration()
    primary = args.backend
    fps, last = 0.0, time.perf_counter()
    note, note_until = None, 0.0
    print(__doc__)
    print(f"Model {pipe.classifier.name} ({pipe.classifier.input_size}px) threshold {pipe.classifier.threshold} | "
          f"thresholds {pipe.thresholds()} | adaptive {[b for b, f in pipe.filters.items() if f.adaptive]}")

    window = "Blink detection - live test"
    cv2.namedWindow(window, cv2.WINDOW_AUTOSIZE)
    try:
        while True:
            ok, frame = cap.read()
            if not ok:
                print("Camera frame lost.")
                break
            reading = pipe.step(frame)
            now = time.perf_counter()
            fps = 0.9 * fps + 0.1 * (1.0 / max(1e-6, now - last)) if fps else 1.0 / max(1e-6, now - last)
            last = now
            if reading.events[primary] == "blink":
                print(f"[{reading.t:7.2f}s] blink #{pipe.filters[primary].blinks} ({primary})")

            result = calibration.feed(reading)
            if result is not None:
                applied = {}
                for b, th in result.items():
                    if th:
                        pipe.filters[b].set_thresholds(th["close"], th["open"])
                        pipe.filters[b].adaptive = False
                        applied[b] = th
                save_calibration(pipe.calibration_record(applied))
                missing = [b for b, th in result.items() if not th]
                note = "Calibration saved" + (f" (not enough contrast for: {', '.join(missing)})" if missing else "")
                note_until = now + 4
                print(note, applied)

            message = calibration.message() or (note if now < note_until else None)
            cv2.imshow(window, render(frame, reading, pipe, primary, fps, message))
            key = cv2.waitKey(1) & 0xFF
            if key in (ord("q"), 27) or cv2.getWindowProperty(window, cv2.WND_PROP_VISIBLE) < 1:
                break
            if key == ord("c") and not calibration.active:
                calibration.start()
            elif key == ord("r"):
                for f in pipe.filters.values():
                    f.blinks = f.long_closures = 0
            elif key in (ord("["), ord("]")):
                pipe.crop_scale += -0.1 if key == ord("[") else 0.1
                save_calibration(pipe.calibration_record())
            elif key in (ord("1"), ord("2"), ord("3")):
                primary = BACKENDS[key - ord("1")]
            elif key == ord("s") and reading.face:
                out_dir = RUNS / "live_samples"
                out_dir.mkdir(parents=True, exist_ok=True)
                stamp = time.strftime("%H%M%S")
                for i, crop in enumerate(reading.obs.crops):
                    cv2.imwrite(str(out_dir / f"{stamp}_{'R' if i == 0 else 'L'}_p{reading.eye_p[i]:.2f}.png"), crop)
                note, note_until = f"Saved eye crops to {out_dir}", now + 2
    finally:
        cap.release()
        cv2.destroyAllWindows()
        pipe.close()
        print("Blinks counted:", {b: f.blinks for b, f in pipe.filters.items()})


if __name__ == "__main__":
    main()
