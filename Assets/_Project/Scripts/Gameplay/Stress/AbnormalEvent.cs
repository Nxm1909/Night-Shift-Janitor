using UnityEngine;
using UnityEngine.Events;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;

namespace NightShiftJanitor.Gameplay.Stress
{
    public enum AbnormalTriggerMode
    {
        Immediate,
        RandomPool
    }

    /// <summary>
    /// Scene-authored conditions and lifecycle for one Director-managed abnormal.
    /// Runtime activation counters and deadlines are intentionally not serialized.
    /// </summary>
    public sealed class AbnormalEvent : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private StressEmitter stressEmitter;
        [SerializeField] private MonoBehaviour presentationBehaviour;
        [SerializeField] private UnityEvent onActivated = new();
        [SerializeField] private UnityEvent onDeactivated = new();

        [Header("Position Condition")]
        [SerializeField] private bool requirePosition = true;
        [SerializeField] private Transform activationAnchor;
        [SerializeField, Min(0f)] private float activationRadius = 2f;

        [Header("Mission Condition")]
        [SerializeField] private bool requireMissionProgress;
        [SerializeField] private ObjectiveId requiredObjectiveId = ObjectiveId.None;
        [SerializeField, Min(0f)] private float minimumMissionProgress = 1f;

        [Header("Time Condition")]
        [SerializeField] private bool requireTimeWindow;
        [SerializeField, Range(0f, 24f)] private float earliestGameHour = 19f;
        [SerializeField, Range(0f, 24f)] private float latestGameHour = 23f;

        [Header("Stress Condition")]
        [SerializeField] private bool requireStressRange;
        [SerializeField, Min(0)] private int minimumStress;
        [SerializeField, Min(0)] private int maximumStress = 100;

        [Header("Scheduling")]
        [SerializeField] private AbnormalTriggerMode triggerMode = AbnormalTriggerMode.RandomPool;
        [SerializeField, Min(0f)] private float selectionWeight = 1f;
        [SerializeField, Min(0.01f)] private float activeDuration = 1f;
        [SerializeField, Min(0f)] private float localCooldown;
        [SerializeField, Min(0)] private int maxActivationsPerShift;

        private ITriggerEventAnimation _presentation;
        private bool _isActive;
        private float _activeUntil;
        private float _cooldownUntil;
        private int _activationCount;
        private bool _configurationErrorReported;

        public bool IsActive => _isActive;
        public bool HasExpired => _isActive && Time.time >= _activeUntil;
        public float CooldownRemaining => Mathf.Max(0f, _cooldownUntil - Time.time);
        public int ActivationCount => _activationCount;
        public AbnormalTriggerMode TriggerMode => triggerMode;
        public float SelectionWeight => selectionWeight;

        private void Awake()
        {
            ResolvePresentation();
        }

        private void OnDisable()
        {
            Stop();
        }

        /// <summary>
        /// All enabled conditions must pass. The Director calls this only while the shift is running.
        /// </summary>
        public bool AreConditionsMet(Vector3 playerPosition, MissionSystem missionSystem, float gameHour, int currentStress)
        {
            if (requirePosition)
            {
                if (activationAnchor == null)
                {
                    ReportConfigurationError("Position condition is enabled but Activation Anchor is not assigned.");
                    return false;
                }

                float radius = Mathf.Max(0f, activationRadius);
                if ((playerPosition - activationAnchor.position).sqrMagnitude > radius * radius)
                {
                    return false;
                }
            }

            if (requireMissionProgress)
            {
                if (missionSystem == null || requiredObjectiveId == ObjectiveId.None)
                {
                    ReportConfigurationError("Mission condition requires a MissionSystem and a non-None Objective Id.");
                    return false;
                }

                bool hasProgress = false;
                foreach (MissionObjectiveState state in missionSystem.ObjectiveStates)
                {
                    if (state?.Defintion == null || state.Defintion.ObjectiveId != requiredObjectiveId)
                    {
                        continue;
                    }

                    hasProgress = state.CurrentProgress >= minimumMissionProgress;
                    break;
                }

                if (!hasProgress)
                {
                    return false;
                }
            }

            if (requireTimeWindow && !IsWithinTimeWindow(gameHour))
            {
                return false;
            }

            if (requireStressRange && (currentStress < minimumStress || currentStress > maximumStress))
            {
                return false;
            }

            return true;
        }

        public bool CanActivate()
        {
            if (!isActiveAndEnabled || _isActive || CooldownRemaining > 0f)
            {
                return false;
            }

            if (maxActivationsPerShift > 0 && _activationCount >= maxActivationsPerShift)
            {
                return false;
            }

            if (!ResolvePresentation())
            {
                return false;
            }

            bool hasActivationAction = _presentation != null
                || stressEmitter != null
                || (onActivated != null && onActivated.GetPersistentEventCount() > 0);
            if (!hasActivationAction)
            {
                ReportConfigurationError("Event has no presentation, StressEmitter, or persistent activation callback.");
                return false;
            }

            if (stressEmitter != null)
            {
                if (!stressEmitter.isActiveAndEnabled
                    || stressEmitter.StressSystem == null
                    || !stressEmitter.StressSystem.isActiveAndEnabled
                    || !stressEmitter.StressSystem.IsReady)
                {
                    ReportConfigurationError("Assigned StressEmitter and its StressSystem must be active and ready.");
                    return false;
                }

                if (stressEmitter.Definition == null)
                {
                    ReportConfigurationError("Assigned StressEmitter requires an event definition.");
                    return false;
                }

                if (!stressEmitter.Definition.IsValid(out string error))
                {
                    ReportConfigurationError(error);
                    return false;
                }

                StressCooldownGroup cooldownGroup = stressEmitter.Definition.CooldownGroup;
                if (stressEmitter.StressSystem.GetCooldownRemaining(cooldownGroup) > 0f)
                {
                    return false;
                }
            }

            return true;
        }

        internal void ValidateForDirector()
        {
            ResolvePresentation();

            if (requirePosition && activationAnchor == null)
            {
                ReportConfigurationError("Position condition is enabled but Activation Anchor is not assigned.");
            }

            if (requireMissionProgress && requiredObjectiveId == ObjectiveId.None)
            {
                ReportConfigurationError("Mission condition is enabled but Objective Id is None.");
            }

            bool hasActivationAction = _presentation != null
                || stressEmitter != null
                || (onActivated != null && onActivated.GetPersistentEventCount() > 0);
            if (!hasActivationAction)
            {
                ReportConfigurationError("Event has no presentation, StressEmitter, or persistent activation callback.");
            }
        }

        public bool TryActivate(PlayerController player)
        {
            if (requirePosition && player == null)
            {
                ReportConfigurationError("Position-based activation requires a PlayerController.");
                return false;
            }

            if (!CanActivate())
            {
                return false;
            }

            _isActive = true;
            _activeUntil = Time.time + Mathf.Max(0.01f, activeDuration);
            _activationCount++;

            _presentation?.Play();
            onActivated?.Invoke();
            stressEmitter?.Trigger();
            return true;
        }

        public void Stop()
        {
            if (!_isActive)
            {
                return;
            }

            _isActive = false;
            stressEmitter?.EndContinuous();
            _presentation?.ResetToInitialState();
            onDeactivated?.Invoke();
            _cooldownUntil = Time.time + Mathf.Max(0f, localCooldown);
        }

        private bool IsWithinTimeWindow(float gameHour)
        {
            if (earliestGameHour <= latestGameHour)
            {
                return gameHour >= earliestGameHour && gameHour <= latestGameHour;
            }

            return gameHour >= earliestGameHour || gameHour <= latestGameHour;
        }

        private bool ResolvePresentation()
        {
            if (_presentation != null)
            {
                return true;
            }

            if (presentationBehaviour != null)
            {
                _presentation = presentationBehaviour as ITriggerEventAnimation;
                if (_presentation == null)
                {
                    ReportConfigurationError("Presentation Behaviour must implement ITriggerEventAnimation.");
                    return false;
                }

                return true;
            }

            foreach (MonoBehaviour candidate in GetComponents<MonoBehaviour>())
            {
                if (candidate is ITriggerEventAnimation animation)
                {
                    presentationBehaviour = candidate;
                    _presentation = animation;
                    return true;
                }
            }

            return presentationBehaviour == null;
        }

        private void ReportConfigurationError(string message)
        {
            if (_configurationErrorReported)
            {
                return;
            }

            _configurationErrorReported = true;
            Debug.LogError($"[{nameof(AbnormalEvent)}] '{name}': {message}", this);
        }

        private void OnValidate()
        {
            activationRadius = Mathf.Max(0f, activationRadius);
            minimumMissionProgress = Mathf.Max(0f, minimumMissionProgress);
            earliestGameHour = Mathf.Clamp(earliestGameHour, 0f, 24f);
            latestGameHour = Mathf.Clamp(latestGameHour, 0f, 24f);
            minimumStress = Mathf.Max(0, minimumStress);
            maximumStress = Mathf.Max(minimumStress, maximumStress);
            selectionWeight = Mathf.Max(0f, selectionWeight);
            activeDuration = Mathf.Max(0.01f, activeDuration);
            localCooldown = Mathf.Max(0f, localCooldown);
            maxActivationsPerShift = Mathf.Max(0, maxActivationsPerShift);
        }

        private void OnDrawGizmosSelected()
        {
            if (!requirePosition || activationAnchor == null)
            {
                return;
            }

            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(activationAnchor.position, activationRadius);
        }
    }
}
