"""Shared definitions for the AR minigame hand gesture classifier.

The classifier never sees pixels: it reads the 21 hand landmarks (MediaPipe / BlazeHand layout)
and turns them into a canonical 42-value feature vector. The same canonicalisation is
re-implemented in Unity (Assets/_Project/Scripts/AR/Gestures/GestureFeatures.cs); the parity
vectors written by export_onnx.py keep both sides identical.
"""
from __future__ import annotations

from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parent
DATA = ROOT / "data"
HAGRID_ZIP = DATA / "hagrid" / "annotations.zip"
PROCESSED = DATA / "processed"
RUNS = ROOT / "runs"
MODELS = ROOT / "models"

# Order matters: it is the ONNX output order used by Unity (GestureClass enum).
CLASSES = ["none", "open", "fist", "pinch"]
NUM_FEATURES = 42

# HaGRIDv2 label -> game class. Labels missing here are left out of training because they look
# too much like a pinch or a fist (grabbing, grip, thumb_index...) and would only blur the border.
LABEL_TO_CLASS = {
    "ok": "pinch",
    "fist": "fist",
    "palm": "open",
    "stop": "open",
    "stop_inverted": "open",
    "no_gesture": "none",
    "call": "none", "dislike": "none", "like": "none", "four": "none", "mute": "none",
    "one": "none", "peace": "none", "peace_inverted": "none", "point": "none", "rock": "none",
    "three": "none", "three2": "none", "three3": "none", "three_gun": "none", "two_up": "none",
    "two_up_inverted": "none", "little_finger": "none", "middle_finger": "none", "xsign": "none",
    "hand_heart": "none", "hand_heart2": "none", "holy": "none", "take_picture": "none", "timeout": "none",
}

WRIST, INDEX_MCP, MIDDLE_MCP, PINKY_MCP = 0, 5, 9, 17
THUMB_TIP, INDEX_TIP = 4, 8
FINGER_TIPS = (8, 12, 16, 20)


def canonicalize(points: np.ndarray) -> np.ndarray:
    """(…, 21, 2) landmarks in y-down image units -> (…, 42) canonical features.

    1. Translate so the wrist is the origin.
    2. Rotate so wrist -> middle-finger MCP points straight up (0, -1).
    3. Scale so that this palm length is 1.
    4. Mirror so the index MCP is left of the pinky MCP (left and right hands look the same).
    """
    p = np.asarray(points, dtype=np.float32)
    p = p - p[..., WRIST:WRIST + 1, :]
    v = p[..., MIDDLE_MCP, :]
    length = np.linalg.norm(v, axis=-1, keepdims=True)
    length = np.maximum(length, 1e-6)
    # angle that brings v onto (0, -1): rotate by (-pi/2 - atan2(vy, vx))
    alpha = -np.pi / 2 - np.arctan2(v[..., 1], v[..., 0])
    c, s = np.cos(alpha)[..., None], np.sin(alpha)[..., None]
    x, y = p[..., 0], p[..., 1]
    p = np.stack([x * c - y * s, x * s + y * c], axis=-1) / length[..., None]
    flip = p[..., INDEX_MCP, 0] > p[..., PINKY_MCP, 0]
    p[..., 0] = np.where(flip[..., None], -p[..., 0], p[..., 0])
    return p.reshape(*p.shape[:-2], NUM_FEATURES).astype(np.float32)


def rule_baseline(features: np.ndarray, pinch_ratio: float = 0.35, fist_ratio: float = 1.05) -> np.ndarray:
    """Hand-written thresholds on canonical features: the non-DL baseline for the report."""
    p = features.reshape(-1, 21, 2)
    pinch = np.linalg.norm(p[:, THUMB_TIP] - p[:, INDEX_TIP], axis=-1) < pinch_ratio
    tips = np.linalg.norm(p[:, list(FINGER_TIPS)], axis=-1).mean(axis=-1)  # palm length = 1
    fist = tips < fist_ratio
    out = np.full(len(p), CLASSES.index("open"))
    out[fist] = CLASSES.index("fist")
    out[pinch & ~fist] = CLASSES.index("pinch")
    return out
