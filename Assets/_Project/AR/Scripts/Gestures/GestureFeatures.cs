using UnityEngine;

namespace NightShiftJanitor.AR.Gestures
{
    /// <summary>Output order of gesture_mlp.onnx (DL/GestureRecognition/common.py CLASSES).</summary>
    public enum GestureClass { None = 0, Open = 1, Fist = 2, Pinch = 3 }

    /// <summary>
    /// C# twin of DL/GestureRecognition/common.py canonicalize(): 21 landmarks (y-down image units)
    /// -> 42 features that do not depend on position, rotation, size or which hand is used.
    /// Keep both in sync; gesture_parity.json + GestureParityTests check it.
    /// </summary>
    public static class GestureFeatures
    {
        public const int LandmarkCount = 21;
        public const int FeatureCount = 42;
        const int Wrist = 0, IndexMcp = 5, MiddleMcp = 9, PinkyMcp = 17;

        public static void Canonicalize(Vector2[] landmarks, float[] features)
        {
            Vector2 wrist = landmarks[Wrist];
            Vector2 v = landmarks[MiddleMcp] - wrist;
            float length = Mathf.Max(v.magnitude, 1e-6f);
            // rotate so wrist -> middle MCP points to (0, -1), i.e. "up" in y-down image space
            float alpha = -Mathf.PI / 2f - Mathf.Atan2(v.y, v.x);
            float c = Mathf.Cos(alpha), s = Mathf.Sin(alpha);
            for (int i = 0; i < LandmarkCount; i++)
            {
                Vector2 p = landmarks[i] - wrist;
                features[2 * i] = (p.x * c - p.y * s) / length;
                features[2 * i + 1] = (p.x * s + p.y * c) / length;
            }
            // mirror so the index MCP is left of the pinky MCP
            if (features[2 * IndexMcp] > features[2 * PinkyMcp])
                for (int i = 0; i < LandmarkCount; i++) features[2 * i] = -features[2 * i];
        }
    }
}
