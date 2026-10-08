using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Single source of truth for all shift timing and sky data.
    /// Create one asset per day/level via:
    ///   Night Shift Janitor > TimeShift > Shift Config
    /// </summary>
    [CreateAssetMenu(
        fileName = "ShiftConfig",
        menuName  = "Night Shift Janitor/TimeShift/Shift Config",
        order     = 0)]
    public sealed class ShiftConfig : ScriptableObject
    {
        [Header("Game-World Time (24-h)")]
        [SerializeField, Range(0f, 23f)] private float startShiftHour = 18f;
        [SerializeField, Range(0f, 23f)] private float endShiftHour   = 23f;

        [Header("Real-Time Duration")]
        [Tooltip("Real seconds the shift lasts. Set to 10 for fast testing, 360 for 6 min.")]
        [SerializeField, Min(1f)] private float shiftDuration = 360f;

        [Header("Sky Configuration")]
        [Tooltip("Sky shown during PREPARING phase (player still inside elevator).")]
        [SerializeField] private SkyPreset preShiftSky = SkyPreset.AFTERNOON;

        [Tooltip("One entry per sky transition, sorted ascending by hour automatically.")]
        [SerializeField] private List<SkyThreshold> skyThresholds = new List<SkyThreshold>
        {
            new SkyThreshold { hour = 18f, preset = SkyPreset.SUNSET  },
            new SkyThreshold { hour = 19f, preset = SkyPreset.NIGHT   }
        };

        public float     StartShiftHour => startShiftHour;
        public float     EndShiftHour   => endShiftHour;
        public float     ShiftDuration  => shiftDuration;
        public SkyPreset PreShiftSky    => preShiftSky;

        /// <summary>Maps normalised progress [0,1] to game-world hour.</summary>
        public float GetGameTimeFromProgress(float progress)
        {
            return startShiftHour + progress * (endShiftHour - startShiftHour);
        }

        /// <summary>
        /// Returns the sky preset for a given hour.
        /// Iterates thresholds highest-first; first match wins.
        /// Falls back to preShiftSky if none match.
        /// </summary>
        public SkyPreset GetSkyPresetForHour(float hour)
        {
            for (int i = skyThresholds.Count - 1; i >= 0; i--)
            {
                if (hour >= skyThresholds[i].hour)
                    return skyThresholds[i].preset;
            }
            return preShiftSky;
        }

        /// <summary>Continuous blend between threshold hours; holds the last preset after its threshold.</summary>
        public void GetSkyBlendForHour(float hour, out SkyPreset from, out SkyPreset to, out float blend)
        {
            from = GetSkyPresetForHour(hour);
            to = from;
            blend = 0f;
            for (int i = 0; i < skyThresholds.Count - 1; i++)
            {
                if (hour >= skyThresholds[i].hour && hour < skyThresholds[i + 1].hour)
                {
                    from = skyThresholds[i].preset;
                    to = skyThresholds[i + 1].preset;
                    blend = Mathf.InverseLerp(skyThresholds[i].hour, skyThresholds[i + 1].hour, hour);
                    return;
                }
            }
        }

        private void OnValidate()
        {
            if (endShiftHour <= startShiftHour)
                endShiftHour = startShiftHour + 1f;

            skyThresholds.Sort((a, b) => a.hour.CompareTo(b.hour));
        }
    }
}
