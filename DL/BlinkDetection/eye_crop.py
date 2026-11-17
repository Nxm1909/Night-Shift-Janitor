"""Face landmarks (MediaPipe FaceLandmarker) -> aligned grayscale eye crops + EAR / blendshape baselines.

MediaPipe is only used to locate the eyes; the open/closed decision comes from our own CNN.
EAR (eye aspect ratio) and MediaPipe's eyeBlink blendshape are computed alongside as baselines.
"""
import os
import time

os.environ.setdefault("GLOG_minloglevel", "2")
os.environ.setdefault("TF_CPP_MIN_LOG_LEVEL", "2")

from dataclasses import dataclass, field

import cv2
import mediapipe as mp
import numpy as np
from mediapipe.tasks import python as mp_tasks
from mediapipe.tasks.python import vision

from common import DEFAULT_CROP_SCALE, FACE_LANDMARKER, IMG_SIZE

# Landmark indices (subject's right eye appears on the image left in an unmirrored frame).
# Order for EAR: p1 corner, p2/p3 upper lid, p4 other corner, p5/p6 lower lid.
EYES = {
    "right": {"corners": (33, 133), "ear": (33, 160, 158, 133, 153, 144), "blend": "eyeBlinkRight"},
    "left": {"corners": (362, 263), "ear": (362, 385, 387, 263, 373, 380), "blend": "eyeBlinkLeft"},
}
EYE_ORDER = ("right", "left")


@dataclass
class EyeObservation:
    face: bool = False
    crops: np.ndarray = None            # uint8 [2, S, S] (right, left)
    quads: list = field(default_factory=list)   # crop outlines in frame pixels, for drawing
    ear: float = float("nan")          # mean eye aspect ratio of both eyes
    blend: float = float("nan")        # mean MediaPipe eyeBlink score of both eyes (0 open .. 1 closed)
    squint: float = float("nan")       # mean MediaPipe eyeSquint score (narrowed but open eyes)
    smile: float = float("nan")        # mean MediaPipe mouthSmile score (a broad smile narrows the eyes)
    yaw: float = 0.0                   # head turn left/right in degrees (0 = facing the camera)
    pitch: float = 0.0                 # head tilt up/down in degrees
    landmarks: np.ndarray = None       # [478, 2] pixel coordinates


def head_angles(matrix):
    """Yaw / pitch (degrees) of the face's forward axis from MediaPipe's facial transformation matrix.
    Only magnitudes are used for gating, so the sign convention does not matter."""
    m = np.asarray(matrix, dtype=np.float64).reshape(4, 4)
    forward = m[:3, 2]
    yaw = float(np.degrees(np.arctan2(forward[0], abs(forward[2]) + 1e-9)))
    pitch = float(np.degrees(np.arctan2(forward[1], abs(forward[2]) + 1e-9)))
    return yaw, pitch


def eye_aspect_ratio(pts):
    p1, p2, p3, p4, p5, p6 = pts
    vertical = np.linalg.norm(p2 - p6) + np.linalg.norm(p3 - p5)
    horizontal = 2.0 * np.linalg.norm(p1 - p4) + 1e-6
    return float(vertical / horizontal)


def crop_eye(gray, a, b, scale, size=IMG_SIZE):
    """Square crop centred between eye corners a and b, rotated so the corner line is horizontal."""
    center = (a + b) / 2.0
    width = float(np.linalg.norm(b - a))
    side = max(width * scale, 8.0)
    angle = float(np.degrees(np.arctan2(b[1] - a[1], b[0] - a[0])))
    m = cv2.getRotationMatrix2D((float(center[0]), float(center[1])), angle, size / side)
    m[0, 2] += size / 2.0 - center[0]
    m[1, 2] += size / 2.0 - center[1]
    crop = cv2.warpAffine(gray, m, (size, size), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
    inv = cv2.invertAffineTransform(m)
    corners = np.array([[0, 0, 1], [size, 0, 1], [size, size, 1], [0, size, 1]], np.float32)
    quad = (corners @ inv.T).astype(np.int32)
    return crop, quad


class EyeCropper:
    def __init__(self, model_path=FACE_LANDMARKER, crop_scale=DEFAULT_CROP_SCALE, crop_size=IMG_SIZE):
        if not os.path.exists(model_path):
            raise SystemExit(f"Missing {model_path}. Download face_landmarker.task (see README.md).")
        options = vision.FaceLandmarkerOptions(
            base_options=mp_tasks.BaseOptions(model_asset_path=str(model_path)),
            running_mode=vision.RunningMode.VIDEO,
            num_faces=1,
            output_face_blendshapes=True,
            output_facial_transformation_matrixes=True,
            min_face_detection_confidence=0.5,
            min_face_presence_confidence=0.5,
            min_tracking_confidence=0.5,
        )
        self.landmarker = vision.FaceLandmarker.create_from_options(options)
        self.crop_scale = crop_scale
        self.crop_size = crop_size
        self._last_ts = -1
        self.last_landmarks_ms = 0.0

    def process(self, frame_bgr, timestamp_ms):
        ts = max(int(timestamp_ms), self._last_ts + 1)   # VIDEO mode needs strictly increasing timestamps
        self._last_ts = ts
        rgb = cv2.cvtColor(frame_bgr, cv2.COLOR_BGR2RGB)
        t0 = time.perf_counter()
        result = self.landmarker.detect_for_video(mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb), ts)
        self.last_landmarks_ms = (time.perf_counter() - t0) * 1000
        if not result.face_landmarks:
            return EyeObservation(face=False)

        h, w = frame_bgr.shape[:2]
        lm = np.array([[p.x * w, p.y * h] for p in result.face_landmarks[0]], np.float32)
        gray = cv2.cvtColor(frame_bgr, cv2.COLOR_BGR2GRAY)
        blend_scores = {}
        if result.face_blendshapes:
            blend_scores = {c.category_name: c.score for c in result.face_blendshapes[0]}

        yaw = pitch = 0.0
        if result.facial_transformation_matrixes:
            yaw, pitch = head_angles(result.facial_transformation_matrixes[0])

        crops, quads, ears, blends, squints = [], [], [], [], []
        for name in EYE_ORDER:
            eye = EYES[name]
            a, b = lm[eye["corners"][0]], lm[eye["corners"][1]]
            if a[0] > b[0]:
                a, b = b, a
            crop, quad = crop_eye(gray, a, b, self.crop_scale, self.crop_size)
            crops.append(crop)
            quads.append(quad)
            ears.append(eye_aspect_ratio(lm[list(eye["ear"])]))
            blends.append(blend_scores.get(eye["blend"], float("nan")))
            squints.append(blend_scores.get(eye["blend"].replace("Blink", "Squint"), float("nan")))
        return EyeObservation(face=True, crops=np.stack(crops), quads=quads, ear=float(np.mean(ears)),
                              blend=float(np.mean(blends)), squint=float(np.mean(squints)),
                              smile=float(np.mean([blend_scores.get(k, float("nan"))
                                                   for k in ("mouthSmileLeft", "mouthSmileRight")])),
                              yaw=yaw, pitch=pitch, landmarks=lm)

    def close(self):
        self.landmarker.close()
