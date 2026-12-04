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
    /// Runs the gesture pipeline (<see cref="HandGesturePipeline"/>) on the AR camera image (the phone's rear camera):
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

        static readonly GestureStateMachine IdleState = new GestureStateMachine();
        static readonly Vector2[] NoLandmarks = new Vector2[GestureFeatures.LandmarkCount];
        static readonly float[] NoProbabilities = new float[GestureClassifier.ClassCount];

        public GestureStateMachine State => _pipeline != null ? _pipeline.State : IdleState;
        /// <summary>Last landmarks, normalised 0..1 in the camera image (x right, y down). Valid when HandFound.</summary>
        public Vector2[] NormalisedLandmarks => _pipeline != null ? _pipeline.NormalisedLandmarks : NoLandmarks;
        public bool HandFound => _pipeline != null && _pipeline.HandFound;
        public string Status => _pipeline != null ? _pipeline.Status : _status;
        public float InferenceMilliseconds => _pipeline != null ? _pipeline.InferenceMilliseconds : 0f;
        public float[] LastProbabilities => _pipeline != null ? _pipeline.LastProbabilities : NoProbabilities;
        /// <summary>One-line pipeline state for the on-screen diagnostics.</summary>
        public string DebugLine
        {
            get
            {
                var detector = _pipeline?.Detector;
                return detector == null ? Status
                    : $"{backend} · {(detector.Tracking ? "track" : "detect")} · palm {detector.LastPalmScore:0.00} · có tay {detector.LastPresence:0.00}";
            }
        }

        HandGesturePipeline _pipeline;
        string _status = "off";
        byte[] _rgba;
        int _width, _height;
        bool _failed;

        public void SetCameraManager(ARCameraManager manager) => cameraManager = manager;

        void OnEnable()
        {
            if (_pipeline != null || _failed) return;
            try
            {
                _pipeline = new HandGesturePipeline(handDetector, handLandmarker, handAnchors, gestureClassifier, backend);
            }
            catch (Exception e)
            {
                _failed = true;
                _status = "error: " + e.Message;
                Debug.LogException(e, this);
            }
        }

        void OnDisable() => _pipeline?.Reset();

        void OnDestroy() => _pipeline?.Dispose();

        void Update()
        {
            if (_pipeline == null || _pipeline.Busy || cameraManager == null) return;
            if (!cameraManager.TryAcquireLatestCpuImage(out XRCpuImage image))
            {
                _status = "no camera image";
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

        async void Run(int width, int height) => await _pipeline.Run(_rgba, width, height, Time.time);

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
