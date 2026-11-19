using UnityEngine;

namespace NightShiftJanitor.AR.Gestures
{
    /// <summary>
    /// Turns per-frame classifier output into game controls without flicker.
    /// - A gesture counts only after <see cref="ConfirmFrames"/> agreeing frames above <see cref="MinConfidence"/>.
    /// - Pinch acts as a virtual joystick: the pinch point when it starts is the stick centre.
    /// - Fist means "clean" (the minigame asks for it to be held about a second).
    /// - A hand missing for <see cref="LostSeconds"/> releases everything.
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

        /// <param name="probabilities">classifier output (GestureClass order)</param>
        /// <param name="pinchPoint">thumb tip / index tip midpoint, normalised by the image's shorter side, y-down</param>
        public void Observe(float[] probabilities, Vector2 pinchPoint, float time)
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
            if (_streak >= ConfirmFrames && Stable != Candidate) Enter(Candidate, pinchPoint);
            UpdateStick(pinchPoint);
        }

        /// <summary>No hand in this frame.</summary>
        public void ObserveNoHand(float time)
        {
            if (time - _lastSeen < LostSeconds) return;
            HandVisible = false;
            Candidate = GestureClass.None;
            _streak = 0;
            if (Stable != GestureClass.None) Enter(GestureClass.None, Vector2.zero);
        }

        public void Reset()
        {
            Stable = Candidate = GestureClass.None;
            _streak = 0;
            _hasAnchor = false;
            Move = Vector2.zero;
            HandVisible = false;
        }

        void Enter(GestureClass gesture, Vector2 pinchPoint)
        {
            Stable = gesture;
            _hasAnchor = gesture == GestureClass.Pinch;
            _anchor = pinchPoint;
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
