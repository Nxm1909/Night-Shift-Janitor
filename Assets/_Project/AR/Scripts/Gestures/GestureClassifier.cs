using System;
using Unity.InferenceEngine;
using UnityEngine;

namespace NightShiftJanitor.AR.Gestures
{
    /// <summary>
    /// gesture_mlp.onnx: 42 canonical landmark features -> P(none, open, fist, pinch).
    /// The MLP is tiny (42-128-64-4), so it always runs on the CPU and is read back synchronously:
    /// no GPU round trip and no extra frame of latency.
    /// </summary>
    public sealed class GestureClassifier : IDisposable
    {
        public const int ClassCount = 4;

        readonly Worker _worker;
        readonly Tensor<float> _input = new Tensor<float>(new TensorShape(1, GestureFeatures.FeatureCount));
        readonly float[] _features = new float[GestureFeatures.FeatureCount];
        readonly float[] _probabilities = new float[ClassCount];

        public GestureClassifier(ModelAsset model)
        {
            _worker = new Worker(ModelLoader.Load(model), BackendType.CPU);
        }

        /// <param name="landmarks">21 landmarks, y-down image coordinates (any unit).</param>
        public float[] Classify(Vector2[] landmarks)
        {
            GestureFeatures.Canonicalize(landmarks, _features);
            _input.Upload(_features);
            _worker.Schedule(_input);
            using var output = (_worker.PeekOutput() as Tensor<float>).ReadbackAndClone();
            for (int i = 0; i < ClassCount; i++) _probabilities[i] = output[0, i];
            return _probabilities;
        }

        public void Dispose()
        {
            _worker?.Dispose();
            _input?.Dispose();
        }
    }
}
