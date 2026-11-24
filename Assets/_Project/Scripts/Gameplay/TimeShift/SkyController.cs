using System;
using UnityEngine;
using UnityEngine.Events;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Wrapper cu the cho UnityEvent&lt;SkyPreset&gt;.
    /// Unity khong serialize/hien thi dung UnityEvent generic dung truc tiep trong field -
    /// can 1 class con non-generic nhu the nay thi Inspector moi cho keo-tha object + chon method.
    /// </summary>
    [Serializable]
    public sealed class SkyPresetChangedEvent : UnityEvent<SkyPreset> { }

    /// <summary>
    /// Tracks the active SkyPreset and fires onSkyPresetChanged when it changes.
    /// Wire your sky renderer to onSkyPresetChanged in the Inspector.
    /// Only calls ApplyPreset when the preset actually changes (no per-frame redundancy).
    /// </summary>
    public sealed class SkyController : MonoBehaviour
    {
        [Header("Data")]
        [SerializeField] private ShiftConfig shiftConfig;
        [SerializeField] private SkyRenderer skyRenderer;

        [Header("Events - Input")]
        [SerializeField] private ShiftEventChannel eventChannel;

        [Header("Events - Output")]
        [Tooltip("Wire your sky renderer method here (e.g. a skybox swapper).")]
        [SerializeField] private SkyPresetChangedEvent onSkyPresetChanged;

        private SkyPreset _current;
        private bool      _initialised;
        private bool _startTransitionPending;
        private float _lastProgress;

        public SkyPreset CurrentPreset { get { return _current; } }

        private void Awake()
        {
            if (skyRenderer != null) return;
            skyRenderer = GetComponent<SkyRenderer>();
            if (skyRenderer == null && onSkyPresetChanged != null)
                for (int i = 0; i < onSkyPresetChanged.GetPersistentEventCount(); i++)
                    if (onSkyPresetChanged.GetPersistentTarget(i) is SkyRenderer target)
                    {
                        skyRenderer = target;
                        break;
                    }
        }

        private void OnEnable()
        {
            if (eventChannel == null) return;
            eventChannel.OnPhaseChanged += HandlePhaseChanged;
            eventChannel.OnTimeProgress += HandleTimeProgress;
        }

        private void OnDisable()
        {
            _startTransitionPending = false;
            if (skyRenderer != null) skyRenderer.CancelShiftTransition();
            if (eventChannel == null) return;
            eventChannel.OnPhaseChanged -= HandlePhaseChanged;
            eventChannel.OnTimeProgress -= HandleTimeProgress;
        }

        private void HandlePhaseChanged(ShiftPhase phase)
        {
            if (phase == ShiftPhase.PREPARING && shiftConfig != null)
                ApplyPreset(shiftConfig.PreShiftSky);
            _startTransitionPending = phase == ShiftPhase.IN_PROGRESS;
        }

        private void HandleTimeProgress(TimePayload payload)
        {
            if (shiftConfig == null) return;
            if (_startTransitionPending)
            {
                _startTransitionPending = false;
                if (payload.Progress <= 0f && skyRenderer != null) skyRenderer.BeginShiftTransition();
            }
            else if (Mathf.Abs(payload.Progress - _lastProgress) > 0.01f && skyRenderer != null)
                skyRenderer.CancelShiftTransition();
            _lastProgress = payload.Progress;
            SkyPreset target = shiftConfig.GetSkyPresetForHour(payload.GameHour);
            if (!_initialised || target != _current) ApplyPreset(target);
            if (skyRenderer != null)
            {
                shiftConfig.GetSkyBlendForHour(payload.GameHour, out var from, out var to, out float blend);
                skyRenderer.ApplyTimeBlend(from, to, blend);
            }
        }

        private void ApplyPreset(SkyPreset preset)
        {
            _current     = preset;
            _initialised = true;
            if (onSkyPresetChanged != null) onSkyPresetChanged.Invoke(preset);
            Debug.Log("[SkyController] Sky -> " + preset);
        }
    }
}
