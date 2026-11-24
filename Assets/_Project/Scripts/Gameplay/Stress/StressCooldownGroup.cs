using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    [CreateAssetMenu(fileName = "StressCooldown", menuName = "Night Shift Janitor/Stress/Cooldown Group", order = 1)]
    public sealed class StressCooldownGroup : ScriptableObject
    {
        [SerializeField, Min(0f)] private float cooldownSeconds = 10f;
        [SerializeField] private string saveId;

        public float CooldownSeconds => cooldownSeconds;
        public string SaveId => string.IsNullOrWhiteSpace(saveId) ? name : saveId;

        private void OnValidate()
        {
            cooldownSeconds = Mathf.Max(0f, cooldownSeconds);
        }
    }
}
