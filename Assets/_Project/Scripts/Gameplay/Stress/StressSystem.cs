using System;
using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class StressSystem : MonoBehaviour
    {
        [SerializeField] private StressSettings settings;
        [SerializeField, Min(0)] private int initialStress;
        [SerializeField] private bool debugTrace;

        private readonly Dictionary<StressCooldownGroup, float> _cooldownEnds = new();
        private StressState _state;

        public event Action<StressChange> StressChanged;
        public event Action<StressChange> StressLevelChanged;
        public event Action<StressChange> Fainted;

        public bool IsReady => _state != null;
        public int CurrentStress => _state?.Value ?? 0;
        public int MaximumStress => settings != null ? settings.MaximumStress : 0;
        public float NormalizedStress => settings == null ? 0f : (float)CurrentStress / settings.MaximumStress;
        public StressLevel CurrentLevel => _state?.Level ?? StressLevel.Normal;
        public StressApplyResult LastApplyResult { get; private set; }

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

        public StressApplyResult ApplyEvent(StressEventDefinition definition, UnityEngine.Object source = null)
        {
            if (!isActiveAndEnabled)
            {
                return Remember(new StressApplyResult(
                    StressApplyStatus.Disabled,
                    definition,
                    source,
                    CurrentStress,
                    CurrentStress,
                    CurrentLevel,
                    CurrentLevel,
                    definition != null ? definition.StressDelta : 0,
                    definition != null ? definition.CooldownGroup : null,
                    0f));
            }

            if (_state == null)
            {
                return Remember(new StressApplyResult(
                    StressApplyStatus.NotReady,
                    definition,
                    source,
                    0,
                    0,
                    StressLevel.Normal,
                    StressLevel.Normal,
                    definition != null ? definition.StressDelta : 0,
                    definition != null ? definition.CooldownGroup : null,
                    0f));
            }

            if (definition == null)
            {
                return Remember(new StressApplyResult(
                    StressApplyStatus.InvalidDefinition,
                    null,
                    source,
                    CurrentStress,
                    CurrentStress,
                    CurrentLevel,
                    CurrentLevel,
                    0,
                    null,
                    0f));
            }

            if (!definition.IsValid(out string error))
            {
                Debug.LogWarning(error, definition);
                return Remember(new StressApplyResult(
                    StressApplyStatus.InvalidDefinition,
                    definition,
                    source,
                    CurrentStress,
                    CurrentStress,
                    CurrentLevel,
                    CurrentLevel,
                    definition.StressDelta,
                    definition.CooldownGroup,
                    0f));
            }

            if (!TryStartCooldown(definition.CooldownGroup, out float cooldownRemaining))
            {
                return Remember(new StressApplyResult(
                    StressApplyStatus.CooldownActive,
                    definition,
                    source,
                    CurrentStress,
                    CurrentStress,
                    CurrentLevel,
                    CurrentLevel,
                    definition.StressDelta,
                    definition.CooldownGroup,
                    cooldownRemaining));
            }

            StressTransition transition = _state.Add(definition.StressDelta);
            bool changed = ApplyTransition(transition, definition, source);
            return Remember(new StressApplyResult(
                changed ? StressApplyStatus.Applied : StressApplyStatus.NoChange,
                definition,
                source,
                transition.Previous,
                transition.Current,
                transition.PreviousLevel,
                transition.CurrentLevel,
                definition.StressDelta,
                definition.CooldownGroup,
                0f));
        }

        public bool SetStress(int value, UnityEngine.Object source = null)
        {
            if (_state == null)
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (debugTrace)
                {
                    Debug.Log($"[StressSystem] sync rejected: not ready (requested {value})", source != null ? source : this);
                }
#endif
                return false;
            }

            StressTransition transition = _state.Set(value);
            bool changed = ApplyTransition(transition, null, source);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (debugTrace)
            {
                Debug.Log(
                    $"[StressSystem] sync {(changed ? "applied" : "no change")}: {transition.Previous}->{transition.Current} (requested {value})",
                    source != null ? source : this);
            }
#endif

            return changed;
        }

        public void ResetCooldowns()
        {
            _cooldownEnds.Clear();
        }

        public void ResetCooldown(StressCooldownGroup group)
        {
            if (group != null)
            {
                _cooldownEnds.Remove(group);
            }
        }

        public float GetCooldownRemaining(StressCooldownGroup group)
        {
            if (group == null || !_cooldownEnds.TryGetValue(group, out float cooldownEnd))
            {
                return 0f;
            }

            return Mathf.Max(0f, cooldownEnd - Time.time);
        }

        private bool TryStartCooldown(StressCooldownGroup group, out float cooldownRemaining)
        {
            cooldownRemaining = 0f;

            if (group == null || group.CooldownSeconds <= 0f)
            {
                return true;
            }

            float now = Time.time;

            if (_cooldownEnds.TryGetValue(group, out float cooldownEnd) && now < cooldownEnd)
            {
                cooldownRemaining = cooldownEnd - now;
                return false;
            }

            _cooldownEnds[group] = now + group.CooldownSeconds;
            return true;
        }

        private StressApplyResult Remember(StressApplyResult result)
        {
            LastApplyResult = result;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (debugTrace)
            {
                Debug.Log($"[StressSystem] frame={Time.frameCount} time={Time.time:0.###} {result}", result.Source != null ? result.Source : this);
            }
#endif

            return result;
        }

        private bool ApplyTransition(StressTransition transition, StressEventDefinition definition, UnityEngine.Object source)
        {
            if (!transition.ValueChanged)
            {
                return false;
            }

            var change = new StressChange(transition, definition, source);
            StressChanged?.Invoke(change);

            if (transition.LevelChanged)
            {
                StressLevelChanged?.Invoke(change);
            }

            if (transition.CurrentLevel == StressLevel.Fainted && transition.PreviousLevel != StressLevel.Fainted)
            {
                Fainted?.Invoke(change);
            }

            return true;
        }
    }
}
