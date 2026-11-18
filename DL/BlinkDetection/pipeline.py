"""Real-time pipeline shared by live_test.py and blink_bridge.py.

webcam frame -> MediaPipe landmarks + head pose -> eye crops -> deep learning eye-state model (ONNX) -> P(closed)
                                                 -> EAR / blendshape baselines
each method's P(closed) -> its own BlinkFilter (smoothing + hysteresis + per-player baseline + blink events)
While the player smiles (MediaPipe mouthSmile), closing needs stronger evidence: see the smile gate in
blink_filter.py. Frames whose head pose is far from the player's usual pose (glancing away / looking down at the keyboard) are
marked unreliable and cannot start a closure.
"""
import json
import time
from dataclasses import dataclass

import cv2
import numpy as np
import onnxruntime as ort

from blink_filter import BlinkFilter
from common import CALIBRATION_FILE, DEFAULT_CROP_SCALE, DEFAULT_ONNX, IMG_SIZE
from eye_crop import EyeCropper

BACKENDS = ("cnn", "ear", "blendshape")

# EAR is mapped to a pseudo-probability: 0.30 (wide open) -> 0, 0.12 (shut) -> 1.
EAR_OPEN, EAR_SHUT = 0.30, 0.12
# Head pose further than this from the player's usual pose makes the eye image unreliable (the eyelid covers the
# pupil when looking down at the keyboard). Relative, because the webcam is often mounted off-axis.
MAX_YAW_DEV_DEG, MAX_PITCH_DEV_DEG = 30.0, 20.0
POSE_BASELINE_RATE = 0.01
POSE_REANCHOR_SECONDS = 4.0


def ear_to_p(ear):
    if not np.isfinite(ear):
        return float("nan")
    return float(np.clip((EAR_OPEN - ear) / (EAR_OPEN - EAR_SHUT), 0.0, 1.0))


def open_camera(index=0, width=640, height=480, fps=30):
    cap = cv2.VideoCapture(index, cv2.CAP_DSHOW)
    cap.set(cv2.CAP_PROP_FOURCC, cv2.VideoWriter_fourcc(*"MJPG"))
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, width)
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, height)
    cap.set(cv2.CAP_PROP_FPS, fps)
    cap.set(cv2.CAP_PROP_BUFFERSIZE, 1)
    if not cap.isOpened():
        raise SystemExit(f"Cannot open camera {index}. Is another program (Unity, Zalo, browser) using it?")
    ok, _ = cap.read()
    if not ok:
        raise SystemExit(f"Camera {index} opened but returned no frame.")
    return cap


class EyeStateClassifier:
    """The trained deep learning model, run through ONNX Runtime on the CPU."""

    def __init__(self, onnx_path=DEFAULT_ONNX, tta=False):
        if not onnx_path.exists():
            raise SystemExit(f"Missing {onnx_path}. Train and export first: train.py -> export_onnx.py")
        options = ort.SessionOptions()
        # Runs next to the game: 2 threads, and no spin-waiting between frames. With ONNX Runtime's default
        # spinning, 4 threads kept ~3 CPU cores busy at 30 fps for a 2 ms model; without it ~0.07 core, +0.3 ms.
        options.intra_op_num_threads = 2
        options.inter_op_num_threads = 1
        options.add_session_config_entry("session.intra_op.allow_spinning", "0")
        self.session = ort.InferenceSession(str(onnx_path), options, providers=["CPUExecutionProvider"])
        info_path = onnx_path.with_suffix(".json")
        self.info = json.loads(info_path.read_text(encoding="utf-8")) if info_path.exists() else {}
        self.threshold = float(self.info.get("threshold", 0.5))
        self.input_size = int(self.info.get("input_size", IMG_SIZE))
        self.name = self.info.get("model", "cnn")
        self.tta = tta

    def predict(self, crops_u8):
        x = crops_u8[:, None].astype(np.float32) / 255.0
        if not self.tta:
            return self.session.run(["p_closed"], {"eyes": x})[0]
        both = np.concatenate([x, x[..., ::-1]], axis=0)       # image + mirror, averaged
        p = self.session.run(["p_closed"], {"eyes": np.ascontiguousarray(both)})[0]
        return (p[:len(x)] + p[len(x):]) / 2


def default_thresholds(model_threshold):
    return {
        "cnn": {"close": min(0.95, model_threshold + 0.1), "open": max(0.05, model_threshold - 0.1)},
        "ear": {"close": 0.6, "open": 0.4},
        "blendshape": {"close": 0.5, "open": 0.35},
    }


def load_calibration():
    if CALIBRATION_FILE.exists():
        try:
            return json.loads(CALIBRATION_FILE.read_text(encoding="utf-8"))
        except json.JSONDecodeError:
            pass
    return {}


def save_calibration(data):
    CALIBRATION_FILE.parent.mkdir(parents=True, exist_ok=True)
    CALIBRATION_FILE.write_text(json.dumps(data, indent=2), encoding="utf-8")


@dataclass
class Reading:
    t: float
    face: bool
    reliable: bool          # head pose within limits
    p: dict                 # backend -> raw P(closed) this frame
    eye_p: np.ndarray       # model P(closed) for [right, left]
    events: dict            # backend -> 'blink' / 'long_close' / None
    obs: object             # EyeObservation
    process_ms: float
    stage_ms: dict = None   # landmarks (MediaPipe), crop, model (ONNX), filter


class BlinkPipeline:
    def __init__(self, onnx_path=DEFAULT_ONNX, crop_scale=None, use_calibration=True, tta=False, adaptive=True):
        self.calibration = load_calibration() if use_calibration else {}
        # Thresholds calibrated for another model (different probability scale) are not reused; crop size is.
        self.classifier = EyeStateClassifier(onnx_path, tta=tta)
        if self.calibration.get("model_run") != self.classifier.info.get("run"):
            self.calibration = {"crop_scale": self.calibration.get("crop_scale")}
        self.cropper = EyeCropper(crop_scale=crop_scale or self.calibration.get("crop_scale") or DEFAULT_CROP_SCALE,
                                  crop_size=self.classifier.input_size)
        thresholds = default_thresholds(self.classifier.threshold)
        calibrated = set()
        for backend, values in self.calibration.get("thresholds", {}).items():
            if backend in thresholds and values:
                thresholds[backend] = values
                calibrated.add(backend)
        # A calibrated method already knows this player's eyes; the adaptive baseline is for uncalibrated use.
        self.filters = {b: BlinkFilter(thresholds[b]["close"], thresholds[b]["open"], adaptive=adaptive and b not in calibrated)
                        for b in BACKENDS}
        self.pose_baseline = None      # the player's usual (yaw, pitch) relative to this webcam
        self.t0 = time.perf_counter()

    def _pose_reliable(self, yaw, pitch, t):
        pose = np.array([yaw, pitch])
        if self.pose_baseline is None:
            self.pose_baseline, self._off_pose_since = pose, None
            return True
        dyaw, dpitch = pose - self.pose_baseline
        reliable = abs(dyaw) <= MAX_YAW_DEV_DEG and abs(dpitch) <= MAX_PITCH_DEV_DEG
        if reliable:   # follow slow posture changes, not glances away
            self.pose_baseline += POSE_BASELINE_RATE * (pose - self.pose_baseline)
            self._off_pose_since = None
        elif self._off_pose_since is None:
            self._off_pose_since = t
        elif t - self._off_pose_since > POSE_REANCHOR_SECONDS:
            # held a new pose for a while: the player moved (or the webcam did), so this is the new usual pose
            self.pose_baseline, self._off_pose_since = pose, None
            return True
        return reliable

    @property
    def crop_scale(self):
        return self.cropper.crop_scale

    @crop_scale.setter
    def crop_scale(self, value):
        self.cropper.crop_scale = float(np.clip(value, 1.0, 3.0))

    def step(self, frame_bgr):
        start = time.perf_counter()
        t = start - self.t0
        obs = self.cropper.process(frame_bgr, t * 1000)
        t_crop = time.perf_counter()
        stage = {"landmarks": self.cropper.last_landmarks_ms,
                 "crop": (t_crop - start) * 1000 - self.cropper.last_landmarks_ms, "model": 0.0, "filter": 0.0}
        p = {b: float("nan") for b in BACKENDS}
        eye_p = np.array([np.nan, np.nan])
        events = {b: None for b in BACKENDS}
        reliable = False
        if obs.face:
            reliable = self._pose_reliable(obs.yaw, obs.pitch, t)
            t_model = time.perf_counter()
            eye_p = self.classifier.predict(obs.crops)
            stage["model"] = (time.perf_counter() - t_model) * 1000
            t_filter = time.perf_counter()
            # Both eyes must agree: the smaller of the two probabilities. Most false closures come from ONE eye
            # (hidden, glare on one lens, a shifted crop); on RT-BENE val+test this halves them (1.90 -> 0.95 per
            # minute) for 4 points of recall. A wink is not "eyes closed": the player still sees.
            p["cnn"] = float(np.min(eye_p))
            p["ear"] = ear_to_p(obs.ear)
            p["blendshape"] = obs.blend
            for b in BACKENDS:
                if np.isfinite(p[b]):
                    events[b] = self.filters[b].update(p[b], t, reliable, smile=obs.smile)
            stage["filter"] = (time.perf_counter() - t_filter) * 1000
        else:
            for f in self.filters.values():
                f.reset()      # no face -> treated as eyes open
        return Reading(t, obs.face, reliable, p, eye_p, events, obs, (time.perf_counter() - start) * 1000, stage)

    def thresholds(self):
        return {b: {"close": f.close_th, "open": f.open_th} for b, f in self.filters.items()}

    def calibration_record(self, details=None):
        record = {"model_run": self.classifier.info.get("run"), "crop_scale": self.crop_scale,
                  "thresholds": {b: t for b, t in self.thresholds().items() if not self.filters[b].adaptive}}
        if details:
            record["details"] = details
        return record

    def close(self):
        self.cropper.close()
