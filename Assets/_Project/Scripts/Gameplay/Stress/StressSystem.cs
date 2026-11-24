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
        private readonly HashSet<UnityEngine.Object> _increaseLocks = new();
        public bool AreIncreasesLocked
        {
            get { _increaseLocks.RemoveWhere(owner => owner == null); return _increaseLocks.Count > 0; }
        }
        public void LockIncreases(UnityEngine.Object owner) { if (owner != null) _increaseLocks.Add(owner); }
        public void UnlockIncreases(UnityEngine.Object owner) { _increaseLocks.Remove(owner); }

        /// <summary>
        /// <see cref="SetStress"/> that ignores increase locks: a kill that has already played out must always land,
        /// even while another encounter (The Thing chasing) holds a lock. The locks stay in place afterwards.
        /// </summary>
        public bool ForceStress(int value, UnityEngine.Object source = null)
        {
            if (_increaseLocks.Count == 0) return SetStress(value, source);
            var locks = new List<UnityEngine.Object>(_increaseLocks);
            _increaseLocks.Clear();
            try { return SetStress(value, source); }
            finally { foreach (var owner in locks) _increaseLocks.Add(owner); }
        }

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

            if (definition.StressDelta > 0 && AreIncreasesLocked)
                return Remember(new StressApplyResult(StressApplyStatus.NoChange, definition, source,
                    CurrentStress, CurrentStress, CurrentLevel, CurrentLevel, definition.StressDelta, definition.CooldownGroup, 0f));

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

            if (AreIncreasesLocked && value > CurrentStress) return false;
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

        public void CaptureSaveData(StressSaveData data)
        {
            if (data == null) return;
            data.currentStress = CurrentStress;
            data.cooldowns ??= new List<StressCooldownSaveData>();
            data.cooldowns.Clear();
            foreach (KeyValuePair<StressCooldownGroup, float> pair in _cooldownEnds)
            {
                if (pair.Key == null) continue;
                float remaining = Mathf.Max(0f, pair.Value - Time.time);
                if (remaining > 0f)
                    data.cooldowns.Add(new StressCooldownSaveData { groupId = pair.Key.SaveId, remainingSeconds = remaining });
            }
        }

        public bool RestoreSaveData(StressSaveData data)
        {
            if (!CanRestoreSaveData(data)) return false;
            Dictionary<string, StressCooldownGroup> groups = new Dictionary<string, StressCooldownGroup>(StringComparer.Ordinal);
            foreach (StressCooldownGroup group in Resources.FindObjectsOfTypeAll<StressCooldownGroup>())
            {
                if (group == null || string.IsNullOrWhiteSpace(group.SaveId)) continue;
                if (groups.ContainsKey(group.SaveId)) return false;
                groups.Add(group.SaveId, group);
            }

            Dictionary<StressCooldownGroup, float> restored = new Dictionary<StressCooldownGroup, float>();
            foreach (StressCooldownSaveData saved in data.cooldowns)
            {
                if (saved == null || string.IsNullOrWhiteSpace(saved.groupId) || float.IsNaN(saved.remainingSeconds) ||
                    float.IsInfinity(saved.remainingSeconds) || saved.remainingSeconds < 0f ||
                    !groups.TryGetValue(saved.groupId, out StressCooldownGroup group))
                    return false;
                if (saved.remainingSeconds > 0f)
                    restored[group] = Time.time + saved.remainingSeconds;
            }

            _cooldownEnds.Clear();
            foreach (KeyValuePair<StressCooldownGroup, float> pair in restored)
                _cooldownEnds.Add(pair.Key, pair.Value);
            return true;
        }

        public bool CanRestoreSaveData(StressSaveData data)
        {
            if (data == null || data.cooldowns == null || data.currentStress < 0 || data.currentStress > MaximumStress)
                return false;
            Dictionary<string, StressCooldownGroup> groups = new Dictionary<string, StressCooldownGroup>(StringComparer.Ordinal);
            foreach (StressCooldownGroup group in Resources.FindObjectsOfTypeAll<StressCooldownGroup>())
            {
                if (group == null || string.IsNullOrWhiteSpace(group.SaveId)) continue;
                if (groups.ContainsKey(group.SaveId)) return false;
                groups.Add(group.SaveId, group);
            }
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (StressCooldownSaveData saved in data.cooldowns)
            {
                if (saved == null || string.IsNullOrWhiteSpace(saved.groupId) || !seen.Add(saved.groupId) ||
                    float.IsNaN(saved.remainingSeconds) || float.IsInfinity(saved.remainingSeconds) || saved.remainingSeconds < 0f ||
                    !groups.ContainsKey(saved.groupId)) return false;
            }
            return true;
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
