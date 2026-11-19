using System;
using System.IO;
using Unity.Collections;
using Unity.InferenceEngine;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace NightShiftJanitor.AR.Gestures
{
    /// <summary>
    /// Runs the gesture pipeline on the AR camera image (the phone's rear camera):
    /// ARCore CPU image -> BlazeHand landmarks -> gesture_mlp -> <see cref="GestureStateMachine"/>.
    /// Inference runs back-to-back but never more than one frame at a time.
    /// </summary>
    public sealed class HandGestureTracker : MonoBehaviour
    {
        [SerializeField] ARCameraManager cameraManager;
        [SerializeField] ModelAsset handDetector;
        [SerializeField] ModelAsset handLandmarker;
        [SerializeField] TextAsset handAnchors;
        [SerializeField] ModelAsset gestureClassifier;
        [Tooltip("Longest side of the image fed to the hand detector.")]
        [SerializeField, Range(160, 1280)] int analysisSize = 480;
        [Tooltip("CPU (Burst) keeps the GPU free for AR rendering; GPUCompute on OpenGL ES measured ~300 ms per hand.")]
        [SerializeField] BackendType backend = BackendType.CPU;

        public readonly GestureStateMachine State = new GestureStateMachine();
        /// <summary>Last landmarks, normalised 0..1 in the camera image (x right, y down). Valid when HandFound.</summary>
        public readonly Vector2[] NormalisedLandmarks = new Vector2[GestureFeatures.LandmarkCount];
        public bool HandFound { get; private set; }
        public string Status { get; private set; } = "off";
        public float InferenceMilliseconds { get; private set; }
        public float[] LastProbabilities { get; } = new float[GestureClassifier.ClassCount];
        /// <summary>One-line pipeline state for the on-screen diagnostics.</summary>
        public string DebugLine => _detector == null ? Status
            : $"{backend} · {(_detector.Tracking ? "track" : "detect")} · palm {_detector.LastPalmScore:0.00} · có tay {_detector.LastPresence:0.00}";

        HandLandmarkDetector _detector;
        GestureClassifier _classifier;
        byte[] _rgba;
        int _width, _height;
        bool _busy;
        bool _failed;

        public void SetCameraManager(ARCameraManager manager) => cameraManager = manager;

        void OnEnable()
        {
            if (_detector != null || _failed) return;
            try
            {
                _detector = new HandLandmarkDetector(handDetector, handLandmarker, handAnchors, backend);
                _classifier = new GestureClassifier(gestureClassifier);
                Status = "ready (" + backend + ")";
            }
            catch (Exception e)
            {
                _failed = true;
                Status = "error: " + e.Message;
                Debug.LogException(e, this);
            }
        }

        void OnDisable()
        {
            State.Reset();
            HandFound = false;
            _detector?.Reset();
        }

        void OnDestroy()
        {
            _detector?.Dispose();
            _classifier?.Dispose();
        }

        void Update()
        {
            if (_busy || _detector == null || cameraManager == null) return;
            if (!cameraManager.TryAcquireLatestCpuImage(out XRCpuImage image))
            {
                Status = "no camera image";
                return;
            }
            using (image)
            {
                float shrink = Mathf.Min(1f, analysisSize / (float)Mathf.Max(image.width, image.height));
                _width = Mathf.Max(2, Mathf.RoundToInt(image.width * shrink) & ~1);
                _height = Mathf.Max(2, Mathf.RoundToInt(image.height * shrink) & ~1);
                // XRCpuImage rows are top-down; MirrorX reverses the row order, giving the bottom-up (Texture2D)
                // layout HandLandmarkDetector expects. (MirrorY would mirror left/right instead: a 180° turned hand.)
                var conversion = new XRCpuImage.ConversionParams(image, TextureFormat.RGBA32, XRCpuImage.Transformation.MirrorX)
                {
                    outputDimensions = new Vector2Int(_width, _height)
                };
                int bytes = image.GetConvertedDataSize(conversion);
                if (_rgba == null || _rgba.Length != bytes) _rgba = new byte[bytes];
                using var buffer = new NativeArray<byte>(bytes, Allocator.Temp);
                image.Convert(conversion, buffer);
                buffer.CopyTo(_rgba);
            }
            Run(_width, _height);
        }

        async void Run(int width, int height)
        {
            _busy = true;
            float started = Time.realtimeSinceStartup;
            try
            {
                var hand = await _detector.DetectAsync(_rgba, width, height);
                if (!hand.Found)
                {
                    HandFound = false;
                    State.ObserveNoHand(Time.time);
                    Status = $"no hand ({hand.Score:0.00})";
                    return;
                }
                float shorter = Mathf.Min(width, height);
                for (int i = 0; i < GestureFeatures.LandmarkCount; i++)
                    NormalisedLandmarks[i] = new Vector2(hand.Landmarks[i].x / width, hand.Landmarks[i].y / height);
                var probabilities = _classifier.Classify(hand.Landmarks);
                Array.Copy(probabilities, LastProbabilities, LastProbabilities.Length);
                Vector2 pinch = (hand.Landmarks[4] + hand.Landmarks[8]) * (0.5f / shorter);
                HandFound = true;
                State.Observe(probabilities, pinch, Time.time,
                    GestureStateMachine.LooksPinched(hand.Landmarks, State.PinchTouchRatio));
                Status = $"{State.Candidate} {State.CandidateConfidence:0.00}";
            }
            catch (Exception e)
            {
                Status = "error: " + e.Message;
                Debug.LogException(e, this);
            }
            finally
            {
                InferenceMilliseconds = (Time.realtimeSinceStartup - started) * 1000f;
                _busy = false;
            }
        }

        /// <summary>Saves the last analysed frame (what the hand models see) as a PNG; returns its path or null.</summary>
        public string SaveDebugFrame()
        {
            if (_rgba == null) return null;
            var texture = new Texture2D(_width, _height, TextureFormat.RGBA32, false);
            try
            {
                texture.LoadRawTextureData(_rgba);   // bottom-up rows, as Texture2D stores them
                texture.Apply(false);
                string folder = Path.Combine(Application.persistentDataPath, "hand-frames");
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, $"frame-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
                File.WriteAllBytes(path, texture.EncodeToPNG());
                Debug.Log("[AR] hand frame saved: " + path, this);
                return path;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AR] hand frame not saved: " + e.Message, this);
                return null;
            }
            finally
            {
                Destroy(texture);
            }
        }
    }
}
