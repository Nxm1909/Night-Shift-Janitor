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
    /// Like MediaPipe Hands, the palm detector only (re)acquires the hand: while the landmarker still sees a hand,
    /// the next crop comes from the previous landmarks (palms are hard to detect in fists and pinches).
    /// </summary>
    public sealed class HandLandmarkDetector : IDisposable
    {
        const int NumAnchors = 2016;
        const int NumKeypoints = 21;
        const int DetectorSize = 192;
        const int LandmarkerSize = 224;
        // MediaPipe hand_landmark_landmarks_to_roi: palm/finger-base landmarks, crop scale and shift toward the fingers.
        static readonly int[] RoiLandmarks = { 0, 1, 2, 3, 5, 6, 9, 10, 13, 14, 17, 18 };
        const float RoiScale = 2f;
        const float RoiShift = 0.1f;

        /// <summary>Square crop in image pixels (y-up): centre, side and the BlazeHand rotation angle.</summary>
        public struct Roi
        {
            public Vector2 Centre;
            public float Size;
            public float Rotation;
        }

        readonly Worker _detector;
        readonly Worker _landmarker;
        readonly float[,] _anchors;
        readonly float[] _detectorPixels = new float[DetectorSize * DetectorSize * 3];
        readonly float[] _landmarkerPixels = new float[LandmarkerSize * LandmarkerSize * 3];
        readonly Tensor<float> _detectorInput;
        readonly Tensor<float> _landmarkerInput;
        readonly Vector2[] _landmarks = new Vector2[NumKeypoints];
        readonly Vector2[] _yUp = new Vector2[NumKeypoints];
        Roi _roi;
        bool _hasRoi;
        // Frame being analysed: CPU bytes (AR phone) or a texture sampled on the GPU (PC webcam).
        readonly ComputeShader _imageSampler;
        readonly int _sampleKernel = -1;
        byte[] _rgba;
        Texture _texture;
        int _width, _height;
        static readonly int SourceId = Shader.PropertyToID("Source");
        static readonly int ResultId = Shader.PropertyToID("Result");
        static readonly int OutSizeId = Shader.PropertyToID("OutSize");
        static readonly int SourceSizeId = Shader.PropertyToID("SourceSize");
        static readonly int Row0Id = Shader.PropertyToID("Row0");
        static readonly int Row1Id = Shader.PropertyToID("Row1");

        /// <summary>True when <see cref="DetectAsync(Texture)"/> can sample on the GPU.</summary>
        public bool SupportsTextureInput => _sampleKernel >= 0;

        public float ScoreThreshold = 0.5f;
        public float PresenceThreshold = 0.5f;
        /// <summary>True when the last landmark pass used the crop tracked from the previous frame.</summary>
        public bool Tracking { get; private set; }
        public float LastPalmScore { get; private set; }
        public float LastPresence { get; private set; }

        /// <summary>Forget the tracked hand (next call runs the palm detector).</summary>
        public void Reset() => _hasRoi = false;

        public HandLandmarkDetector(ModelAsset detectorAsset, ModelAsset landmarkerAsset, TextAsset anchorsCsv, BackendType backend,
            ComputeShader imageSampler = null)
        {
            if (imageSampler != null && SystemInfo.supportsComputeShaders)
            {
                _imageSampler = imageSampler;
                _sampleKernel = imageSampler.FindKernel("SampleAffine");
            }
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
        public Awaitable<HandDetection> DetectAsync(byte[] rgba, int width, int height)
        {
            _rgba = rgba;
            _texture = null;
            _width = width;
            _height = height;
            return Detect(width, height);
        }

        /// <param name="texture">Frame sampled on the GPU (pixel (0,0) bottom-left); needs the image sampler.</param>
        public Awaitable<HandDetection> DetectAsync(Texture texture)
        {
            if (!SupportsTextureInput) throw new InvalidOperationException("HandLandmarkDetector has no GPU image sampler.");
            _texture = texture;
            _rgba = null;
            _width = texture.width;
            _height = texture.height;
            return Detect(_width, _height);
        }

        async Awaitable<HandDetection> Detect(int width, int height)
        {
            var result = new HandDetection { Found = false, Landmarks = _landmarks };
            // A tracked crop that loses the hand falls back to the palm detector within the same frame.
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Tracking = _hasRoi;
                if (!_hasRoi)
                {
                    if (!await FindPalm(width, height)) break;
                    _hasRoi = true;
                }
                if (await RunLandmarker(width, height))
                {
                    result.Found = true;
                    break;
                }
                _hasRoi = false;
                if (!Tracking) break;
            }
            result.Score = Tracking ? LastPresence : LastPalmScore;
            return result;
        }

        /// <summary>Fills a model input tensor with the current frame through the tensor -> image transform m.</summary>
        void Sample(Tensor<float> tensor, float[] pixels, int size, float2x3 m)
        {
            if (_texture == null)
            {
                SampleAffine(_rgba, _width, _height, pixels, size, m);
                tensor.Upload(pixels);
                return;
            }
            // Same contract as SampleAffine: bilinear, black outside the image, values 0..1 (the texture is linear, so
            // the bytes reach the shader unchanged), NHWC order.
            var buffer = ComputeTensorData.Pin(tensor).buffer;
            _imageSampler.SetTexture(_sampleKernel, SourceId, _texture);
            _imageSampler.SetBuffer(_sampleKernel, ResultId, buffer);
            _imageSampler.SetInt(OutSizeId, size);
            _imageSampler.SetVector(SourceSizeId, new Vector4(_width, _height, 0f, 0f));
            _imageSampler.SetVector(Row0Id, new Vector4(m.c0.x, m.c1.x, m.c2.x, 0f));
            _imageSampler.SetVector(Row1Id, new Vector4(m.c0.y, m.c1.y, m.c2.y, 0f));
            int groups = (size + 7) / 8;
            _imageSampler.Dispatch(_sampleKernel, groups, groups, 1);
        }

        async Awaitable<bool> FindPalm(int width, int height)
        {
            int size = Mathf.Max(width, height);
            float scale = size / (float)DetectorSize;
            // tensor -> image (pixel, y-up) transform, letterboxed into a square
            float2x3 m = Mul(Translation(0.5f * new float2(width - size, height + size)), Scale(new float2(scale, -scale)));
            Sample(_detectorInput, _detectorPixels, DetectorSize, m);
            _detector.Schedule(_detectorInput);

            // start all three readbacks before awaiting so they complete together
            var indexRead = (_detector.PeekOutput(0) as Tensor<int>).ReadbackAndCloneAsync();
            var scoreRead = (_detector.PeekOutput(1) as Tensor<float>).ReadbackAndCloneAsync();
            var boxRead = (_detector.PeekOutput(2) as Tensor<float>).ReadbackAndCloneAsync();
            using var index = await indexRead;
            using var score = await scoreRead;
            using var box = await boxRead;
            LastPalmScore = score[0];
            if (score[0] < ScoreThreshold) return false;

            int idx = index[0];
            var anchor = DetectorSize * new float2(_anchors[idx, 0], _anchors[idx, 1]);
            var centre = anchor + new float2(box[0, 0, 0], box[0, 0, 1]);
            float boxSize = math.max(box[0, 0, 2], box[0, 0, 3]);
            var kp0 = anchor + new float2(box[0, 0, 4], box[0, 0, 5]);   // wrist
            var kp2 = anchor + new float2(box[0, 0, 8], box[0, 0, 9]);   // middle finger MCP
            var delta = kp2 - kp0;
            var up = delta / math.max(math.length(delta), 1e-6f);
            centre += 0.5f * boxSize * up;
            float2 centreImage = Mul(m, centre);
            _roi = new Roi
            {
                Centre = new Vector2(centreImage.x, centreImage.y),
                Size = boxSize * 2.6f * scale,
                Rotation = 0.5f * Mathf.PI - math.atan2(delta.y, delta.x),   // tensor space is y-down
            };
            return true;
        }

        async Awaitable<bool> RunLandmarker(int width, int height)
        {
            float2x3 m2 = RoiTransform(_roi);
            Sample(_landmarkerInput, _landmarkerPixels, LandmarkerSize, m2);
            _landmarker.Schedule(_landmarkerInput);

            var landmarksRead = (_landmarker.PeekOutput("Identity") as Tensor<float>).ReadbackAndCloneAsync();
            var presenceRead = (_landmarker.PeekOutput("Identity_1") as Tensor<float>).ReadbackAndCloneAsync();
            using var landmarks = await landmarksRead;
            using var presence = await presenceRead;
            float present = presence[0];
            if (present < 0f || present > 1f) present = 1f / (1f + Mathf.Exp(-present));
            LastPresence = present;
            if (present < PresenceThreshold) return false;

            for (int i = 0; i < NumKeypoints; i++)
            {
                float2 p = Mul(m2, new float2(landmarks[3 * i], landmarks[3 * i + 1]));
                _yUp[i] = new Vector2(p.x, p.y);
                _landmarks[i] = new Vector2(p.x, height - p.y);   // y-up pixel -> y-down pixel
            }
            _roi = RoiFromLandmarks(_yUp);
            return true;
        }

        /// <summary>Landmarker tensor (224², y-down) -> image pixel (y-up) for a crop.</summary>
        static float2x3 RoiTransform(Roi roi)
        {
            var origin = new float2(0.5f * LandmarkerSize, 0.5f * LandmarkerSize);
            float s = roi.Size / LandmarkerSize;
            return Mul(Translation(new float2(roi.Centre.x, roi.Centre.y)), Mul(Mul(Scale(new float2(s, s)), Rotation(roi.Rotation)), Translation(-origin)));
        }

        /// <summary>
        /// Next frame's crop from this frame's landmarks (image pixels, y-up), as MediaPipe's landmarks-to-ROI:
        /// axis wrist -> middle-finger MCP, bounding box of the palm/finger-base points in that frame, square,
        /// scaled x2 and shifted 10% toward the fingers.
        /// </summary>
        public static Roi RoiFromLandmarks(Vector2[] yUp)
        {
            Vector2 axis = yUp[9] - yUp[0];
            Vector2 up = axis.sqrMagnitude > 1e-8f ? axis.normalized : Vector2.up;
            var side = new Vector2(up.y, -up.x);
            float uMin = float.MaxValue, uMax = float.MinValue, vMin = float.MaxValue, vMax = float.MinValue;
            foreach (int i in RoiLandmarks)
            {
                Vector2 d = yUp[i] - yUp[0];
                float u = Vector2.Dot(d, side), v = Vector2.Dot(d, up);
                uMin = Mathf.Min(uMin, u); uMax = Mathf.Max(uMax, u);
                vMin = Mathf.Min(vMin, v); vMax = Mathf.Max(vMax, v);
            }
            float size = Mathf.Max(uMax - uMin, vMax - vMin);
            Vector2 centre = yUp[0] + side * (0.5f * (uMin + uMax)) + up * (0.5f * (vMin + vMax) + RoiShift * size);
            return new Roi
            {
                Centre = centre,
                Size = size * RoiScale,
                Rotation = 0.5f * Mathf.PI + Mathf.Atan2(up.y, up.x),   // same angle as the detector path, in y-up space
            };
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
