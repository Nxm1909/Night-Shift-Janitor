using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Maps each in-game day to its <see cref="ShiftConfig"/> asset.
    /// Add one entry per day in the Inspector; index 0 = Day 1, index 1 = Day 2, etc.
    /// If the requested day exceeds the list, the last entry is used (useful for endless
    /// progression without defining a new asset per day).
    ///
    /// Create via: Night Shift Janitor > TimeShift > Day Config Registry
    /// </summary>
    [CreateAssetMenu(
        fileName = "DayConfigRegistry",
        menuName  = "Night Shift Janitor/TimeShift/Day Config Registry",
        order     = 2)]
    public sealed class DayConfigRegistry : ScriptableObject
    {
        [Tooltip("One ShiftConfig per day. Index 0 = Day 1, Index 1 = Day 2, ...")]
        [SerializeField] private List<ShiftConfig> dayConfigs = new List<ShiftConfig>();

        /// <summary>Total number of configured days.</summary>
        public int MaxDay => dayConfigs != null ? dayConfigs.Count : 0;

        /// <summary>
        /// Returns the <see cref="ShiftConfig"/> for the given day number (1-based).
        /// Clamps to the last entry if day exceeds the list length.
        /// Returns null and logs an error if the list is empty.
        /// </summary>
        public ShiftConfig GetConfig(int day)
        {
            if (dayConfigs == null || dayConfigs.Count == 0)
            {
                Debug.LogError("[DayConfigRegistry] dayConfigs list is empty.", this);
                return null;
            }

            int index = Mathf.Clamp(day - 1, 0, dayConfigs.Count - 1);
            ShiftConfig config = dayConfigs[index];

            if (config == null)
                Debug.LogWarning($"[DayConfigRegistry] No ShiftConfig assigned at index {index} (Day {day}).", this);

            return config;
        }
    }
}
