using System;
using System.Collections;
using NightShiftJanitor.Core;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Items
{
    [DisallowMultipleComponent]
    public sealed class PlayerEffectManager : MonoBehaviour
    {
        [SerializeField] private PlayerMovement movement;

        private Coroutine _colaRoutine;
        private Coroutine _sleepyRoutine;
        private float _speedMultiplier = 1f;
        private float _interactionMultiplier = 1f;
        private bool _isSleepy;
        private float _sleepyBlurCycleSeconds = 1f;
        private float _colaEndsAt;
        private float _sleepyEndsAt;

        public event Action<bool> VisionStateChanged;

        public float SpeedMultiplier => _speedMultiplier;
        /// <summary>Item-use speed from the active cola (1 when none).</summary>
        public float InteractionSpeedMultiplier => _interactionMultiplier;
        public bool IsSleepy => _isSleepy;
        public float SleepyBlurCycleSeconds => _sleepyBlurCycleSeconds;

        public void CaptureSaveData(GameplayEffectSaveData data)
        {
            if (data == null) return;
            data.captured = true;
            data.speedMultiplier = _speedMultiplier;
            data.interactionSpeedMultiplier = _interactionMultiplier;
            data.colaRemainingSeconds = _colaRoutine != null ? Mathf.Max(0f, _colaEndsAt - Time.time) : 0f;
            data.sleepy = _isSleepy;
            data.sleepyRemainingSeconds = _sleepyRoutine != null ? Mathf.Max(0f, _sleepyEndsAt - Time.time) : 0f;
            data.sleepyBlurCycleSeconds = _sleepyBlurCycleSeconds;
        }

        public bool RestoreSaveData(GameplayEffectSaveData data)
        {
            if (!CanRestoreSaveData(data)) return false;

            ResetEffects();
            if (data.colaRemainingSeconds > 0f)
                // Saves made before the move/interaction split have no interaction value (0): it was the same multiplier.
                ApplyCola(data.speedMultiplier,
                    data.interactionSpeedMultiplier > 0f ? data.interactionSpeedMultiplier : data.speedMultiplier,
                    data.colaRemainingSeconds);
            if (data.sleepy && data.sleepyRemainingSeconds > 0f)
                StartSleepy(data.sleepyRemainingSeconds, data.sleepyBlurCycleSeconds);
            return true;
        }

        public bool CanRestoreSaveData(GameplayEffectSaveData data)
        {
            return data != null && data.captured && IsFinite(data.speedMultiplier) &&
                   IsFinite(data.colaRemainingSeconds) && IsFinite(data.sleepyRemainingSeconds) &&
                   IsFinite(data.sleepyBlurCycleSeconds) && data.speedMultiplier >= 0.01f &&
                   IsFinite(data.interactionSpeedMultiplier) && data.interactionSpeedMultiplier >= 0f &&
                   data.colaRemainingSeconds >= 0f && data.sleepyRemainingSeconds >= 0f &&
                   data.sleepyBlurCycleSeconds > 0f;
        }

        private void Awake()
        {
            movement ??= GetComponent<PlayerMovement>();
        }

        public void ApplyCola(float multiplier, float durationSeconds) => ApplyCola(multiplier, multiplier, durationSeconds);

        /// <param name="moveMultiplier">Walking/running speed.</param>
        /// <param name="interactionMultiplier">Item-use speed (<see cref="PlayerItemUseController.InteractionSpeedMultiplier"/>).</param>
        public void ApplyCola(float moveMultiplier, float interactionMultiplier, float durationSeconds)
        {
            _speedMultiplier = Mathf.Max(0.01f, moveMultiplier);
            _interactionMultiplier = Mathf.Max(0.01f, interactionMultiplier);
            movement?.SetExternalSpeedMultiplier(_speedMultiplier);

            if (_colaRoutine != null)
            {
                StopCoroutine(_colaRoutine);
            }

            if (durationSeconds <= 0f)
            {
                ClearCola();
                return;
            }

            _colaEndsAt = Time.time + durationSeconds;
            _colaRoutine = StartCoroutine(ClearColaAfter(durationSeconds));
        }

        public void StartSleepy(float durationSeconds, float blurCycleSeconds)
        {
            if (_sleepyRoutine != null)
            {
                StopCoroutine(_sleepyRoutine);
            }

            _sleepyBlurCycleSeconds = Mathf.Max(0.05f, blurCycleSeconds);
            SetSleepy(true);

            if (durationSeconds <= 0f)
            {
                SetSleepy(false);
                return;
            }

            _sleepyEndsAt = Time.time + durationSeconds;
            _sleepyRoutine = StartCoroutine(ClearSleepyAfter(durationSeconds));
        }

        public void ResetEffects()
        {
            if (_colaRoutine != null)
            {
                StopCoroutine(_colaRoutine);
                _colaRoutine = null;
            }

            if (_sleepyRoutine != null)
            {
                StopCoroutine(_sleepyRoutine);
                _sleepyRoutine = null;
            }

            ClearCola();
            SetSleepy(false);
        }

        private IEnumerator ClearColaAfter(float durationSeconds)
        {
            yield return new WaitForSeconds(durationSeconds);
            _colaRoutine = null;
            ClearCola();
        }

        private IEnumerator ClearSleepyAfter(float durationSeconds)
        {
            yield return new WaitForSeconds(durationSeconds);
            _sleepyRoutine = null;
            SetSleepy(false);
        }

        private void ClearCola()
        {
            _speedMultiplier = 1f;
            _interactionMultiplier = 1f;
            _colaEndsAt = 0f;
            movement?.SetExternalSpeedMultiplier(1f);
        }

        private void SetSleepy(bool value)
        {
            if (_isSleepy == value)
            {
                return;
            }

            _isSleepy = value;
            if (!value) _sleepyEndsAt = 0f;
            VisionStateChanged?.Invoke(value);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

        private void OnDisable()
        {
            ResetEffects();
        }
    }
}
