"""Export models/gesture_mlp.pt to ONNX for Unity Inference Engine, plus parity vectors.

    python export_onnx.py [--unity]

- models/gesture_mlp.onnx      input "features" (1, 42) -> output "probabilities" (1, 4), softmax included
- models/gesture_parity.json   raw landmarks -> canonical features -> probabilities, for the Unity unit test
--unity copies both into Assets/_Project/AR/Models/ (the file names Unity expects).
"""
from __future__ import annotations

import argparse
import json
import shutil

import numpy as np
import onnxruntime as ort
import torch

from common import CLASSES, MODELS, NUM_FEATURES, PROCESSED, ROOT, canonicalize
from train import GestureMLP

UNITY_MODELS = ROOT.parent.parent / "Assets" / "_Project" / "AR" / "Models"


class WithSoftmax(torch.nn.Module):
    def __init__(self, model):
        super().__init__()
        self.model = model

    def forward(self, features):
        return torch.softmax(self.model(features), dim=-1)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--unity", action="store_true", help="copy the exported files into the Unity project")
    args = parser.parse_args()

    checkpoint = torch.load(MODELS / "gesture_mlp.pt", map_location="cpu")
    model = GestureMLP(tuple(checkpoint["hidden"]), checkpoint["dropout"])
    model.load_state_dict(checkpoint["state_dict"])
    wrapped = WithSoftmax(model).eval()

    onnx_path = MODELS / "gesture_mlp.onnx"
    torch.onnx.export(wrapped, torch.zeros(1, NUM_FEATURES), str(onnx_path), input_names=["features"],
                      output_names=["probabilities"], opset_version=15, dynamo=False)

    # Parity vectors: a few real test hands per class, given as y-down pixel coordinates of a 1280x720 frame.
    test = np.load(PROCESSED / "test.npz")
    rng = np.random.default_rng(7)
    cases = []
    session = ort.InferenceSession(str(onnx_path))
    for class_index, name in enumerate(CLASSES):
        for i in rng.choice(np.flatnonzero(test["labels"] == class_index), 3, replace=False):
            pixels = test["points"][i] * np.array([1280.0, 720.0], dtype=np.float32)
            features = canonicalize(pixels)
            probabilities = session.run(None, {"features": features[None]})[0][0]
            with torch.no_grad():
                torch_probabilities = wrapped(torch.from_numpy(features[None])).numpy()[0]
            assert np.allclose(probabilities, torch_probabilities, atol=1e-5)
            cases.append({"label": name, "landmarks": pixels.round(3).tolist(),
                          "features": features.tolist(), "probabilities": probabilities.tolist()})
    parity = {"classes": CLASSES, "image": [1280, 720], "cases": cases}
    (MODELS / "gesture_parity.json").write_text(json.dumps(parity), encoding="utf-8")
    hits = sum(CLASSES[int(np.argmax(c["probabilities"]))] == c["label"] for c in cases)
    print(f"exported {onnx_path} ({onnx_path.stat().st_size} bytes); parity cases {len(cases)}, correct {hits}")

    if args.unity:
        UNITY_MODELS.mkdir(parents=True, exist_ok=True)
        shutil.copy(onnx_path, UNITY_MODELS / "gesture_mlp.onnx")
        shutil.copy(MODELS / "gesture_parity.json", UNITY_MODELS / "gesture_parity.json")
        print("copied to", UNITY_MODELS)


if __name__ == "__main__":
    main()
