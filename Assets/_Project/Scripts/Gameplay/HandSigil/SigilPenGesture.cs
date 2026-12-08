using UnityEngine;

namespace NightShiftJanitor.Gameplay.HandSigil
{
    public enum PenPhase { Idle, Arming, Ready, Drawing }

    /// <summary>
    /// The webcam pen of the hand sigil, with a confirmation before every stroke:
    /// 1. Idle: nothing draws, whatever the hand does.
    /// 2. Arming: the index finger is raised (index straight, at least two of the other fingers curled, thumb away from
    ///    the index tip). Held for <see cref="ArmSeconds"/> it becomes Ready.
    /// 3. Ready: pinching thumb and index tips (<see cref="PinchEnter"/>, <see cref="EnterFrames"/> analysed frames in
    ///    a row) starts the stroke.
    /// 4. Drawing: ink is kept only while the tips are firmly together (<see cref="Firm"/>). Opening them ends the stroke
    ///    at once: a gap of <see cref="PinchExit"/>, or a loose (not firm) pinch for <see cref="LooseSeconds"/>. Points
    ///    taken while the fingers were already opening are dropped by the caller (they are never <see cref="Firm"/>),
    ///    so lifting the pen leaves no tail. After a stroke the pen is Idle again and needs a new confirmation.
    /// Fed once per analysed camera frame with raw (unsmoothed) landmarks, so timing does not lag behind the filter.
    /// Plain C# so it can be unit tested.
    /// </summary>
    public sealed class SigilPenGesture
    {
        public enum Change { None, StrokeStarted, StrokeEnded }

        public float ArmSeconds = 0.35f;
        /// <summary>Thumb tip to index tip gap, as a fraction of the wrist to middle-knuckle length, that starts a stroke.</summary>
        public float PinchEnter = 0.3f;
        /// <summary>Ink is kept only while the gap is at most this.</summary>
        public float PinchFirm = 0.4f;
        /// <summary>A gap this wide ends the stroke immediately.</summary>
        public float PinchExit = 0.52f;
        public int EnterFrames = 2;
        public float LooseSeconds = 0.2f;
        /// <summary>A hand missing this long ends the stroke / drops the confirmation.</summary>
        public float LostSeconds = 0.3f;
        /// <summary>Frames that contradict the current phase before it is given up (landmark noise).</summary>
        public int ToleranceFrames = 3;

        public PenPhase Phase { get; private set; } = PenPhase.Idle;
        /// <summary>Thumb–index gap of the last analysed frame (hand-size units).</summary>
        public float PinchRatio { get; private set; } = 1f;
        public bool Pointing { get; private set; }
        /// <summary>The index finger is straight in the last analysed frame (such a hand is never a fist).</summary>
        public bool IndexOut { get; private set; }
        /// <summary>True while drawing with the tips firmly together: ink taken now is kept.</summary>
        public bool Firm => Phase == PenPhase.Drawing && PinchRatio <= PinchFirm;

        readonly Vector2[] _points = new Vector2[21];
        float _armStart, _lastSeen = float.NegativeInfinity, _looseSince = -1f;
        int _enterStreak, _misses;

        /// <summary>0..1 progress of the confirmation (1 once Ready or Drawing).</summary>
        public float ArmProgress(float now) => Phase == PenPhase.Arming ? Mathf.Clamp01((now - _armStart) / ArmSeconds)
            : Phase == PenPhase.Idle ? 0f : 1f;

        public void Reset()
        {
            Phase = PenPhase.Idle;
            PinchRatio = 1f;
            Pointing = IndexOut = false;
            _enterStreak = _misses = 0;
            _looseSince = -1f;
            _lastSeen = float.NegativeInfinity;
        }

        /// <param name="landmarks">21 landmarks of one analysed frame, normalised per axis (0..1).</param>
        /// <param name="aspect">Frame width / height, to measure distances in square units.</param>
        public Change Observe(Vector2[] landmarks, float aspect, float time)
        {
            if (landmarks == null || landmarks.Length < 21) return ObserveNoHand(time);
            for (int i = 0; i < 21; i++) _points[i] = new Vector2(landmarks[i].x * aspect, landmarks[i].y);
            float hand = Vector2.Distance(_points[0], _points[9]);
            if (hand < 1e-4f) return ObserveNoHand(time);
            _lastSeen = time;
            PinchRatio = Vector2.Distance(_points[4], _points[8]) / hand;
            bool indexOut = IndexOut = Extended(_points, 8, 6, 5);
            int othersCurled = (Curled(_points, 12, 10) ? 1 : 0) + (Curled(_points, 16, 14) ? 1 : 0) + (Curled(_points, 20, 18) ? 1 : 0);
            Pointing = indexOut && othersCurled >= 2 && PinchRatio >= PinchExit;

            switch (Phase)
            {
                case PenPhase.Idle:
                    if (Pointing) StartArming(time);
                    return Change.None;

                case PenPhase.Arming:
                    if (Pointing)
                    {
                        _misses = 0;
                        if (time - _armStart >= ArmSeconds) Enter(PenPhase.Ready);
                    }
                    else if (++_misses >= 2) Enter(PenPhase.Idle);   // a pinch before the confirmation does nothing
                    return Change.None;

                case PenPhase.Ready:
                    if (PinchRatio <= PinchEnter)
                    {
                        if (++_enterStreak >= EnterFrames)
                        {
                            Enter(PenPhase.Drawing);
                            return Change.StrokeStarted;
                        }
                        return Change.None;
                    }
                    _enterStreak = 0;
                    // Ready lasts while the index stays up; a dropped index or an open hand gives it up.
                    bool stillPointing = indexOut && othersCurled >= 1;
                    if (stillPointing || PinchRatio < PinchExit) _misses = 0;
                    else if (++_misses >= ToleranceFrames) Enter(PenPhase.Idle);
                    return Change.None;

                case PenPhase.Drawing:
                    if (PinchRatio >= PinchExit) return EndStroke();
                    if (PinchRatio <= PinchFirm)
                    {
                        _looseSince = -1f;
                        return Change.None;
                    }
                    if (_looseSince < 0f) _looseSince = time;
                    return time - _looseSince >= LooseSeconds ? EndStroke() : Change.None;
            }
            return Change.None;
        }

        /// <summary>An analysed frame (or a moment) with no hand.</summary>
        public Change ObserveNoHand(float time)
        {
            Pointing = IndexOut = false;
            if (time - _lastSeen < LostSeconds) return Change.None;
            if (Phase == PenPhase.Drawing) return EndStroke();
            if (Phase != PenPhase.Idle) Enter(PenPhase.Idle);
            return Change.None;
        }

        /// <summary>Ends a stroke for another reason (a fist: the submit gesture).</summary>
        public Change Cancel()
        {
            if (Phase == PenPhase.Drawing) return EndStroke();
            if (Phase != PenPhase.Idle) Enter(PenPhase.Idle);
            return Change.None;
        }

        Change EndStroke()
        {
            Enter(PenPhase.Idle);
            return Change.StrokeEnded;
        }

        void StartArming(float time)
        {
            Enter(PenPhase.Arming);
            _armStart = time;
        }

        void Enter(PenPhase phase)
        {
            Phase = phase;
            _enterStreak = _misses = 0;
            _looseSince = -1f;
        }

        /// <summary>Finger straight and reaching out: tip clearly farther from the wrist than its middle joint, and the
        /// tip segment roughly in line with the base segment.</summary>
        static bool Extended(Vector2[] p, int tip, int pip, int mcp)
        {
            float toTip = Vector2.Distance(p[tip], p[0]), toPip = Vector2.Distance(p[pip], p[0]);
            Vector2 a = p[pip] - p[mcp], b = p[tip] - p[pip];
            if (a.sqrMagnitude < 1e-10f || b.sqrMagnitude < 1e-10f) return false;
            return toTip > toPip * 1.1f && Vector2.Dot(a.normalized, b.normalized) > 0.5f;
        }

        /// <summary>Finger folded: its tip no farther from the wrist than its middle joint.</summary>
        static bool Curled(Vector2[] p, int tip, int pip) =>
            Vector2.Distance(p[tip], p[0]) < Vector2.Distance(p[pip], p[0]) * 1.02f;
    }
}
