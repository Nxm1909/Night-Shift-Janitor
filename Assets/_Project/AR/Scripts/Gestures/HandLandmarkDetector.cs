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
        // Brightness normalisation of the current pass: black point, gain, gamma, on (w > 0.5).
        Vector4 _levels = IdentityLevels;
        byte[] _levelsPixels;
        int _levelsChannels;
        readonly float[] _levelsCurve = new float[LevelsCurveSize];
        readonly int[] _histogram = new int[64];
        int _palmMisses;
        const int LevelsCurveSize = 4096;
        static readonly Vector4 IdentityLevels = new Vector4(0f, 1f, 1f, 0f);
        static readonly int SourceId = Shader.PropertyToID("Source");
        static readonly int ResultId = Shader.PropertyToID("Result");
        static readonly int OutSizeId = Shader.PropertyToID("OutSize");
        static readonly int SourceSizeId = Shader.PropertyToID("SourceSize");
        static readonly int Row0Id = Shader.PropertyToID("Row0");
        static readonly int Row1Id = Shader.PropertyToID("Row1");
        static readonly int TapsId = Shader.PropertyToID("Taps");
        static readonly int LevelsId = Shader.PropertyToID("Levels");

        /// <summary>True when <see cref="DetectAsync(Texture)"/> can sample on the GPU.</summary>
        public bool SupportsTextureInput => _sampleKernel >= 0;

        public float ScoreThreshold = 0.5f;
        public float PresenceThreshold = 0.5f;
        /// <summary>Presence that keeps an already tracked hand (may be lower than <see cref="PresenceThreshold"/>, which
        /// a new hand must reach): a dim or blurred frame then does not drop the hand.</summary>
        public float TrackingPresenceThreshold = 0.5f;
        /// <summary>
        /// Stretch the brightness of each model input (black/white points from the crop, gamma for dark crops) so a dark,
        /// washed-out or low-contrast webcam frame still looks like the images the models were trained on. Needs a CPU copy
        /// of the frame to measure it (the RGBA bytes, or the bytes passed with the texture). Off by default (the phone).
        /// </summary>
        public bool AutoLevels;
        [Range(0f, 1f)] public float AutoLevelsStrength = 1f;
        /// <summary>Up to this many samples per axis are averaged per model pixel when the crop is much larger than the
        /// model input (the palm pass on a 720p frame): less sensor noise and aliasing. 1 = plain bilinear.</summary>
        public int MaxSampleTaps = 1;
        /// <summary>True when the last landmark pass used the crop tracked from the previous frame.</summary>
        public bool Tracking { get; private set; }
        public float LastPalmScore { get; private set; }
        public float LastPresence { get; private set; }

        /// <summary>Forget the tracked hand (next call runs the palm detector).</summary>
        public void Reset()
        {
            _hasRoi = false;
            _palmMisses = 0;
        }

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
            _levelsPixels = rgba;
            _levelsChannels = 4;
            _width = width;
            _height = height;
            return Detect(width, height);
        }

        /// <param name="texture">Frame sampled on the GPU (pixel (0,0) bottom-left); needs the image sampler.</param>
        /// <param name="rgbCopy">Optional RGB24 bytes of the same frame (rows bottom-up), only read to measure brightness
        /// for <see cref="AutoLevels"/>.</param>
        public Awaitable<HandDetection> DetectAsync(Texture texture, byte[] rgbCopy = null)
        {
            if (!SupportsTextureInput) throw new InvalidOperationException("HandLandmarkDetector has no GPU image sampler.");
            _texture = texture;
            _rgba = null;
            _levelsPixels = rgbCopy != null && rgbCopy.Length >= texture.width * texture.height * 3 ? rgbCopy : null;
            _levelsChannels = 3;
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
            int taps = SampleTaps(m, MaxSampleTaps);
            bool levels = _levels.w > 0.5f;
            if (_texture == null)
            {
                SampleAffine(_rgba, _width, _height, pixels, size, m, taps);
                if (levels)
                    for (int i = 0; i < pixels.Length; i++)
                        pixels[i] = _levelsCurve[Mathf.Clamp((int)(pixels[i] * (LevelsCurveSize - 1) + 0.5f), 0, LevelsCurveSize - 1)];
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
            _imageSampler.SetInt(TapsId, taps);
            _imageSampler.SetVector(LevelsId, levels ? _levels : IdentityLevels);
            int groups = (size + 7) / 8;
            _imageSampler.Dispatch(_sampleKernel, groups, groups, 1);
        }

        async Awaitable<bool> FindPalm(int width, int height)
        {
            int size = Mathf.Max(width, height);
            float scale = size / (float)DetectorSize;
            // tensor -> image (pixel, y-up) transform, letterboxed into a square
            float2x3 m = Mul(Translation(0.5f * new float2(width - size, height + size)), Scale(new float2(scale, -scale)));
            // While no palm is found, every other try lifts the shadows harder (a hand in a dark room).
            MeasureLevels(m, DetectorSize, boost: _palmMisses % 2 == 1);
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
            if (score[0] < ScoreThreshold)
            {
                _palmMisses++;
                return false;
            }
            _palmMisses = 0;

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
            MeasureLevels(m2, LandmarkerSize, boost: false);   // levels of the hand crop itself (backlit hands)
            Sample(_landmarkerInput, _landmarkerPixels, LandmarkerSize, m2);
            _landmarker.Schedule(_landmarkerInput);

            var landmarksRead = (_landmarker.PeekOutput("Identity") as Tensor<float>).ReadbackAndCloneAsync();
            var presenceRead = (_landmarker.PeekOutput("Identity_1") as Tensor<float>).ReadbackAndCloneAsync();
            using var landmarks = await landmarksRead;
            using var presence = await presenceRead;
            float present = presence[0];
            if (present < 0f || present > 1f) present = 1f / (1f + Mathf.Exp(-present));
            LastPresence = present;
            if (present < (Tracking ? Mathf.Min(PresenceThreshold, TrackingPresenceThreshold) : PresenceThreshold)) return false;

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

        /// <summary>Samples per axis for the transform m: about one per two image pixels a model pixel spans.</summary>
        static int SampleTaps(float2x3 m, int maxTaps)
        {
            float span = math.length(new float2(m.c0.x, m.c0.y));
            return Mathf.Clamp(Mathf.CeilToInt(span / 2f - 0.001f), 1, Mathf.Max(1, maxTaps));
        }

        /// <summary>
        /// Bilinear sample like Unity's ImageTransform.compute (outside the image = black, values 0..1). With
        /// <paramref name="taps"/> above 1 a grid of taps x taps samples across the model pixel is averaged.
        /// </summary>
        static void SampleAffine(byte[] rgba, int width, int height, float[] dst, int size, float2x3 m, int taps = 1)
        {
            float weight = 1f / (255f * taps * taps);
            for (int oy = 0; oy < size; oy++)
            {
                for (int ox = 0; ox < size; ox++)
                {
                    float r = 0f, g = 0f, b = 0f;
                    for (int ty = 0; ty < taps; ty++)
                    for (int tx = 0; tx < taps; tx++)
                    {
                        float sx = ox + (tx + 0.5f) / taps - 0.5f, sy = oy + (ty + 0.5f) / taps - 0.5f;
                        float px = m.c0.x * sx + m.c1.x * sy + m.c2.x;
                        float py = m.c0.y * sx + m.c1.y * sy + m.c2.y;
                        if (px < 0f || py < 0f || px > width || py > height) continue;   // black
                        float fx = Mathf.Clamp(px - 0.5f, 0f, width - 1f);
                        float fy = Mathf.Clamp(py - 0.5f, 0f, height - 1f);
                        int x0 = (int)fx, y0 = (int)fy;
                        int x1 = Math.Min(x0 + 1, width - 1), y1 = Math.Min(y0 + 1, height - 1);
                        float wx = fx - x0, wy = fy - y0;
                        int i00 = (y0 * width + x0) * 4, i10 = (y0 * width + x1) * 4;
                        int i01 = (y1 * width + x0) * 4, i11 = (y1 * width + x1) * 4;
                        r += Bilinear(rgba, i00, i10, i01, i11, wx, wy);
                        g += Bilinear(rgba, i00 + 1, i10 + 1, i01 + 1, i11 + 1, wx, wy);
                        b += Bilinear(rgba, i00 + 2, i10 + 2, i01 + 2, i11 + 2, wx, wy);
                    }
                    int o = (oy * size + ox) * 3;
                    dst[o] = r * weight;
                    dst[o + 1] = g * weight;
                    dst[o + 2] = b * weight;
                }
            }
        }

        static float Bilinear(byte[] p, int i00, int i10, int i01, int i11, float tx, float ty)
        {
            float a = p[i00] + (p[i10] - p[i00]) * tx;
            float b = p[i01] + (p[i11] - p[i01]) * tx;
            return a + (b - a) * ty;
        }

        /// <summary>
        /// Brightness of the crop m (a 24x24 grid of the CPU copy): black and white points at the 2nd and 98th
        /// percentile of luma (the gain capped at about 4.5x so noise is not blown up), then a gamma that lifts a dark
        /// crop's mean toward 0.45. Sets <see cref="_levels"/> and its lookup curve, or turns levels off.
        /// </summary>
        void MeasureLevels(float2x3 m, int size, bool boost)
        {
            _levels = IdentityLevels;
            if (!AutoLevels || AutoLevelsStrength <= 0f || _levelsPixels == null) return;
            const int grid = 24;
            Array.Clear(_histogram, 0, _histogram.Length);
            int count = 0, channels = _levelsChannels;
            float sum = 0f;
            for (int gy = 0; gy < grid; gy++)
            for (int gx = 0; gx < grid; gx++)
            {
                float2 p = Mul(m, new float2((gx + 0.5f) * size / grid, (gy + 0.5f) * size / grid));
                if (p.x < 0f || p.y < 0f || p.x >= _width || p.y >= _height) continue;
                int i = ((int)p.y * _width + (int)p.x) * channels;
                if (i + 2 >= _levelsPixels.Length) continue;
                float luma = (0.299f * _levelsPixels[i] + 0.587f * _levelsPixels[i + 1] + 0.114f * _levelsPixels[i + 2]) / 255f;
                _histogram[Mathf.Min(63, (int)(luma * 64f))]++;
                sum += luma;
                count++;
            }
            if (count < 32) return;

            float black = Percentile(count * 0.02f), white = Percentile(count * 0.98f);
            float range = Mathf.Max(white - black, 0.22f);
            if (white - black < range) black = Mathf.Clamp(0.5f * (white + black) - 0.5f * range, 0f, 1f - range);
            float gain = 1f / range;
            float mean = Mathf.Clamp01((sum / count - black) * gain);
            float gamma = mean < 0.42f ? Mathf.Clamp(Mathf.Log(0.45f) / Mathf.Log(Mathf.Max(mean, 0.03f)), 0.45f, 1f) : 1f;
            if (boost) gamma = Mathf.Max(0.35f, gamma * 0.7f);

            float s = Mathf.Clamp01(AutoLevelsStrength);
            black *= s;
            gain = Mathf.Lerp(1f, gain, s);
            gamma = Mathf.Lerp(1f, gamma, s);
            if (black < 0.01f && Mathf.Abs(gain - 1f) < 0.05f && Mathf.Abs(gamma - 1f) < 0.03f) return;   // already fine
            _levels = new Vector4(black, gain, gamma, 1f);
            for (int i = 0; i < LevelsCurveSize; i++)
                _levelsCurve[i] = Mathf.Pow(Mathf.Clamp01((i / (float)(LevelsCurveSize - 1) - black) * gain), gamma);
        }

        /// <summary>Luma (0..1) below which <paramref name="rank"/> of the histogram samples lie.</summary>
        float Percentile(float rank)
        {
            int seen = 0;
            for (int bin = 0; bin < _histogram.Length; bin++)
            {
                seen += _histogram[bin];
                if (seen >= rank) return (bin + 0.5f) / _histogram.Length;
            }
            return 1f;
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
