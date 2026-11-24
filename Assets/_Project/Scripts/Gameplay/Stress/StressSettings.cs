using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    [CreateAssetMenu(fileName = "StressSettings", menuName = "Night Shift Janitor/Stress/Settings", order = 0)]
    public sealed class StressSettings : ScriptableObject
    {
        [SerializeField, Min(1)] private int maximumStress = 100;
        [SerializeField, Min(0)] private int warningThreshold = 25;
        [SerializeField, Min(0)] private int strongEffectThreshold = 70;

        public int MaximumStress => maximumStress;
        public int WarningThreshold => warningThreshold;
        public int StrongEffectThreshold => strongEffectThreshold;

        public int Clamp(long value)
        {
            return (int)System.Math.Clamp(value, 0L, maximumStress);
        }

        public StressLevel EvaluateLevel(int stress)
        {
            int value = Clamp(stress);

            if (value >= maximumStress)
            {
                return StressLevel.Fainted;
            }

            if (value > strongEffectThreshold)
            {
                return StressLevel.Strong;
            }

            return value >= warningThreshold ? StressLevel.Warning : StressLevel.Normal;
        }

        public bool IsValid(out string error)
        {
            if (maximumStress < 1)
            {
                error = "Maximum stress must be greater than zero.";
                return false;
            }

            if (warningThreshold < 0 || warningThreshold >= maximumStress)
            {
                error = "Warning threshold must be between zero and maximum stress.";
                return false;
            }

            if (strongEffectThreshold < warningThreshold || strongEffectThreshold >= maximumStress)
            {
                error = "Strong-effect threshold must be at least the warning threshold and below maximum stress.";
                return false;
            }

            error = string.Empty;
            return true;
        }

        private void OnValidate()
        {
            maximumStress = Mathf.Max(1, maximumStress);
            warningThreshold = Mathf.Clamp(warningThreshold, 0, maximumStress - 1);
            strongEffectThreshold = Mathf.Clamp(strongEffectThreshold, warningThreshold, maximumStress - 1);
        }
    }
}
