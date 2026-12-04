using UnityEngine;

namespace NightShiftJanitor.AR.Gestures
{
    /// <summary>
    /// 1€ filter (Casiez, Roussel, Vogel, CHI 2012) for a 2-D point: little jitter when the hand is still, little lag
    /// when it moves fast. Tune with beta = 0 first (lower minCutoff until a still hand stops shaking), then raise beta.
    /// </summary>
    public sealed class OneEuroFilter
    {
        public float MinCutoff = 1f;
        public float Beta = 0.02f;
        public float DerivativeCutoff = 1f;

        Vector2 _value, _derivative;
        float _lastTime;
        bool _hasValue;

        public void Reset() => _hasValue = false;

        public Vector2 Filter(Vector2 value, float time)
        {
            if (!_hasValue || time <= _lastTime)
            {
                if (!_hasValue) { _value = value; _derivative = Vector2.zero; }
                _hasValue = true;
                _lastTime = time;
                return _value;
            }
            float dt = time - _lastTime;
            _lastTime = time;
            _derivative = Vector2.Lerp(_derivative, (value - _value) / dt, Alpha(DerivativeCutoff, dt));
            float cutoff = MinCutoff + Beta * _derivative.magnitude;
            _value = Vector2.Lerp(_value, value, Alpha(cutoff, dt));
            return _value;
        }

        static float Alpha(float cutoff, float dt)
        {
            float tau = 1f / (2f * Mathf.PI * cutoff);
            return 1f / (1f + tau / dt);
        }
    }
}
