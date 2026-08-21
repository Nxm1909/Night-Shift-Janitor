using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    [CreateAssetMenu(fileName = "StressCooldown", menuName = "Night Shift Janitor/Stress/Cooldown Group", order = 1)]
    public sealed class StressCooldownGroup : ScriptableObject
    {
        [SerializeField, Min(0f)] private float cooldownSeconds = 10f;

        public float CooldownSeconds => cooldownSeconds;

        private void OnValidate()
        {
            cooldownSeconds = Mathf.Max(0f, cooldownSeconds);
        }
    }
}
