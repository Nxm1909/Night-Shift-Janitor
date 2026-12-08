using System;
using System.IO.MemoryMappedFiles;
using NightShiftJanitor.AR.Gestures;
using Unity.InferenceEngine;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.HandSigil
{
    /// <summary>
    /// PC webcam hands for the wall sigil. Frames come from the camera bridge (DL/GestureRecognition/camera_bridge.py,
    /// started by <see cref="CameraBridgeLauncher"/> while active); this asks for frames through the shared memory
    /// "NSJ_HandFrames" (Unity's WebCamTexture only gets black frames from the OBS Virtual Camera). Each new frame runs the AR hand pipeline
    /// (BlazeHand -> gesture MLP -> GestureStateMachine), on the GPU when compute shaders are available.
    /// Runs on unscaled time: the game is paused while the sigil panel is open.
    /// </summary>
    public sealed class WebcamHandTracker : MonoBehaviour
    {
        const string SharedMemoryName = "NSJ_HandFrames";
        const int Header = 64;
        const int Capacity = Header + 1280 * 720 * 3;

        [SerializeField] private ModelAsset handDetector;
        [SerializeField] private ModelAsset handLandmarker;
        [SerializeField] private TextAsset handAnchors;
        [SerializeField] private ModelAsset gestureClassifier;
        [Tooltip("HandImageSample.compute: lets the hand models read the frame on the GPU.")]
        [SerializeField] private ComputeShader imageSampler;
        [Tooltip("Off: the CPU path the AR phone app uses (proven). On: GPU sampling + GPU inference (falls back to CPU on error).")]
        [SerializeField] private bool useGpu = false;
        [Tooltip("Logs the hand status every few seconds while the panel is open.")]
        [SerializeField] private bool logStatus = true;
        [Tooltip("The bridge needs a few seconds to start MediaPipe and open the camera.")]
        [SerializeField, Min(1f)] private float startTimeoutSeconds = 12f;
        [Header("Smoothing (1€ filter)")]
        [SerializeField, Min(0.01f)] private float minCutoff = 1.2f;
        [SerializeField, Min(0f)] private float beta = 0.6f;
        [Header("Poor cameras (dark, noisy, low quality)")]
        [Tooltip("Normalise the brightness/contrast of what the hand models see (the frame shown is unchanged).")]
        [SerializeField] private bool autoLevels = true;
        [SerializeField, Range(0f, 1f)] private float autoLevelsStrength = 1f;
        [Tooltip("Samples averaged per model pixel on large crops (noise reduction). 1 = off.")]
        [SerializeField, Range(1, 4)] private int maxSampleTaps = 3;
        [Tooltip("Palm detector score that (re)acquires a hand.")]
        [SerializeField, Range(0.1f, 0.9f)] private float palmScoreThreshold = 0.4f;
        [Tooltip("Landmarker presence a new hand must reach.")]
        [SerializeField, Range(0.1f, 0.9f)] private float presenceThreshold = 0.5f;
        [Tooltip("Lower presence that keeps a hand already being tracked (dim or blurred frames).")]
        [SerializeField, Range(0.1f, 0.9f)] private float trackingPresenceThreshold = 0.3f;
        [Tooltip("A hand missing for shorter than this keeps its last landmarks (single dropped frames).")]
        [SerializeField, Range(0f, 0.6f)] private float lostGraceSeconds = 0.2f;

        public bool Active { get; private set; }
        /// <summary>No frame arrived in time, or the models could not load: the panel falls back to the mouse.</summary>
        public bool Failed { get; private set; }
        public bool HasFrame { get; private set; }
        public string Status { get; private set; } = "off";
        /// <summary>The camera frame, rows bottom-up; show it mirrored (uvRect x 1, width -1) like a mirror.</summary>
        public Texture Video => _frame;
        public HandGesturePipeline Pipeline => _pipeline;
        /// <summary>A hand is tracked (or was, less than lostGraceSeconds ago).</summary>
        public bool HandFound => _pipeline != null && (_pipeline.HandFound || (_hadHand && Time.unscaledTime - _lastHandTime < lostGraceSeconds));
        /// <summary>Smoothed landmarks in mirrored view space: 0..1, x right, y up.</summary>
        public readonly Vector2[] ViewLandmarks = new Vector2[GestureFeatures.LandmarkCount];
        /// <summary>Unsmoothed landmarks of the last analysed frame, mirrored view space (for gesture timing).</summary>
        public readonly Vector2[] RawLandmarks = new Vector2[GestureFeatures.LandmarkCount];
        /// <summary>Changes once per analysed frame; <see cref="LastResultHadHand"/> tells what it found.</summary>
        public int ResultCount { get; private set; }
        public bool LastResultHadHand { get; private set; }
        /// <summary>Width / height of the camera frame.</summary>
        public float Aspect => _frame != null && _frame.height > 0 ? _frame.width / (float)_frame.height : 4f / 3f;
        /// <summary>Smoothed thumb/index midpoint in mirrored view space (the pen).</summary>
        public Vector2 PenPoint { get; private set; }

        HandGesturePipeline _pipeline;
        MemoryMappedFile _memory;
        MemoryMappedViewAccessor _view;
        Texture2D _frame, _analysis;
        byte[] _rgb, _rgba;
        long _lastSeq = -1;
        float _startedAt, _nextLog;
        bool _startedBridge, _gpuFailed, _hadHand;
        float _lastHandTime = float.NegativeInfinity;
        int _seenResult = -1;
        int _frames, _analysed;
        readonly OneEuroFilter[] _filters = new OneEuroFilter[GestureFeatures.LandmarkCount];
        readonly OneEuroFilter _penFilter = new OneEuroFilter();

        public void Begin()
        {
            if (Active) return;
            Active = true;
            Failed = false;
            HasFrame = false;
            _lastSeq = -1;
            _frames = _analysed = 0;
            _hadHand = false;
            LastResultHadHand = false;
            _seenResult = _pipeline != null ? _pipeline.ResultCount : -1;
            _startedAt = Time.unscaledTime;
            _nextLog = _startedAt + 2f;
            Status = "starting camera";
            try
            {
                _pipeline ??= CreatePipeline();
                _pipeline.Reset();
                ResetFilters();
                _memory = MemoryMappedFile.CreateOrOpen(SharedMemoryName, Capacity);
                _view = _memory.CreateViewAccessor();
                Request();
                if (!CameraBridgeLauncher.IsRunning)
                {
                    CameraBridgeLauncher.Start();
                    _startedBridge = CameraBridgeLauncher.IsRunning;
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e, this);
                Fail("error: " + e.Message);
            }
        }

        public void End()
        {
            if (!Active) return;
            Active = false;
            HasFrame = false;
            _pipeline?.Reset();
            CloseMemory();
            if (_startedBridge) CameraBridgeLauncher.Stop();
            _startedBridge = false;
            Status = "off";
            HandGestureTelemetry.ReportCamera(HandGestureTelemetry.CameraState.Off, GestureClass.None, 0f);
        }

        HandGesturePipeline CreatePipeline()
        {
            bool gpu = useGpu && !_gpuFailed && imageSampler != null && SystemInfo.supportsComputeShaders;
            var pipeline = new HandGesturePipeline(handDetector, handLandmarker, handAnchors, gestureClassifier,
                gpu ? BackendType.GPUCompute : BackendType.CPU, gpu ? imageSampler : null);
            var detector = pipeline.Detector;
            detector.AutoLevels = autoLevels;
            detector.AutoLevelsStrength = autoLevelsStrength;
            // The CPU crop runs on the main thread: at most 2x2 taps there.
            detector.MaxSampleTaps = gpu ? maxSampleTaps : Mathf.Min(maxSampleTaps, 2);
            detector.ScoreThreshold = palmScoreThreshold;
            detector.PresenceThreshold = presenceThreshold;
            detector.TrackingPresenceThreshold = trackingPresenceThreshold;
            Debug.Log($"[Hand sigil] hand models on {pipeline.Backend}{(gpu ? " (GPU frame sampling)" : "")}.", this);
            return pipeline;
        }

        void Update()
        {
            if (!Active || Failed) return;
            Request();
            if (TryReadFrame())
            {
                HasFrame = true;
                _frames++;
                if (!_pipeline.Busy) Analyse();
            }
            else if (!HasFrame && Time.unscaledTime - _startedAt > startTimeoutSeconds)
            {
                Fail(CameraBridgeLauncher.IsRunning ? "no camera frames" : "camera bridge not running");
                return;
            }
            UpdateView();
            ReportTelemetry();
            LogStatus();
        }

        /// <summary>Camera state and settled gesture for the Adafruit IO dashboard.</summary>
        void ReportTelemetry()
        {
            if (!HasFrame)
            {
                HandGestureTelemetry.ReportCamera(HandGestureTelemetry.CameraState.Starting, GestureClass.None, 0f);
                return;
            }
            if (!HandFound || _pipeline == null)
            {
                HandGestureTelemetry.ReportCamera(HandGestureTelemetry.CameraState.NoHand, GestureClass.None, 0f);
                return;
            }
            GestureClass gesture = _pipeline.State.Stable;
            float[] p = _pipeline.LastProbabilities;
            int index = (int)gesture;
            float confidence = p != null && index >= 0 && index < p.Length ? p[index] : 0f;
            HandGestureTelemetry.ReportCamera(HandGestureTelemetry.CameraState.Tracking, gesture, confidence);
        }

        void LogStatus()
        {
            if (!logStatus || Time.unscaledTime < _nextLog) return;
            _nextLog = Time.unscaledTime + 3f;
            var detector = _pipeline?.Detector;
            Debug.Log($"[Hand sigil] camera {(HasFrame ? $"{_frame.width}x{_frame.height}" : "waiting")}, {_frames} frames, " +
                      $"{_analysed} analysed on {_pipeline?.Backend} | hand {(HandFound ? "FOUND" : "none")} | " +
                      $"palm {detector?.LastPalmScore:0.00} presence {detector?.LastPresence:0.00} | " +
                      $"gesture {_pipeline?.State.Stable} ({_pipeline?.Status}) | {_pipeline?.InferenceMilliseconds:0} ms", this);
        }

        /// <summary>Tells the bridge a viewer is present (it streams while this is under a second old).</summary>
        void Request()
        {
            _view?.Write(8, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }

        bool TryReadFrame()
        {
            if (_view == null) return false;
            long seq = _view.ReadInt64(16);
            if (seq <= 0 || (seq & 1) != 0 || seq == _lastSeq) return false;
            int width = _view.ReadInt32(24), height = _view.ReadInt32(28), channels = _view.ReadInt32(32);
            int size = width * height * 3;
            if (channels != 3 || width <= 0 || height <= 0 || Header + size > Capacity) return false;
            if (_rgb == null || _rgb.Length != size) _rgb = new byte[size];
            _view.ReadArray(Header, _rgb, 0, size);
            if (_view.ReadInt64(16) != seq) return false;   // overwritten while copying: take the next one
            _lastSeq = seq;

            if (_frame == null || _frame.width != width || _frame.height != height)
            {
                if (_frame != null) Destroy(_frame);
                // linear: the bytes reach the hand models unchanged (no sRGB conversion when sampled)
                _frame = new Texture2D(width, height, TextureFormat.RGB24, false, true)
                    { name = "HandSigilCamera", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            }
            _frame.LoadRawTextureData(_rgb);
            _frame.Apply(false);
            return true;
        }

        async void Analyse()
        {
            _analysed++;
            if (_pipeline.Detector.SupportsTextureInput)
            {
                // The palm and landmark passes must see the same frame, while new frames keep arriving for display.
                if (_analysis == null || _analysis.width != _frame.width || _analysis.height != _frame.height)
                {
                    if (_analysis != null) Destroy(_analysis);
                    _analysis = new Texture2D(_frame.width, _frame.height, TextureFormat.RGB24, false, true)
                        { name = "HandSigilAnalysis", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
                }
                Graphics.CopyTexture(_frame, _analysis);
                await _pipeline.Run(_analysis, Time.unscaledTime, _rgb);
                if (_pipeline != null && _pipeline.Status.StartsWith("error"))
                {
                    // The GPU path failed: rebuild on the CPU path the AR phone app uses.
                    Debug.LogWarning("[Hand sigil] GPU hand path failed, switching to CPU.", this);
                    _gpuFailed = true;
                    _pipeline.Dispose();
                    _pipeline = CreatePipeline();
                    ResetFilters();
                }
                return;
            }
            int pixels = _frame.width * _frame.height;
            if (_rgba == null || _rgba.Length != pixels * 4) _rgba = new byte[pixels * 4];
            for (int i = 0, j = 0; i < pixels; i++, j += 3)
            {
                _rgba[4 * i] = _rgb[j];
                _rgba[4 * i + 1] = _rgb[j + 1];
                _rgba[4 * i + 2] = _rgb[j + 2];
                _rgba[4 * i + 3] = 255;
            }
            await _pipeline.Run(_rgba, _frame.width, _frame.height, Time.unscaledTime);
        }

        void UpdateView()
        {
            float now = Time.unscaledTime;
            if (_pipeline.ResultCount != _seenResult)
            {
                _seenResult = _pipeline.ResultCount;
                LastResultHadHand = _pipeline.HandFound;
                if (LastResultHadHand)
                    for (int i = 0; i < RawLandmarks.Length; i++) RawLandmarks[i] = ToView(_pipeline.NormalisedLandmarks[i]);
                ResultCount++;
            }
            if (!_pipeline.HandFound)
            {
                // A dropped frame or two keeps the last pose (no jump when the hand comes back); after that, let go.
                if (!HandFound)
                {
                    _hadHand = false;
                    ResetFilters();
                }
                return;
            }
            _hadHand = true;
            _lastHandTime = now;
            var raw = _pipeline.NormalisedLandmarks;
            for (int i = 0; i < raw.Length; i++)
                ViewLandmarks[i] = _filters[i].Filter(ToView(raw[i]), now);
            PenPoint = _penFilter.Filter(ToView((raw[4] + raw[8]) * 0.5f), now);
            Status = _pipeline.Status;
        }

        /// <summary>Image (x right, y down) -> mirrored view (x flipped, y up).</summary>
        static Vector2 ToView(Vector2 image) => new Vector2(1f - image.x, 1f - image.y);

        void ResetFilters()
        {
            for (int i = 0; i < _filters.Length; i++)
            {
                _filters[i] ??= new OneEuroFilter();
                _filters[i].MinCutoff = minCutoff;
                _filters[i].Beta = beta;
                _filters[i].Reset();
            }
            _penFilter.MinCutoff = minCutoff;
            _penFilter.Beta = beta;
            _penFilter.Reset();
        }

        void Fail(string status)
        {
            Failed = true;
            Status = status;
            HandGestureTelemetry.ReportCamera(HandGestureTelemetry.CameraState.Error, GestureClass.None, 0f);
            Debug.LogWarning("[Hand sigil] webcam hands unavailable: " + status, this);
        }

        void CloseMemory()
        {
            _view?.Dispose();
            _view = null;
            _memory?.Dispose();
            _memory = null;
        }

        void OnDisable() => End();

        void OnDestroy()
        {
            End();
            _pipeline?.Dispose();
            _pipeline = null;
            if (_frame != null) Destroy(_frame);
            if (_analysis != null) Destroy(_analysis);
        }
    }
}
