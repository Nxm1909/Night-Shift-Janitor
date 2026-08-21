using System;
using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class StressSystem : MonoBehaviour
    {
        [SerializeField] private StressSettings settings;
        [SerializeField] private StressEventChannel eventChannel;
        [SerializeField, Min(0)] private int initialStress;

        private readonly Dictionary<StressCooldownGroup, float> _cooldownEnds = new();
        private StressState _state;

        public event Action<StressChange> StressChanged;
        public event Action<StressChange> StressLevelChanged;
        public event Action<StressChange> Fainted;

        public int CurrentStress => _state?.Value ?? 0;
        public float NormalizedStress => settings == null ? 0f : (float)CurrentStress / settings.MaximumStress;
        public StressLevel CurrentLevel => _state?.Level ?? StressLevel.Normal;

        private void Awake()
        {
            if (settings == null)
            {
                Debug.LogError("StressSystem requires StressSettings.", this);
                enabled = false;
                return;
            }

            if (!settings.IsValid(out string error))
            {
                Debug.LogError($"Invalid stress settings: {error}", settings);
                enabled = false;
                return;
            }

            _state = new StressState(settings, initialStress);
        }

        private void OnEnable()
        {
            if (eventChannel != null)
            {
                eventChannel.Requested += OnStressRequested;
            }
        }

        private void OnDisable()
        {
            if (eventChannel != null)
            {
                eventChannel.Requested -= OnStressRequested;
            }
        }

        public bool TryApply(StressEventDefinition definition, UnityEngine.Object source = null)
        {
            if (_state == null || definition == null)
            {
                return false;
            }

            if (!definition.IsValid(out string error))
            {
                Debug.LogWarning(error, definition);
                return false;
            }

            if (!TryStartCooldown(definition.CooldownGroup))
            {
                return false;
            }

            ApplyTransition(_state.Add(definition.StressDelta), definition, source);
            return true;
        }

        public bool SetStress(int value, UnityEngine.Object source = null)
        {
            if (_state == null)
            {
                return false;
            }

            return ApplyTransition(_state.Set(value), null, source);
        }

        public void ResetCooldowns()
        {
            _cooldownEnds.Clear();
        }

        private void OnStressRequested(StressRequest request)
        {
            TryApply(request.Definition, request.Source);
        }

        private bool TryStartCooldown(StressCooldownGroup group)
        {
            if (group == null || group.CooldownSeconds <= 0f)
            {
                return true;
            }

            float now = Time.time;

            if (_cooldownEnds.TryGetValue(group, out float cooldownEnd) && now < cooldownEnd)
            {
                return false;
            }

            _cooldownEnds[group] = now + group.CooldownSeconds;
            return true;
        }

        private bool ApplyTransition(StressTransition transition, StressEventDefinition definition, UnityEngine.Object source)
        {
            if (!transition.ValueChanged)
            {
                return false;
            }

            var change = new StressChange(transition, definition, source);
            StressChanged?.Invoke(change);
            eventChannel?.PublishChanged(change);

            if (transition.LevelChanged)
            {
                StressLevelChanged?.Invoke(change);
                eventChannel?.PublishLevelChanged(change);
            }

            if (transition.CurrentLevel == StressLevel.Fainted && transition.PreviousLevel != StressLevel.Fainted)
            {
                Fainted?.Invoke(change);
                eventChannel?.PublishFainted(change);
            }

            return true;
        }
    }
}
