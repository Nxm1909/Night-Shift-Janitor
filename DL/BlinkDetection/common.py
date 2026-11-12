"""Shared paths and constants for the blink-detection deep learning pipeline."""
from pathlib import Path

ROOT = Path(__file__).resolve().parent
DATA_RAW = ROOT / "data" / "raw" / "mrlEyes_2018_01"
DATA_RAW_CEW = ROOT / "data" / "raw" / "cew"
DATA_RAW_RTBENE = ROOT / "data" / "raw" / "rtbene"
DATA_PROCESSED = ROOT / "data" / "processed"
RTBENE_SEQ = DATA_PROCESSED / "rtbene_seq.npz"     # full RT-BENE frame sequences (both eyes) for temporal / event eval
RUNS = ROOT / "runs"
MODELS = ROOT / "models"

FACE_LANDMARKER = MODELS / "face_landmarker.task"
DEFAULT_ONNX = MODELS / "blink_cnn.onnx"
CALIBRATION_FILE = RUNS / "calibration.json"

# Processed images are stored at STORE_SIZE; each model resizes on the GPU to its own input size
# (BlinkCNN 64, EfficientNet-B0 / MobileNetV3 96). Values are grayscale in [0, 1]; normalisation is inside
# the network, so the exported ONNX takes raw [0, 1] pixels.
STORE_SIZE = 96
IMG_SIZE = 64          # default eye-crop size when a model does not say otherwise

# Side of the square eye crop relative to the eye-corner distance (tuned to look like MRL crops).
DEFAULT_CROP_SCALE = 1.6

UDP_HOST = "127.0.0.1"
UDP_PORT = 5065
