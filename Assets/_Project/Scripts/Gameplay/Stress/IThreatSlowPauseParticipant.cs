namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>Opt-in contract for hostile actors that may continue moving during a paused chase.</summary>
    public interface IThreatSlowPauseParticipant
    {
        bool IsThreatActive { get; }
        void SetThreatSlowPaused(bool paused, float motionScale);
    }
}