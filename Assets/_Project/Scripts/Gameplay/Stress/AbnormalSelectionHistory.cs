using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>Non-serialized recent event history used to soften repetition.</summary>
    public sealed class AbnormalSelectionHistory
    {
        private readonly List<AbnormalEvent> recentEvents = new();

        public AbnormalEvent LastEvent => recentEvents.Count == 0 ? null : recentEvents[0];

        public void Clear() => recentEvents.Clear();

        public void Record(AbnormalEvent abnormalEvent, int window)
        {
            if (abnormalEvent == null)
            {
                return;
            }

            recentEvents.Insert(0, abnormalEvent);
            int keep = Mathf.Max(1, window);
            if (recentEvents.Count > keep)
            {
                recentEvents.RemoveRange(keep, recentEvents.Count - keep);
            }
        }

        public float GetMultiplier(
            AbnormalEvent candidate,
            int window,
            float lastEventMultiplier,
            float recentEventMultiplier,
            float sameFamilyMultiplier)
        {
            if (candidate == null || recentEvents.Count == 0)
            {
                return 1f;
            }

            if (ReferenceEquals(candidate, recentEvents[0]))
            {
                return Mathf.Clamp01(lastEventMultiplier);
            }

            int recentLimit = Mathf.Min(Mathf.Max(1, window), recentEvents.Count);
            for (int index = 1; index < recentLimit; index++)
            {
                if (ReferenceEquals(candidate, recentEvents[index]))
                {
                    return Mathf.Clamp01(recentEventMultiplier);
                }
            }

            AbnormalEvent lastEvent = recentEvents[0];
            if (!string.IsNullOrWhiteSpace(candidate.RepetitionFamily)
                && candidate.RepetitionFamily == lastEvent.RepetitionFamily)
            {
                return Mathf.Clamp01(sameFamilyMultiplier);
            }

            return 1f;
        }
    }
}
