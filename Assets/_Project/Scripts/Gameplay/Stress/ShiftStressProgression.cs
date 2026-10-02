using UnityEngine;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Applies the scene-authored baseline stress over one shift and adds a configurable
    /// rate bonus while the player remains inside the active Darkness event.
    /// Runtime progress and fractional stress are intentionally not serialized.
    /// </summary>
    public sealed class ShiftStressProgression : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private StressSystem stressSystem;
        [SerializeField] private ShiftTimeManager shiftTimeManager;
        [SerializeField] private ShiftEventChannel shiftEventChannel;
        [SerializeField] private PlayerController player;
        [SerializeField] private AbnormalEvent darknessEvent;

        [Header("Baseline Stress")]
        [SerializeField, Min(0f)] private float baselineStressPerShift = 100f;

        [Header("Darkness Stress Bonus")]
        [SerializeField, Min(0f)] private float darknessGraceSeconds = 3f;
        [SerializeField, Min(0f)] private float darknessExtraRate = 0.25f;

        private float _fractionalStress;
        private float _darknessExposureSeconds;
        private float _lastProgress;
        private float _highestProcessedProgress;
        private bool _hasProgress;
        private bool _configurationErrorReported;

        public float DarknessExposureSeconds => _darknessExposureSeconds;
        public float FractionalStress => _fractionalStress;

        private void OnEnable()
        {
            if (shiftEventChannel != null)
            {
                shiftEventChannel.OnTimeProgress += OnTimeProgress;
                shiftEventChannel.OnPhaseChanged += OnPhaseChanged;
            }

            ResetRuntimeState();
            ValidateConfiguration();
        }

        private void OnDisable()
        {
            if (shiftEventChannel != null)
            {
                shiftEventChannel.OnTimeProgress -= OnTimeProgress;
                shiftEventChannel.OnPhaseChanged -= OnPhaseChanged;
            }

            ResetRuntimeState();
        }

        private void OnPhaseChanged(ShiftPhase phase)
        {
            if (phase != ShiftPhase.IN_PROGRESS)
            {
                ResetRuntimeState();
                return;
            }

            ResetRuntimeState();
        }

        private void OnTimeProgress(TimePayload payload)
        {
            if (payload.Phase != ShiftPhase.IN_PROGRESS)
            {
                _darknessExposureSeconds = 0f;
                return;
            }

            if (!HasRequiredContext())
            {
                return;
            }

            float progress = Mathf.Clamp01(payload.Progress);
            if (!_hasProgress)
            {
                _hasProgress = true;
                _lastProgress = progress;
                _highestProcessedProgress = progress;
                return;
            }

            if (progress < _lastProgress)
            {
                // A developer seek backwards is not a second pass through the shift.
                // Reset only the continuous exposure timer and wait for the old high-water mark.
                _darknessExposureSeconds = 0f;
                _lastProgress = progress;
                return;
            }

            float progressDelta = progress - _highestProcessedProgress;
            _lastProgress = progress;
            if (progressDelta <= Mathf.Epsilon)
            {
                return;
            }

            float shiftDuration = Mathf.Max(0f, shiftTimeManager.ShiftDuration);
            bool isInDarkness = darknessEvent != null
                && darknessEvent.IsActive
                && player != null
                && darknessEvent.IsWithinActivationRadius(player.transform.position);

            float darknessBonusSeconds = 0f;
            if (isInDarkness && shiftDuration > Mathf.Epsilon)
            {
                float elapsedShiftSeconds = progressDelta * shiftDuration;
                float previousExposure = _darknessExposureSeconds;
                float nextExposure = previousExposure + elapsedShiftSeconds;
                darknessBonusSeconds = Mathf.Max(0f, nextExposure - darknessGraceSeconds)
                    - Mathf.Max(0f, previousExposure - darknessGraceSeconds);
                _darknessExposureSeconds = nextExposure;
            }
            else
            {
                _darknessExposureSeconds = 0f;
            }

            float stressIncrement = baselineStressPerShift * progressDelta;
            if (darknessBonusSeconds > 0f && shiftDuration > Mathf.Epsilon)
            {
                stressIncrement += baselineStressPerShift
                    * darknessExtraRate
                    * (darknessBonusSeconds / shiftDuration);
            }

            _fractionalStress += Mathf.Max(0f, stressIncrement);
            int wholeStress = Mathf.FloorToInt(_fractionalStress);
            if (wholeStress > 0)
            {
                _fractionalStress -= wholeStress;
                stressSystem.SetStress(stressSystem.CurrentStress + wholeStress, this);
            }

            _highestProcessedProgress = progress;
        }

        private void ResetRuntimeState()
        {
            _fractionalStress = 0f;
            _darknessExposureSeconds = 0f;
            _lastProgress = 0f;
            _highestProcessedProgress = 0f;
            _hasProgress = false;
        }

        private bool HasRequiredContext()
        {
            bool referencesAssigned = stressSystem != null
                && shiftTimeManager != null
                && shiftEventChannel != null;

            if (!referencesAssigned && !_configurationErrorReported)
            {
                _configurationErrorReported = true;
                Debug.LogError(
                    $"[{nameof(ShiftStressProgression)}] Assign an active StressSystem, ShiftTimeManager, and ShiftEventChannel.",
                    this);
            }

            // StressSystem.Awake order is scene-dependent. Do not report a transient
            // readiness failure during OnEnable; the first progress callback will retry.
            return referencesAssigned
                && stressSystem.isActiveAndEnabled
                && stressSystem.IsReady;
        }

        private void ValidateConfiguration()
        {
            HasRequiredContext();
            if (player == null || darknessEvent == null)
            {
                Debug.LogWarning(
                    $"[{nameof(ShiftStressProgression)}] Darkness bonus is disabled until Player and Darkness Event are assigned.",
                    this);
            }
        }

        private void OnValidate()
        {
            baselineStressPerShift = Mathf.Max(0f, baselineStressPerShift);
            darknessGraceSeconds = Mathf.Max(0f, darknessGraceSeconds);
            darknessExtraRate = Mathf.Max(0f, darknessExtraRate);
        }
    }
}
