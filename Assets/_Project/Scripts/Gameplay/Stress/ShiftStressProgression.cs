using UnityEngine;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Spends one automatic-stress budget over a shift. Darkness accelerates spending;
    /// high stress slows it without catch-up. Event and item stress remain independent.
    /// Runtime progress, budget usage, and fractional stress are not serialized.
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
        [SerializeField, Range(0f, 100f)] private float baselineStressPercentPerShift = 40f;
        [SerializeField, Range(0f, 24f)] private float automaticStressEndHour = 23.5f;

        [Header("High Stress Slowdown")]
        [SerializeField, Min(0)] private int highStressThreshold = 70;
        [SerializeField, Range(0f, 1f)] private float highStressRateMultiplier = 0.75f;

        [Header("Darkness Stress Bonus")]
        [SerializeField, Min(0f)] private float darknessGraceSeconds = 3f;
        [SerializeField, Min(0f)] private float darknessExtraRate = 0.25f;

        private double _fractionalStress;
        private double _automaticStressUsedThisShift;
        private float _darknessExposureSeconds;
        private float _lastProgress;
        private float _highestProcessedProgress;
        private bool _hasProgress;
        private bool _configurationErrorReported;
        private InsideDarknessAnimation _darknessPresentation;

        public float DarknessExposureSeconds => _darknessExposureSeconds;
        public float FractionalStress => (float)_fractionalStress;
        public float AutomaticStressUsedThisShift => (float)_automaticStressUsedThisShift;

        public void CaptureSaveData(StressSaveData data)
        {
            if (data == null) return;
            data.fractionalStress = _fractionalStress;
            data.automaticStressUsedThisShift = _automaticStressUsedThisShift;
            data.darknessExposureSeconds = _darknessExposureSeconds;
            data.lastProgress = _lastProgress;
            data.highestProcessedProgress = _highestProcessedProgress;
            data.hasProgress = _hasProgress;
        }

        public bool RestoreSaveData(StressSaveData data)
        {
            if (!CanRestoreSaveData(data)) return false;

            _fractionalStress = data.fractionalStress;
            _automaticStressUsedThisShift = data.automaticStressUsedThisShift;
            _darknessExposureSeconds = data.darknessExposureSeconds;
            _lastProgress = data.lastProgress;
            _highestProcessedProgress = data.highestProcessedProgress;
            _hasProgress = data.hasProgress;
            return true;
        }

        public bool CanRestoreSaveData(StressSaveData data)
        {
            return data != null && !double.IsNaN(data.fractionalStress) && !double.IsInfinity(data.fractionalStress) &&
                   !double.IsNaN(data.automaticStressUsedThisShift) && !double.IsInfinity(data.automaticStressUsedThisShift) &&
                   data.fractionalStress >= 0d && data.automaticStressUsedThisShift >= 0d &&
                   IsFinite(data.darknessExposureSeconds) && IsFinite(data.lastProgress) && IsFinite(data.highestProcessedProgress) &&
                   data.darknessExposureSeconds >= 0f && data.lastProgress >= 0f && data.lastProgress <= 1f &&
                   data.highestProcessedProgress >= 0f && data.highestProcessedProgress <= 1f;
        }

        private void OnEnable()
        {
            if (shiftEventChannel != null)
            {
                shiftEventChannel.OnTimeProgress += OnTimeProgress;
                shiftEventChannel.OnPhaseChanged += OnPhaseChanged;
            }

            ResetRuntimeState();
            _darknessPresentation = darknessEvent != null
                ? darknessEvent.GetComponentInChildren<InsideDarknessAnimation>(true)
                : null;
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
            if (payload.IsTimeSkip || shiftTimeManager.DevPaused || Time.timeScale <= 0f)
            {
                // Consume skipped progress or paused seeks without
                // charging stress now or replaying the skipped progress after resume.
                _hasProgress = true;
                _lastProgress = progress;
                _highestProcessedProgress = Mathf.Max(_highestProcessedProgress, progress);
                _darknessExposureSeconds = 0f;
                return;
            }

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

            float chargeableProgress = progress;
            bool stressWindowEnded = payload.GameHour >= automaticStressEndHour;
            if (stressWindowEnded)
            {
                chargeableProgress = Mathf.Min(progress, Mathf.InverseLerp(shiftTimeManager.ShiftStartHour,
                    shiftTimeManager.ShiftEndHour, automaticStressEndHour));
            }
            double progressDelta = (double)chargeableProgress - _highestProcessedProgress;
            _lastProgress = progress;
            _highestProcessedProgress = Mathf.Max(_highestProcessedProgress, progress);
            if (progressDelta <= Mathf.Epsilon)
            {
                if (stressWindowEnded) _darknessExposureSeconds = 0f;
                return;
            }

            float shiftDuration = Mathf.Max(0f, shiftTimeManager.ShiftDuration);
            bool isInDarkness = darknessEvent != null
                && darknessEvent.IsActive
                && player != null
                && (_darknessPresentation != null
                    ? _darknessPresentation.ContainsAffectedPosition(player.transform.position)
                    : darknessEvent.IsWithinActivationRadius(player.transform.position));

            float darknessBonusSeconds = 0f;
            if (isInDarkness && shiftDuration > Mathf.Epsilon)
            {
                float elapsedShiftSeconds = (float)(progressDelta * shiftDuration);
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
            if (stressWindowEnded) _darknessExposureSeconds = 0f;

            double budget = stressSystem.MaximumStress * (double)baselineStressPercentPerShift / 100d;
            double stressIncrement = budget * progressDelta;
            if (darknessBonusSeconds > 0f && shiftDuration > Mathf.Epsilon)
            {
                stressIncrement += budget
                    * darknessExtraRate
                    * (darknessBonusSeconds / shiftDuration);
            }

            if (stressSystem.CurrentStress >= highStressThreshold)
            {
                stressIncrement *= highStressRateMultiplier;
            }

            double remainingBudget = System.Math.Max(0d, budget - _automaticStressUsedThisShift);
            double acceptedIncrease = System.Math.Min(System.Math.Max(0d, stressIncrement), remainingBudget);
            _automaticStressUsedThisShift += acceptedIncrease;
            _fractionalStress += acceptedIncrease;

            // Double precision preserves small frame deltas. The tiny tolerance avoids
            // losing a whole point to round-off at an exact integer budget boundary.
            int wholeStress = (int)System.Math.Floor(_fractionalStress + 1e-9d);
            if (wholeStress > 0)
            {
                _fractionalStress = System.Math.Max(0d, _fractionalStress - wholeStress);
                stressSystem.SetStress(stressSystem.CurrentStress + wholeStress, this);
            }
        }

        private void ResetRuntimeState()
        {
            _fractionalStress = 0f;
            _automaticStressUsedThisShift = 0d;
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
            baselineStressPercentPerShift = Mathf.Clamp(baselineStressPercentPerShift, 0f, 100f);
            highStressThreshold = Mathf.Max(0, highStressThreshold);
            highStressRateMultiplier = Mathf.Clamp01(highStressRateMultiplier);
            darknessGraceSeconds = Mathf.Max(0f, darknessGraceSeconds);
            darknessExtraRate = Mathf.Max(0f, darknessExtraRate);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
