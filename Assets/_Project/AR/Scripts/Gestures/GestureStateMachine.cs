using UnityEngine;

namespace NightShiftJanitor.AR.Gestures
{
    /// <summary>
    /// Turns per-frame classifier output into game controls without flicker.
    /// - A gesture counts only after <see cref="ConfirmFrames"/> agreeing frames above <see cref="MinConfidence"/>.
    /// - Pinch acts as a virtual joystick: the pinch point when it starts is the stick centre.
    /// - Fist means "clean" (the minigame asks for it to be held about a second).
    /// - A hand missing for <see cref="LostSeconds"/> releases everything.
    /// Pinch-drag is protected against classifier flicker while the hand moves:
    /// - Frames where thumb and index tips still touch (<see cref="LooksPinched"/>) keep the pinch.
    /// - Leaving it takes <see cref="PinchExitFrames"/> frames, and the hand may vanish for <see cref="PinchLostSeconds"/>.
    /// - A pinch picked up again within <see cref="ReanchorSeconds"/> keeps its old stick centre, so the walk goes on.
    /// Plain C# so it can be unit tested.
    /// </summary>
    public sealed class GestureStateMachine
    {
        public int ConfirmFrames = 3;
        public float MinConfidence = 0.6f;
        public float LostSeconds = 0.35f;
        /// <summary>Hand travel (fraction of the image's shorter side) for full stick deflection.</summary>
        public float StickRadius = 0.12f;
        public float DeadZone = 0.15f;
        /// <summary>Non-pinch frames needed to leave a pinch (other gestures need <see cref="ConfirmFrames"/>).</summary>
        public int PinchExitFrames = 4;
        public float PinchLostSeconds = 0.6f;
        public float ReanchorSeconds = 0.8f;
        /// <summary>Thumb tip to index tip distance, as a fraction of the wrist to middle-knuckle length, that still counts as touching.</summary>
        public float PinchTouchRatio = 0.45f;

        public GestureClass Stable { get; private set; } = GestureClass.None;
        public GestureClass Candidate { get; private set; } = GestureClass.None;
        public float CandidateConfidence { get; private set; }
        /// <summary>Stick deflection, x right / y up, magnitude 0..1. Non-zero only while pinching.</summary>
        public Vector2 Move { get; private set; }
        public bool CleanHeld => Stable == GestureClass.Fist;
        public bool HandVisible { get; private set; }

        int _streak;
        float _lastSeen = float.NegativeInfinity;
        Vector2 _anchor;
        bool _hasAnchor;
        int _pinchMisses;
        float _pinchEnded = float.NegativeInfinity;

        /// <param name="probabilities">classifier output (GestureClass order)</param>
        /// <param name="pinchPoint">thumb tip / index tip midpoint, normalised by the image's shorter side, y-down</param>
        /// <param name="fingersTouch">landmark check that thumb and index tips still touch (<see cref="LooksPinched"/>)</param>
        public void Observe(float[] probabilities, Vector2 pinchPoint, float time, bool fingersTouch = false)
        {
            HandVisible = true;
            _lastSeen = time;
            int best = 0;
            for (int i = 1; i < probabilities.Length; i++) if (probabilities[i] > probabilities[best]) best = i;
            var predicted = probabilities[best] >= MinConfidence ? (GestureClass)best : GestureClass.None;
            CandidateConfidence = probabilities[best];
            if (predicted == Candidate) _streak++;
            else
            {
                Candidate = predicted;
                _streak = 1;
            }

            if (Stable == GestureClass.Pinch)
            {
                // A confident fist always wins: seen from the back of the hand, a fist also brings the thumb and index
                // tips together, so the finger check must not hold the pinch against it.
                if (Candidate == GestureClass.Fist && _streak >= ConfirmFrames)
                    Enter(GestureClass.Fist, pinchPoint, time);
                else
                {
                    // Hold the pinch through flicker: only a run of frames that neither the classifier nor the fingers
                    // call a pinch ends it.
                    if (predicted == GestureClass.Pinch || (fingersTouch && predicted != GestureClass.Fist)) _pinchMisses = 0;
                    else _pinchMisses++;
                    if (_pinchMisses >= PinchExitFrames)
                        Enter(_streak >= ConfirmFrames ? Candidate : GestureClass.None, pinchPoint, time);
                }
            }
            else if (_streak >= ConfirmFrames && Stable != Candidate) Enter(Candidate, pinchPoint, time);
            UpdateStick(pinchPoint);
        }

        /// <summary>
        /// Thumb tip (4) and index tip (8) touch, relative to hand size (wrist 0 to middle knuckle 9), with the index not
        /// curled into the palm: its tip farther from the wrist than its middle joint (6) and than 0.8 hand size.
        /// </summary>
        public static bool LooksPinched(Vector2[] landmarks, float touchRatio = 0.45f)
        {
            if (landmarks == null || landmarks.Length < 21) return false;
            float hand = Vector2.Distance(landmarks[0], landmarks[9]);
            if (hand < 1e-5f) return false;
            bool touching = Vector2.Distance(landmarks[4], landmarks[8]) < touchRatio * hand;
            float tipFromWrist = Vector2.Distance(landmarks[8], landmarks[0]);
            bool indexOut = tipFromWrist > Vector2.Distance(landmarks[6], landmarks[0]) && tipFromWrist > 0.8f * hand;
            return touching && indexOut;
        }

        /// <summary>No hand in this frame.</summary>
        public void ObserveNoHand(float time)
        {
            if (time - _lastSeen < (Stable == GestureClass.Pinch ? PinchLostSeconds : LostSeconds)) return;
            HandVisible = false;
            Candidate = GestureClass.None;
            _streak = 0;
            if (Stable != GestureClass.None) Enter(GestureClass.None, Vector2.zero, time);
        }

        public void Reset()
        {
            Stable = Candidate = GestureClass.None;
            _streak = 0;
            _hasAnchor = false;
            _pinchMisses = 0;
            _pinchEnded = float.NegativeInfinity;
            Move = Vector2.zero;
            HandVisible = false;
        }

        void Enter(GestureClass gesture, Vector2 pinchPoint, float time)
        {
            if (Stable == GestureClass.Pinch && gesture != GestureClass.Pinch) _pinchEnded = time;
            bool resume = gesture == GestureClass.Pinch && _hasAnchor && time - _pinchEnded <= ReanchorSeconds;
            Stable = gesture;
            _pinchMisses = 0;
            if (gesture == GestureClass.Pinch)
            {
                if (!resume) _anchor = pinchPoint;   // a quick re-pinch keeps the old centre: the walk continues
                _hasAnchor = true;
            }
            else if (gesture == GestureClass.Fist) _hasAnchor = false;   // cleaning: the next pinch starts a new walk
            Move = Vector2.zero;
        }

        void UpdateStick(Vector2 pinchPoint)
        {
            if (Stable != GestureClass.Pinch || !_hasAnchor)
            {
                Move = Vector2.zero;
                return;
            }
            Vector2 offset = (pinchPoint - _anchor) / StickRadius;
            offset.y = -offset.y;                      // image y-down -> stick y-up
            float magnitude = Mathf.Min(offset.magnitude, 1f);
            Move = magnitude <= DeadZone ? Vector2.zero
                : offset.normalized * ((magnitude - DeadZone) / (1f - DeadZone));
        }
    }
}
