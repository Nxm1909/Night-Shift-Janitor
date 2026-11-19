using System;
using Unity.InferenceEngine;
using UnityEngine;

namespace NightShiftJanitor.AR.Gestures
{
    /// <summary>gesture_mlp.onnx: 42 canonical landmark features -> P(none, open, fist, pinch).</summary>
    public sealed class GestureClassifier : IDisposable
    {
        public const int ClassCount = 4;

        readonly Worker _worker;
        readonly Tensor<float> _input = new Tensor<float>(new TensorShape(1, GestureFeatures.FeatureCount));
        readonly float[] _features = new float[GestureFeatures.FeatureCount];
        readonly float[] _probabilities = new float[ClassCount];

        public GestureClassifier(ModelAsset model, BackendType backend)
        {
            _worker = new Worker(ModelLoader.Load(model), backend);
        }

        /// <param name="landmarks">21 landmarks, y-down image coordinates (any unit).</param>
        public async Awaitable<float[]> ClassifyAsync(Vector2[] landmarks)
        {
            GestureFeatures.Canonicalize(landmarks, _features);
            _input.Upload(_features);
            _worker.Schedule(_input);
            using var output = await (_worker.PeekOutput() as Tensor<float>).ReadbackAndCloneAsync();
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
