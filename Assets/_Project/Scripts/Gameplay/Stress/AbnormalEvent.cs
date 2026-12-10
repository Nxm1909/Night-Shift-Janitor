using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Save;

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

        [Header("Event SFX")]
        [SerializeField] private AudioSource eventAudioSource;
        [SerializeField] private AudioClip activationSfx;
        [SerializeField, Range(0f, 1f)] private float sfxVolume = 1f;
        [SerializeField] private bool loopSfxWhileActive;
        [SerializeField, Min(0f)] private float sfxFadeOutSeconds = 0.25f;

        [Header("Position Condition")]
        [SerializeField] private bool requirePosition = true;
        [SerializeField] private Transform activationAnchor;
        [SerializeField, Min(0f)] private float activationRadius = 2f;

        [Header("Mission Condition")]
        [SerializeField] private bool requireMissionProgress;
        [SerializeField] private ObjectiveId requiredObjectiveId = ObjectiveId.None;
        [SerializeField, Min(0f)] private float minimumMissionProgress = 1f;
        [SerializeField] private bool requireAllMissionObjectivesCompleted;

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
        [SerializeField] private ObjectiveId preferredObjectiveId = ObjectiveId.None;
        [SerializeField, Min(1f)] private float preferredObjectiveMultiplier = 1.25f;
        [SerializeField] private string repetitionFamily;

        private ITriggerEventAnimation _presentation;
        private bool _isActive;
        private float _activeUntil;
        private float _cooldownUntil;
        private int _activationCount;
        private bool _configurationErrorReported;
        private bool _audioConfigurationErrorReported;
        private bool _hasAudioSourceState;
        private float _audioSourceBaseVolume;
        private AudioClip _audioSourceBaseClip;
        private bool _audioSourceBaseLoop;
        private Coroutine _sfxFadeRoutine;
        private IAbnormalPreparedPresentation _preparedPresentation;

        public bool IsActive => _isActive;
        public MonoBehaviour Presentation => presentationBehaviour;
        public bool RequiresAllMissionObjectivesCompleted => requireAllMissionObjectivesCompleted;
        public bool IsResetComplete => !_isActive
            && (_preparedPresentation == null || _preparedPresentation.IsResetComplete);
        public bool HasExpired
        {
            get
            {
                if (!_isActive)
                {
                    return false;
                }

                // Keep visibility state current during the minimum active duration too.
                bool canReset = _presentation == null || _presentation.CanResetNow();
                return Time.time >= _activeUntil && canReset;
            }
        }
        public float CooldownRemaining => Mathf.Max(0f, _cooldownUntil - Time.time);
        public int ActivationCount => _activationCount;
        public bool IsStableForSave => !_isActive && IsResetComplete && _sfxFadeRoutine == null;
        public AbnormalTriggerMode TriggerMode => triggerMode;
        public float SelectionWeight => selectionWeight;
        public ObjectiveId PreferredObjectiveId => preferredObjectiveId;
        public float PreferredObjectiveMultiplier => preferredObjectiveMultiplier;
        public string RepetitionFamily => repetitionFamily;
        public string StableSaveId => "ab:" + PersistentWorldObject.EnsureIdentity(gameObject).StableId;

        public void CaptureSaveData(AbnormalEventSaveData data)
        {
            data.eventId = StableSaveId;
            data.activationCount = _activationCount;
            data.cooldownRemainingSeconds = CooldownRemaining;
        }

        public bool CanRestoreSaveData(AbnormalEventSaveData data)
        {
            return data != null && data.eventId == StableSaveId && data.activationCount >= 0
                && IsFinite(data.cooldownRemainingSeconds) && data.cooldownRemainingSeconds >= 0f;
        }

        public void RestoreSaveData(AbnormalEventSaveData data)
        {
            _isActive = false;
            _activationCount = data.activationCount;
            _cooldownUntil = Time.time + data.cooldownRemainingSeconds;
        }

        public void SetGameplayPaused(bool paused)
        {
            ResolvePreparedPresentation().SetPaused(paused);
        }

        public bool PrefersActiveObjective(IReadOnlyList<MissionObjectiveState> objectiveStates)
        {
            if (preferredObjectiveId == ObjectiveId.None || objectiveStates == null)
            {
                return false;
            }

            foreach (MissionObjectiveState state in objectiveStates)
            {
                if (state?.Defintion != null
                    && state.Defintion.ObjectiveId == preferredObjectiveId
                    && !state.IsCompleted)
                {
                    return true;
                }
            }

            return false;
        }

        public bool IsWithinActivationRadius(Vector3 position)
        {
            if (!requirePosition || activationAnchor == null)
            {
                return !requirePosition;
            }

            float radius = Mathf.Max(0f, activationRadius);
            return (position - activationAnchor.position).sqrMagnitude <= radius * radius;
        }

        private void Awake()
        {
            ResolvePresentation();
            if (eventAudioSource == null)
            {
                eventAudioSource = GetComponent<AudioSource>();
            }

        }

        private void OnDisable()
        {
            Stop();
            StopEventSfxImmediately();
        }

        /// <summary>
        /// All enabled conditions must pass. The Director calls this only while the shift is running.
        /// </summary>
        public bool AreConditionsMet(
            Vector3 playerPosition,
            MissionSystem missionSystem,
            float gameHour,
            int currentStress,
            bool ignoreTimeAndStress = false)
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

            if (requireAllMissionObjectivesCompleted
                && (missionSystem == null || !missionSystem.AreAllObjectivesCompleted))
            {
                return false;
            }

            if (!ignoreTimeAndStress && requireTimeWindow && !IsWithinTimeWindow(gameHour))
            {
                return false;
            }

            if (!ignoreTimeAndStress && requireStressRange && (currentStress < minimumStress || currentStress > maximumStress))
            {
                return false;
            }

            return true;
        }

        public bool CanActivate()
        {
            if (!isActiveAndEnabled || _isActive || !IsResetComplete || CooldownRemaining > 0f)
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
            return TryActivateInternal(player, default, new System.Random(), false);
        }

        public bool TryActivate(
            PlayerController player,
            in AbnormalContext context,
            System.Random random)
        {
            return TryActivateInternal(player, context, random, true);
        }

        private bool TryActivateInternal(
            PlayerController player,
            in AbnormalContext context,
            System.Random random,
            bool preparePresentation)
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

            IAbnormalPreparedPresentation prepared = null;
            if (preparePresentation)
            {
                prepared = ResolvePreparedPresentation();
                if (!prepared.HasCandidates(context)
                    || !prepared.TryPrepare(context, random ?? new System.Random())
                    || !prepared.TryPlayPrepared())
                {
                    prepared.ClearPreparedState();
                    return false;
                }
            }

            _isActive = true;
            _activeUntil = Time.time + Mathf.Max(0.01f, activeDuration);
            _activationCount++;

            if (!preparePresentation)
            {
                _presentation?.Play();
            }

            onActivated?.Invoke();
            PlayActivationSfx();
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
            ResolvePreparedPresentation().ClearPreparedState();
            FadeOutActivationSfx();
            _cooldownUntil = Time.time + Mathf.Max(0f, localCooldown);
        }

        private IAbnormalPreparedPresentation ResolvePreparedPresentation()
        {
            if (_preparedPresentation != null)
            {
                return _preparedPresentation;
            }

            _preparedPresentation = _presentation as IAbnormalPreparedPresentation
                ?? new LegacyPreparedPresentation(_presentation);
            return _preparedPresentation;
        }

        private sealed class LegacyPreparedPresentation : IAbnormalPreparedPresentation
        {
            private readonly ITriggerEventAnimation presentation;

            public LegacyPreparedPresentation(ITriggerEventAnimation presentation)
            {
                this.presentation = presentation;
            }

            public bool HasCandidates(in AbnormalContext context) => presentation != null;

            public bool TryPrepare(in AbnormalContext context, System.Random random) => presentation != null;

            public bool TryPlayPrepared()
            {
                if (presentation == null)
                {
                    return false;
                }

                presentation.Play();
                return true;
            }

            public void ClearPreparedState() { }

            public bool IsResetComplete => presentation == null || presentation.IsResetComplete;

            public void SetPaused(bool paused) { }
        }

        private void PlayActivationSfx()
        {
            if (activationSfx == null)
            {
                return;
            }

            if (eventAudioSource == null)
            {
                if (!_audioConfigurationErrorReported)
                {
                    _audioConfigurationErrorReported = true;
                    Debug.LogError($"[{nameof(AbnormalEvent)}] '{name}' has an Activation SFX but no AudioSource.", this);
                }

                return;
            }

            StopEventSfxImmediately();
            _audioSourceBaseVolume = eventAudioSource.volume;
            _audioSourceBaseClip = eventAudioSource.clip;
            _audioSourceBaseLoop = eventAudioSource.loop;
            _hasAudioSourceState = true;

            eventAudioSource.clip = activationSfx;
            eventAudioSource.loop = loopSfxWhileActive;
            eventAudioSource.volume = _audioSourceBaseVolume * Mathf.Clamp01(sfxVolume);
            eventAudioSource.Play();
        }

        private void FadeOutActivationSfx()
        {
            if (!_hasAudioSourceState || eventAudioSource == null)
            {
                return;
            }

            if (!isActiveAndEnabled || sfxFadeOutSeconds <= 0f || !eventAudioSource.isPlaying)
            {
                StopEventSfxImmediately();
                return;
            }

            if (_sfxFadeRoutine != null)
            {
                StopCoroutine(_sfxFadeRoutine);
            }

            _sfxFadeRoutine = StartCoroutine(FadeOutActivationSfxRoutine(sfxFadeOutSeconds));
        }

        private IEnumerator FadeOutActivationSfxRoutine(float duration)
        {
            float initialVolume = eventAudioSource.volume;
            float elapsed = 0f;
            while (elapsed < duration && eventAudioSource != null)
            {
                elapsed += Time.unscaledDeltaTime;
                eventAudioSource.volume = Mathf.Lerp(initialVolume, 0f, Mathf.Clamp01(elapsed / duration));
                yield return null;
            }

            _sfxFadeRoutine = null;
            StopEventSfxImmediately();
        }

        private void StopEventSfxImmediately()
        {
            if (_sfxFadeRoutine != null)
            {
                StopCoroutine(_sfxFadeRoutine);
                _sfxFadeRoutine = null;
            }

            if (eventAudioSource == null)
            {
                _hasAudioSourceState = false;
                return;
            }

            eventAudioSource.Stop();
            if (_hasAudioSourceState)
            {
                eventAudioSource.volume = _audioSourceBaseVolume;
                eventAudioSource.clip = _audioSourceBaseClip;
                eventAudioSource.loop = _audioSourceBaseLoop;
                _hasAudioSourceState = false;
            }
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
            preferredObjectiveMultiplier = Mathf.Max(1f, preferredObjectiveMultiplier);
            repetitionFamily = repetitionFamily == null ? string.Empty : repetitionFamily.Trim();
            sfxVolume = Mathf.Clamp01(sfxVolume);
            sfxFadeOutSeconds = Mathf.Max(0f, sfxFadeOutSeconds);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private void Reset()
        {
            eventAudioSource = GetComponent<AudioSource>();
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
