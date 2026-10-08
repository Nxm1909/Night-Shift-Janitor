using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    [CreateAssetMenu(fileName = "StressEvent", menuName = "Night Shift Janitor/Stress/Event Definition", order = 2)]
    public sealed class StressEventDefinition : ScriptableObject
    {
        [Tooltip("Positive values add stress; negative values reduce it.")]
        [SerializeField] private int stressDelta = 1;

        [SerializeField] private StressEventMode mode = StressEventMode.OneShot;

        [Tooltip("Continuous events wait this long before their first stress tick.")]
        [SerializeField, Min(0f)] private float activationDelay;

        [Tooltip("Additional seconds a continuous event waits after activation before its first stress tick.")]
        [SerializeField, Min(0f)] private float initialTickDelay;

        [Tooltip("Seconds between ticks for a continuous event.")]
        [SerializeField, Min(0.05f)] private float tickInterval = 2f;

        [Tooltip("Events sharing this asset also share one cooldown. Leave empty for no cooldown.")]
        [SerializeField] private StressCooldownGroup cooldownGroup;

        public int StressDelta => stressDelta;
        public StressEventMode Mode => mode;
        public float ActivationDelay => activationDelay;
        public float InitialTickDelay => initialTickDelay;
        public float TickInterval => tickInterval;
        public StressCooldownGroup CooldownGroup => cooldownGroup;

        public bool IsValid(out string error)
        {
            if (stressDelta == 0)
            {
                error = $"'{name}' has a stress delta of zero.";
                return false;
            }

            if (mode == StressEventMode.Continuous && tickInterval <= 0f)
            {
                error = $"'{name}' must have a positive tick interval.";
                return false;
            }

            error = string.Empty;
            return true;
        }

        private void OnValidate()
        {
            activationDelay = Mathf.Max(0f, activationDelay);
            initialTickDelay = Mathf.Max(0f, initialTickDelay);
            tickInterval = Mathf.Max(0.05f, tickInterval);
        }
    }
}
