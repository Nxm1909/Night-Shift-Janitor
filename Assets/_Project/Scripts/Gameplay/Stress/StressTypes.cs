using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public enum StressLevel
    {
        Normal,
        Warning,
        Strong,
        Fainted
    }

    public enum StressEventMode
    {
        OneShot,
        Continuous
    }

    public readonly struct StressRequest
    {
        public StressRequest(StressEventDefinition definition, Object source)
        {
            Definition = definition;
            Source = source;
        }

        public StressEventDefinition Definition { get; }
        public Object Source { get; }
    }

    public readonly struct StressTransition
    {
        public StressTransition(int previous, int current, StressLevel previousLevel, StressLevel currentLevel)
        {
            Previous = previous;
            Current = current;
            PreviousLevel = previousLevel;
            CurrentLevel = currentLevel;
        }

        public int Previous { get; }
        public int Current { get; }
        public int AppliedDelta => Current - Previous;
        public StressLevel PreviousLevel { get; }
        public StressLevel CurrentLevel { get; }
        public bool ValueChanged => Previous != Current;
        public bool LevelChanged => PreviousLevel != CurrentLevel;
    }

    public readonly struct StressChange
    {
        public StressChange(StressTransition transition, StressEventDefinition definition, Object source)
        {
            Transition = transition;
            Definition = definition;
            Source = source;
        }

        public StressTransition Transition { get; }
        public StressEventDefinition Definition { get; }
        public Object Source { get; }
        public int Previous => Transition.Previous;
        public int Current => Transition.Current;
        public int AppliedDelta => Transition.AppliedDelta;
        public StressLevel Level => Transition.CurrentLevel;
    }
}
