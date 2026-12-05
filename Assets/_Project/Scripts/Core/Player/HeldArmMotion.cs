using UnityEngine;

namespace NightShiftJanitor.Core
{
    /// <summary>
    /// Limits for the lag of held items and arms. A hard clamp makes the motion stick at the limit and then snap loose;
    /// this stays linear for small values and eases into the limit with no kink.
    /// </summary>
    public static class SwayMath
    {
        /// <param name="knee">Fraction of the limit that stays exactly linear.</param>
        public static float SoftLimit(float value, float limit, float knee = 0.6f)
        {
            if (limit <= 0f) return 0f;
            float start = limit * Mathf.Clamp01(knee);
            float size = Mathf.Abs(value);
            if (size <= start) return value;
            float room = limit - start;
            if (room <= 1e-5f) return Mathf.Sign(value) * limit;
            return Mathf.Sign(value) * (start + room * (float)System.Math.Tanh((size - start) / room));
        }

        /// <summary><paramref name="rotation"/> pulled toward <paramref name="axis"/> so it stays within a soft angle limit.</summary>
        public static Quaternion SoftLimitAround(Quaternion axis, Quaternion rotation, float limit, float knee = 0.6f)
        {
            float angle = Quaternion.Angle(axis, rotation);
            if (angle < 1e-3f) return rotation;
            return Quaternion.SlerpUnclamped(axis, rotation, SoftLimit(angle, limit, knee) / angle);
        }
    }

    /// <summary>
    /// A script that poses the right arm itself (the hand-sigil drawing hand) sets this weight; the held-item arm aim and
    /// sway fade out by it, so the two never fight over the same bones.
    /// </summary>
    public static class ArmPoseOverride
    {
        public static float RightArmWeight { get; set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => RightArmWeight = 0f;
    }
}
