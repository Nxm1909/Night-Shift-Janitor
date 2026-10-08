using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Pure C# real-time clock. No MonoBehaviour.
    /// Owned and ticked by ShiftTimeManager.Update() via UpdateTime(deltaTime).
    /// </summary>
    public sealed class GameClock
    {
        private float _elapsed;
        private float _duration;
        private bool  _running;

        public GameClock(float duration)
        {
            _duration = Mathf.Max(1f, duration);
        }

        public bool  IsRunning => _running;
        public float Elapsed   => _elapsed;
        public float Duration => _duration;

        public void Restore(float elapsed, bool running)
        {
            _elapsed = Mathf.Clamp(elapsed, 0f, _duration);
            _running = running;
        }

        /// <summary>Reset to zero and begin counting.</summary>
        public void Start()
        {
            _elapsed = 0f;
            _running = true;
        }

        /// <summary>Pause without resetting.</summary>
        public void Stop()
        {
            _running = false;
        }

        /// <summary>Reset and stop.</summary>
        public void Reset()
        {
            _elapsed = 0f;
            _running = false;
        }

        /// <summary>Advance by deltaTime. Call from MonoBehaviour.Update().</summary>
        public void UpdateTime(float deltaTime)
        {
            if (!_running) return;
            _elapsed = Mathf.Min(_elapsed + deltaTime, _duration);
        }

        /// <summary>Jump to a normalised position [0,1] without stopping the clock.</summary>
        public void Seek(float normalizedTime)
        {
            _elapsed = Mathf.Clamp01(normalizedTime) * _duration;
        }

        /// <summary>Normalised progress [0, 1].</summary>
        public float GetNormalizedTime()
        {
            return _elapsed / _duration;
        }

        /// <summary>True when elapsed >= duration.</summary>
        public bool IsFinished()
        {
            return _elapsed >= _duration;
        }
    }
}
