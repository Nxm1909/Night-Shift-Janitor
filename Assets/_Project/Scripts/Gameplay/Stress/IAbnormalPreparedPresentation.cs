using System;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>Optional prepare/execute transaction for a Director presentation.</summary>
    public interface IAbnormalPreparedPresentation
    {
        bool HasCandidates(in AbnormalContext context);
        bool TryPrepare(in AbnormalContext context, Random random);
        bool TryPlayPrepared();
        void ClearPreparedState();
        bool IsResetComplete { get; }
        void SetPaused(bool paused);
    }
}
