using System;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    public enum ShiftPhase { PREPARING, IN_PROGRESS, ENDED }
    public enum SkyPreset  { AFTERNOON, SUNSET, NIGHT }

    /// <summary>Per-frame payload broadcast on OnTimeProgress.</summary>
    public readonly struct TimePayload
    {
        public float      Progress { get; }
        public float      GameHour { get; }
        public ShiftPhase Phase    { get; }

        public bool IsTimeSkip { get; }

        public TimePayload(float progress, float gameHour, ShiftPhase phase, bool isTimeSkip = false)
        {
            Progress = progress;
            GameHour = gameHour;
            Phase    = phase;
            IsTimeSkip = isTimeSkip;
        }
    }

    /// <summary>
    /// Maps a game-world hour to a sky preset.
    /// [Serializable] so it shows as a list entry in the ShiftConfig Inspector.
    /// </summary>
    [Serializable]
    public struct SkyThreshold
    {
        [Tooltip("24-h game hour this preset activates (e.g. 18 = 6 PM).")]
        public float     hour;
        [Tooltip("Sky preset applied when current hour >= this threshold.")]
        public SkyPreset preset;
    }
}
