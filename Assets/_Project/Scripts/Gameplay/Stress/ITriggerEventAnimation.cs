namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Visual response for a stress trigger. The trigger owns neither movement nor reset state.
    /// </summary>
    public interface ITriggerEventAnimation
    {
        void Play();
        void ResetToInitialState();
        bool CanResetNow();
        bool IsResetComplete { get; }
    }
}
