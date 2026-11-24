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

    public enum StressApplyStatus
    {
        NotReady,
        Disabled,
        InvalidDefinition,
        CooldownActive,
        NoChange,
        Applied
    }

    public enum StressEmitterPhase
    {
        Idle,
        ActivationDelay,
        InitialTickDelay,
        Ticking
    }

    public readonly struct StressApplyResult
    {
        public StressApplyResult(
            StressApplyStatus status,
            StressEventDefinition definition,
            Object source,
            int previous,
            int current,
            StressLevel previousLevel,
            StressLevel currentLevel,
            int requestedDelta,
            StressCooldownGroup cooldownGroup,
            float cooldownRemaining)
        {
            Status = status;
            Definition = definition;
            Source = source;
            Previous = previous;
            Current = current;
            PreviousLevel = previousLevel;
            CurrentLevel = currentLevel;
            RequestedDelta = requestedDelta;
            CooldownGroup = cooldownGroup;
            CooldownRemaining = cooldownRemaining;
        }

        public StressApplyStatus Status { get; }
        public StressEventDefinition Definition { get; }
        public Object Source { get; }
        public int Previous { get; }
        public int Current { get; }
        public int RequestedDelta { get; }
        public int AppliedDelta => Current - Previous;
        public StressLevel PreviousLevel { get; }
        public StressLevel CurrentLevel { get; }
        public StressCooldownGroup CooldownGroup { get; }
        public float CooldownRemaining { get; }
        public bool ValueChanged => Previous != Current;
        public bool IsApplied => Status == StressApplyStatus.Applied;

        public override string ToString()
        {
            return $"{Status}: {Previous}->{Current} (requested {RequestedDelta}, applied {AppliedDelta})";
        }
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
