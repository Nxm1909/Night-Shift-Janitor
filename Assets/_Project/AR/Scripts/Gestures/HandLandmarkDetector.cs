using System;
using System.Globalization;
using Unity.InferenceEngine;
using Unity.Mathematics;
using UnityEngine;

namespace NightShiftJanitor.AR.Gestures
{
    public struct HandDetection
    {
        public bool Found;
        public float Score;
        /// <summary>21 landmarks in y-down pixel coordinates of the analysed image.</summary>
        public Vector2[] Landmarks;
    }

    /// <summary>
    /// BlazeHand (MediaPipe palm detector + hand landmarker, Unity Inference Engine ONNX conversion).
    /// Pipeline follows Unity's BlazeDetectionSample/Hand, but the image is sampled on the CPU from a
    /// camera byte buffer so it works on phones without compute-shader support.
    /// </summary>
    public sealed class HandLandmarkDetector : IDisposable
    {
        const int NumAnchors = 2016;
        const int NumKeypoints = 21;
        const int DetectorSize = 192;
        const int LandmarkerSize = 224;

        readonly Worker _detector;
        readonly Worker _landmarker;
        readonly float[,] _anchors;
        readonly float[] _detectorPixels = new float[DetectorSize * DetectorSize * 3];
        readonly float[] _landmarkerPixels = new float[LandmarkerSize * LandmarkerSize * 3];
        readonly Tensor<float> _detectorInput;
        readonly Tensor<float> _landmarkerInput;
        readonly Vector2[] _landmarks = new Vector2[NumKeypoints];

        public float ScoreThreshold = 0.5f;
        public float PresenceThreshold = 0.5f;

        public HandLandmarkDetector(ModelAsset detectorAsset, ModelAsset landmarkerAsset, TextAsset anchorsCsv, BackendType backend)
        {
            _anchors = LoadAnchors(anchorsCsv.text);
            var detectorModel = ModelLoader.Load(detectorAsset);
            // Keep only the best-scoring palm: (index, score, box).
            var graph = new FunctionalGraph();
            var input = graph.AddInput(detectorModel, 0);
            var outputs = Functional.Forward(detectorModel, input);
            var boxes = outputs[0];   // (1, 2016, 18)
            var scores = outputs[1];  // (1, 2016, 1)
            var best = Functional.ArgMax(scores, 1).Squeeze();
            var bestScore = Functional.IndexSelect(Functional.Sigmoid(Functional.Clamp(scores, -100f, 100f)), 1, best).Unsqueeze(0);
            var bestBox = Functional.IndexSelect(boxes, 1, best).Unsqueeze(0);
            detectorModel = graph.Compile(best, bestScore, bestBox);
            _detector = new Worker(detectorModel, backend);
            _landmarker = new Worker(ModelLoader.Load(landmarkerAsset), backend);
            _detectorInput = new Tensor<float>(new TensorShape(1, DetectorSize, DetectorSize, 3));
            _landmarkerInput = new Tensor<float>(new TensorShape(1, LandmarkerSize, LandmarkerSize, 3));
        }

        /// <param name="rgba">RGBA32 pixels, rows bottom-up (Texture2D layout), width x height.</param>
        public async Awaitable<HandDetection> DetectAsync(byte[] rgba, int width, int height)
        {
            var result = new HandDetection { Found = false, Landmarks = _landmarks };
            int size = Mathf.Max(width, height);
            float scale = size / (float)DetectorSize;
            // tensor -> image (pixel, y-up) transform, letterboxed into a square
            float2x3 m = Mul(Translation(0.5f * new float2(width - size, height + size)), Scale(new float2(scale, -scale)));
            SampleAffine(rgba, width, height, _detectorPixels, DetectorSize, m);
            _detectorInput.Upload(_detectorPixels);
            _detector.Schedule(_detectorInput);

            using var index = await (_detector.PeekOutput(0) as Tensor<int>).ReadbackAndCloneAsync();
            using var score = await (_detector.PeekOutput(1) as Tensor<float>).ReadbackAndCloneAsync();
            using var box = await (_detector.PeekOutput(2) as Tensor<float>).ReadbackAndCloneAsync();
            result.Score = score[0];
            if (score[0] < ScoreThreshold) return result;

            int idx = index[0];
            var anchor = DetectorSize * new float2(_anchors[idx, 0], _anchors[idx, 1]);
            var centre = anchor + new float2(box[0, 0, 0], box[0, 0, 1]);
            float boxSize = math.max(box[0, 0, 2], box[0, 0, 3]);
            var kp0 = anchor + new float2(box[0, 0, 4], box[0, 0, 5]);   // wrist
            var kp2 = anchor + new float2(box[0, 0, 8], box[0, 0, 9]);   // middle finger MCP
            var delta = kp2 - kp0;
            var up = delta / math.max(math.length(delta), 1e-6f);
            float rotation = 0.5f * Mathf.PI - math.atan2(delta.y, delta.x);
            centre += 0.5f * boxSize * up;
            boxSize *= 2.6f;

            var origin = new float2(0.5f * LandmarkerSize, 0.5f * LandmarkerSize);
            float scale2 = boxSize / LandmarkerSize;
            float2x3 m2 = Mul(m, Mul(Mul(Mul(Translation(centre), Scale(new float2(scale2, -scale2))), Rotation(rotation)), Translation(-origin)));
            SampleAffine(rgba, width, height, _landmarkerPixels, LandmarkerSize, m2);
            _landmarkerInput.Upload(_landmarkerPixels);
            _landmarker.Schedule(_landmarkerInput);

            using var landmarks = await (_landmarker.PeekOutput("Identity") as Tensor<float>).ReadbackAndCloneAsync();
            using var presence = await (_landmarker.PeekOutput("Identity_1") as Tensor<float>).ReadbackAndCloneAsync();
            float present = presence[0];
            if (present < 0f || present > 1f) present = 1f / (1f + Mathf.Exp(-present));
            if (present < PresenceThreshold) return result;

            for (int i = 0; i < NumKeypoints; i++)
            {
                float2 p = Mul(m2, new float2(landmarks[3 * i], landmarks[3 * i + 1]));
                _landmarks[i] = new Vector2(p.x, height - p.y);   // y-up pixel -> y-down pixel
            }
            result.Found = true;
            return result;
        }

        /// <summary>Bilinear sample like Unity's ImageTransform.compute (outside the image = black, values 0..1).</summary>
        static void SampleAffine(byte[] rgba, int width, int height, float[] dst, int size, float2x3 m)
        {
            for (int oy = 0; oy < size; oy++)
            {
                for (int ox = 0; ox < size; ox++)
                {
                    float px = m.c0.x * ox + m.c1.x * oy + m.c2.x;
                    float py = m.c0.y * ox + m.c1.y * oy + m.c2.y;
                    int o = (oy * size + ox) * 3;
                    if (px < 0f || py < 0f || px > width || py > height)
                    {
                        dst[o] = dst[o + 1] = dst[o + 2] = 0f;
                        continue;
                    }
                    float fx = Mathf.Clamp(px - 0.5f, 0f, width - 1f);
                    float fy = Mathf.Clamp(py - 0.5f, 0f, height - 1f);
                    int x0 = (int)fx, y0 = (int)fy;
                    int x1 = Math.Min(x0 + 1, width - 1), y1 = Math.Min(y0 + 1, height - 1);
                    float tx = fx - x0, ty = fy - y0;
                    int i00 = (y0 * width + x0) * 4, i10 = (y0 * width + x1) * 4;
                    int i01 = (y1 * width + x0) * 4, i11 = (y1 * width + x1) * 4;
                    for (int ch = 0; ch < 3; ch++)
                    {
                        float a = rgba[i00 + ch] + (rgba[i10 + ch] - rgba[i00 + ch]) * tx;
                        float b = rgba[i01 + ch] + (rgba[i11 + ch] - rgba[i01 + ch]) * tx;
                        dst[o + ch] = (a + (b - a) * ty) * (1f / 255f);
                    }
                }
            }
        }

        static float[,] LoadAnchors(string csv)
        {
            var anchors = new float[NumAnchors, 4];
            var lines = csv.Split('\n');
            for (int i = 0; i < NumAnchors; i++)
            {
                var values = lines[i].Split(',');
                for (int j = 0; j < 4; j++) anchors[i, j] = float.Parse(values[j], CultureInfo.InvariantCulture);
            }
            return anchors;
        }

        // 2x3 affine helpers (column layout as in Unity's BlazeUtils sample)
        static float2x3 Mul(float2x3 a, float2x3 b) => new float2x3(
            a.c0.x * b.c0.x + a.c1.x * b.c0.y, a.c0.x * b.c1.x + a.c1.x * b.c1.y, a.c0.x * b.c2.x + a.c1.x * b.c2.y + a.c2.x,
            a.c0.y * b.c0.x + a.c1.y * b.c0.y, a.c0.y * b.c1.x + a.c1.y * b.c1.y, a.c0.y * b.c2.x + a.c1.y * b.c2.y + a.c2.y);

        static float2 Mul(float2x3 a, float2 b) => new float2(
            a.c0.x * b.x + a.c1.x * b.y + a.c2.x, a.c0.y * b.x + a.c1.y * b.y + a.c2.y);

        static float2x3 Rotation(float theta)
        {
            float s = math.sin(theta), c = math.cos(theta);
            return new float2x3(c, -s, 0, s, c, 0);
        }

        static float2x3 Translation(float2 d) => new float2x3(1, 0, d.x, 0, 1, d.y);
        static float2x3 Scale(float2 s) => new float2x3(s.x, 0, 0, 0, s.y, 0);

        public void Dispose()
        {
            _detector?.Dispose();
            _landmarker?.Dispose();
            _detectorInput?.Dispose();
            _landmarkerInput?.Dispose();
        }
    }
}
