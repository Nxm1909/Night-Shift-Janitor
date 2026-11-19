using System;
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

        public readonly GestureStateMachine State = new GestureStateMachine();
        /// <summary>Last landmarks, normalised 0..1 in the camera image (x right, y down). Valid when HandFound.</summary>
        public readonly Vector2[] NormalisedLandmarks = new Vector2[GestureFeatures.LandmarkCount];
        public bool HandFound { get; private set; }
        public string Status { get; private set; } = "off";
        public float InferenceMilliseconds { get; private set; }
        public float[] LastProbabilities { get; } = new float[GestureClassifier.ClassCount];

        HandLandmarkDetector _detector;
        GestureClassifier _classifier;
        byte[] _rgba;
        bool _busy;
        bool _failed;

        public void SetCameraManager(ARCameraManager manager) => cameraManager = manager;

        void OnEnable()
        {
            if (_detector != null || _failed) return;
            try
            {
                var backend = SystemInfo.supportsComputeShaders ? BackendType.GPUCompute : BackendType.CPU;
                _detector = new HandLandmarkDetector(handDetector, handLandmarker, handAnchors, backend);
                _classifier = new GestureClassifier(gestureClassifier, backend);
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
            int width, height;
            using (image)
            {
                float shrink = Mathf.Min(1f, analysisSize / (float)Mathf.Max(image.width, image.height));
                width = Mathf.Max(2, Mathf.RoundToInt(image.width * shrink) & ~1);
                height = Mathf.Max(2, Mathf.RoundToInt(image.height * shrink) & ~1);
                var conversion = new XRCpuImage.ConversionParams(image, TextureFormat.RGBA32, XRCpuImage.Transformation.MirrorY)
                {
                    outputDimensions = new Vector2Int(width, height)
                };
                int bytes = image.GetConvertedDataSize(conversion);
                if (_rgba == null || _rgba.Length != bytes) _rgba = new byte[bytes];
                using var buffer = new NativeArray<byte>(bytes, Allocator.Temp);
                image.Convert(conversion, buffer);
                buffer.CopyTo(_rgba);
            }
            Run(width, height);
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
                var probabilities = await _classifier.ClassifyAsync(hand.Landmarks);
                Array.Copy(probabilities, LastProbabilities, LastProbabilities.Length);
                Vector2 pinch = (hand.Landmarks[4] + hand.Landmarks[8]) * (0.5f / shorter);
                HandFound = true;
                State.Observe(probabilities, pinch, Time.time);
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
    }
}
