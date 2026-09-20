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
        private bool _isSleepy;
        private float _sleepyBlurCycleSeconds = 1f;

        public event Action<bool> VisionStateChanged;

        public float SpeedMultiplier => _speedMultiplier;
        public bool IsSleepy => _isSleepy;
        public float SleepyBlurCycleSeconds => _sleepyBlurCycleSeconds;

        private void Awake()
        {
            movement ??= GetComponent<PlayerMovement>();
        }

        public void ApplyCola(float multiplier, float durationSeconds)
        {
            _speedMultiplier = Mathf.Max(0.01f, multiplier);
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
            movement?.SetExternalSpeedMultiplier(1f);
        }

        private void SetSleepy(bool value)
        {
            if (_isSleepy == value)
            {
                return;
            }

            _isSleepy = value;
            VisionStateChanged?.Invoke(value);
        }

        private void OnDisable()
        {
            ResetEffects();
        }
    }
}
