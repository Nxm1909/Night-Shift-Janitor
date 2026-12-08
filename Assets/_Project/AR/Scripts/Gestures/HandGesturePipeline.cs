using System;
using Unity.InferenceEngine;
using UnityEngine;

namespace NightShiftJanitor.AR.Gestures
{
    /// <summary>
    /// The gesture chain shared by every frame source (the AR phone camera, the PC webcam):
    /// BlazeHand landmarks -> gesture_mlp -> <see cref="GestureStateMachine"/>.
    /// One run at a time; the caller passes the clock it uses (Time.time in the AR app, unscaled time while the PC game is paused).
    /// </summary>
    public sealed class HandGesturePipeline : IDisposable
    {
        readonly HandLandmarkDetector _detector;
        readonly GestureClassifier _classifier;

        public readonly GestureStateMachine State = new GestureStateMachine();
        /// <summary>Last landmarks, normalised 0..1 in the analysed image (x right, y down). Valid when HandFound.</summary>
        public readonly Vector2[] NormalisedLandmarks = new Vector2[GestureFeatures.LandmarkCount];
        public float[] LastProbabilities { get; } = new float[GestureClassifier.ClassCount];
        public bool HandFound { get; private set; }
        public bool Busy { get; private set; }
        public string Status { get; private set; } = "ready";
        public float InferenceMilliseconds { get; private set; }
        /// <summary>Counts finished runs (hand or not): a change means new landmarks / a new "no hand".</summary>
        public int ResultCount { get; private set; }
        public BackendType Backend { get; }
        public HandLandmarkDetector Detector => _detector;

        public HandGesturePipeline(ModelAsset handDetector, ModelAsset handLandmarker, TextAsset handAnchors,
            ModelAsset gestureClassifier, BackendType backend, ComputeShader imageSampler = null)
        {
            Backend = backend;
            _detector = new HandLandmarkDetector(handDetector, handLandmarker, handAnchors, backend, imageSampler);
            _classifier = new GestureClassifier(gestureClassifier);
            Status = "ready (" + backend + ")";
        }

        /// <param name="rgba">RGBA32 pixels, rows bottom-up (Texture2D layout).</param>
        public async Awaitable Run(byte[] rgba, int width, int height, float time)
        {
            Busy = true;
            float started = Time.realtimeSinceStartup;
            try { Complete(await _detector.DetectAsync(rgba, width, height), width, height, time); }
            catch (Exception e) { Fail(e); }
            finally { Finish(started); }
        }

        /// <summary>GPU path: the detector samples the texture directly (needs the image sampler compute shader).</summary>
        /// <param name="rgbCopy">Optional RGB24 bytes of the frame, for the detector's AutoLevels brightness measure.</param>
        public async Awaitable Run(Texture source, float time, byte[] rgbCopy = null)
        {
            Busy = true;
            float started = Time.realtimeSinceStartup;
            try { Complete(await _detector.DetectAsync(source, rgbCopy), source.width, source.height, time); }
            catch (Exception e) { Fail(e); }
            finally { Finish(started); }
        }

        public void Reset()
        {
            State.Reset();
            HandFound = false;
            _detector.Reset();
        }

        void Complete(HandDetection hand, int width, int height, float time)
        {
            ResultCount++;
            if (!hand.Found)
            {
                HandFound = false;
                State.ObserveNoHand(time);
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
            State.Observe(probabilities, pinch, time, GestureStateMachine.LooksPinched(hand.Landmarks, State.PinchTouchRatio));
            Status = $"{State.Candidate} {State.CandidateConfidence:0.00}";
        }

        void Fail(Exception e)
        {
            HandFound = false;
            Status = "error: " + e.Message;
            Debug.LogException(e);
        }

        void Finish(float started)
        {
            InferenceMilliseconds = (Time.realtimeSinceStartup - started) * 1000f;
            Busy = false;
        }

        public void Dispose()
        {
            _detector?.Dispose();
            _classifier?.Dispose();
        }
    }
}
