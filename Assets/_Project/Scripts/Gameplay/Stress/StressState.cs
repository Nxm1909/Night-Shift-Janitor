using System;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class StressState
    {
        private readonly StressSettings _settings;

        public StressState(StressSettings settings, int initialStress = 0)
        {
            _settings = settings != null ? settings : throw new ArgumentNullException(nameof(settings));
            Value = _settings.Clamp(initialStress);
            Level = _settings.EvaluateLevel(Value);
        }

        public int Value { get; private set; }
        public StressLevel Level { get; private set; }

        public StressTransition Add(int delta)
        {
            return Set((long)Value + delta);
        }

        public StressTransition Set(long value)
        {
            int previous = Value;
            StressLevel previousLevel = Level;

            Value = _settings.Clamp(value);
            Level = _settings.EvaluateLevel(Value);

            return new StressTransition(previous, Value, previousLevel, Level);
        }
    }
}
