using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class LightFlickerAnimation : MonoBehaviour, ITriggerEventAnimation, IAbnormalPreparedPresentation
    {
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private enum FlickerPattern
        {
            UnevenFlicker,
            Cascade,
            BlackoutBeat
        }

        private sealed class RuntimeLightState
        {
            public Light light;
            public Renderer emissiveRenderer;
            public int materialIndex;
            public MaterialPropertyBlock propertyBlock;
            public Color initialEmissionColor;
            public bool hasEmissionColor;
            public bool initialLightEnabled;
            public float initialLightIntensity;
        }

        [SerializeField] private Renderer emissiveRenderer;
        [SerializeField] private Light targetLight;
        [SerializeField] private List<AbnormalLightGroup> lightGroups = new();
        [SerializeField, Min(1)] private int minimumAffectedLights = 1;
        [SerializeField, Min(1)] private int maximumAffectedLights = 3;
        [SerializeField, Min(0.1f)] private float maximumLightDistance = 12f;
        [SerializeField, Min(1)] private int pulseCount = 6;
        [SerializeField, Min(0.02f)] private float pulseInterval = 0.2f;
        [SerializeField, Min(1)] private int unevenPulseCountMinimum = 2;
        [SerializeField, Min(1)] private int unevenPulseCountMaximum = 3;
        [SerializeField, Min(0.02f)] private float unevenIntervalMinimum = 0.35f;
        [SerializeField, Min(0.02f)] private float unevenIntervalMaximum = 0.5f;
        [SerializeField, Min(0.01f)] private float cascadeDelayMinimum = 0.12f;
        [SerializeField, Min(0.01f)] private float cascadeDelayMaximum = 0.2f;
        [SerializeField, Min(0.01f)] private float blackoutDurationMinimum = 0.3f;
        [SerializeField, Min(0.01f)] private float blackoutDurationMaximum = 0.7f;
        [SerializeField, Min(0f)] private float unevenFlickerWeight = 1f;
        [SerializeField, Min(0f)] private float cascadeWeight = 1f;
        [SerializeField, Min(0f)] private float blackoutBeatWeight = 1f;
        [SerializeField, Range(0f, 1f)] private float recentLightMultiplier = 0.25f;
        [SerializeField, Range(0f, 1f)] private float previousPatternMultiplier = 0.35f;
        [SerializeField, Range(0f, 1f)] private float previousGroupMultiplier = 0.5f;
        [SerializeField, Min(0f)] private float createdLightIntensity = 1.5f;
        [SerializeField, Min(0f)] private float createdLightRange = 4f;
        [SerializeField] private Color createdLightColor = new(1f, 0.92f, 0.72f, 1f);

        private RuntimeLightState _legacyState;
        private List<RuntimeLightState> _preparedLights;
        private List<AbnormalLightGroup.LightCandidate> _preparedCandidates;
        private List<RuntimeLightState> _activeLights;
        private AbnormalLightGroup _reservedGroup;
        private readonly List<AbnormalLightGroup.LightCandidate> _recentCandidates = new();
        private AbnormalLightGroup _lastGroup;
        private bool _hasPreviousPattern;
        private FlickerPattern _lastPattern;
        private Coroutine _flickerRoutine;
        private FlickerPattern _preparedPattern;
        private int _preparedPulseCount;
        private float _preparedInterval;
        private float _preparedCascadeDelay;
        private float _preparedBlackoutDuration;
        private bool _initialized;
        private bool _prepared;
        private bool _preparedGroup;

        private void Awake()
        {
            ResolveTargets();
            _legacyState = CaptureState(targetLight, emissiveRenderer, 0);
            _initialized = _legacyState != null
                && (_legacyState.hasEmissionColor || _legacyState.light != null);
        }

        private void OnDisable()
        {
            ResetToInitialState();
            ClearPreparedState();
        }

        public void Play()
        {
            ResetToInitialState();

            if (_activeLights != null && _activeLights.Count > 0)
            {
                _flickerRoutine = StartCoroutine(PreparedFlickerRoutine());
                return;
            }

            if (!_initialized)
            {
                return;
            }

            _flickerRoutine = StartCoroutine(LegacyFlickerRoutine());
        }

        public void ResetToInitialState()
        {
            if (_flickerRoutine != null)
            {
                StopCoroutine(_flickerRoutine);
                _flickerRoutine = null;
            }

            RestoreStates(_activeLights);
            if (_activeLights == null || _activeLights.Count == 0)
            {
                RestoreState(_legacyState);
            }
        }

        public bool CanResetNow() => true;
        public bool IsResetComplete => _flickerRoutine == null;

        public bool HasCandidates(in AbnormalContext context)
        {
            return lightGroups != null && lightGroups.Count > 0
                ? HasEligibleLightGroup(context)
                : _initialized;
        }

        public bool TryPrepare(in AbnormalContext context, System.Random random)
        {
            if (random == null)
            {
                return false;
            }

            if (lightGroups != null && lightGroups.Count > 0)
            {
                _prepared = TryPrepareLightGroup(context, random);
                return _prepared;
            }

            _preparedGroup = false;
            _prepared = _initialized;
            return _prepared;
        }

        public bool TryPlayPrepared()
        {
            if (!_prepared)
            {
                return false;
            }

            _activeLights = _preparedGroup && _preparedLights != null
                ? new List<RuntimeLightState>(_preparedLights)
                : null;
            if (_preparedGroup)
            {
                _lastGroup = _reservedGroup;
                _lastPattern = _preparedPattern;
                _hasPreviousPattern = true;
                foreach (AbnormalLightGroup.LightCandidate candidate in _preparedCandidates)
                {
                    _recentCandidates.Remove(candidate);
                    _recentCandidates.Add(candidate);
                }

                while (_recentCandidates.Count > 3)
                {
                    _recentCandidates.RemoveAt(0);
                }
            }
            _prepared = false;
            Play();
            return _flickerRoutine != null;
        }

        public void ClearPreparedState()
        {
            _prepared = false;
            _preparedGroup = false;
            _preparedLights = null;
            _preparedCandidates = null;
            _activeLights = null;
            _reservedGroup?.Release();
            _reservedGroup = null;
        }

        public void SetPaused(bool paused) { }

        private bool TryPrepareLightGroup(in AbnormalContext context, System.Random random)
        {
            var eligibleGroups = new List<AbnormalLightGroup>();
            foreach (AbnormalLightGroup group in lightGroups)
            {
                if (group == null
                    || group.SelectionWeight <= 0f
                    || !group.Matches(context)
                    || !TryGetEligibleCandidates(group, context, out _))
                {
                    continue;
                }

                eligibleGroups.Add(group);
            }

            AbnormalContext selectionContext = context;
            AbnormalLightGroup selectedGroup = AbnormalRandomSelection.ChooseWeighted(
                eligibleGroups,
                group => group.SelectionWeight * (group == _lastGroup ? previousGroupMultiplier : 1f),
                random);
            if (selectedGroup == null
                || !TryGetEligibleCandidates(selectedGroup, context, out List<AbnormalLightGroup.LightCandidate> candidates))
            {
                return false;
            }

            if (!selectedGroup.TryReserve())
            {
                return false;
            }

            int minimum = Mathf.Clamp(minimumAffectedLights, 1, candidates.Count);
            int maximum = Mathf.Clamp(Mathf.Max(minimum, maximumAffectedLights), minimum, candidates.Count);
            int quantity = random.Next(minimum, maximum + 1);
            var selected = new List<AbnormalLightGroup.LightCandidate>(quantity);
            while (selected.Count < quantity && candidates.Count > 0)
            {
                AbnormalLightGroup.LightCandidate candidate = AbnormalRandomSelection.ChooseWeighted(
                    candidates,
                    item => item.selectionWeight
                        * (_recentCandidates.Contains(item) ? recentLightMultiplier : 1f)
                        * (IsInFrontOfCamera(item, selectionContext) ? 1.5f : 1f),
                    random);
                if (candidate == null)
                {
                    break;
                }

                selected.Add(candidate);
                candidates.Remove(candidate);
            }

            if (selected.Count != quantity || !TryChoosePattern(random, out FlickerPattern pattern))
            {
                selectedGroup.Release();
                return false;
            }

            var states = new List<RuntimeLightState>(selected.Count);
            foreach (AbnormalLightGroup.LightCandidate candidate in selected)
            {
                RuntimeLightState state = CaptureState(
                    candidate.light,
                    candidate.emissiveRenderer,
                    candidate.materialIndex);
                if (state == null || (!state.hasEmissionColor && state.light == null))
                {
                    selectedGroup.Release();
                    return false;
                }

                states.Add(state);
            }

            _preparedLights = states;
            _preparedCandidates = selected;
            _preparedPattern = pattern;
            int pulseMinimum = Mathf.Min(unevenPulseCountMinimum, unevenPulseCountMaximum);
            int pulseMaximum = Mathf.Max(unevenPulseCountMinimum, unevenPulseCountMaximum);
            _preparedPulseCount = random.Next(pulseMinimum, pulseMaximum + 1);
            _preparedInterval = AbnormalRandomSelection.Range(
                random,
                Mathf.Min(unevenIntervalMinimum, unevenIntervalMaximum),
                Mathf.Max(unevenIntervalMinimum, unevenIntervalMaximum));
            _preparedCascadeDelay = AbnormalRandomSelection.Range(
                random,
                Mathf.Min(cascadeDelayMinimum, cascadeDelayMaximum),
                Mathf.Max(cascadeDelayMinimum, cascadeDelayMaximum));
            _preparedBlackoutDuration = AbnormalRandomSelection.Range(
                random,
                Mathf.Min(blackoutDurationMinimum, blackoutDurationMaximum),
                Mathf.Max(blackoutDurationMinimum, blackoutDurationMaximum));
            _preparedGroup = true;
            _reservedGroup = selectedGroup;
            return true;
        }

        private bool HasEligibleLightGroup(in AbnormalContext context)
        {
            foreach (AbnormalLightGroup group in lightGroups)
            {
                if (group != null
                    && group.SelectionWeight > 0f
                    && group.Matches(context)
                    && TryGetEligibleCandidates(group, context, out _))
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryGetEligibleCandidates(
            AbnormalLightGroup group,
            in AbnormalContext context,
            out List<AbnormalLightGroup.LightCandidate> eligible)
        {
            eligible = new List<AbnormalLightGroup.LightCandidate>();
            if (group.Candidates == null)
            {
                return false;
            }

            foreach (AbnormalLightGroup.LightCandidate candidate in group.Candidates)
            {
                if (candidate == null
                    || candidate.protectedLight
                    || candidate.selectionWeight <= 0f
                    || (candidate.light == null && candidate.emissiveRenderer == null)
                    || (candidate.light != null && !candidate.light.gameObject.activeInHierarchy)
                    || (candidate.emissiveRenderer != null && !candidate.emissiveRenderer.gameObject.activeInHierarchy))
                {
                    continue;
                }

                Vector3 position = GetCandidatePosition(candidate);
                if (context.CurrentArea != null
                    && group.Area == null
                    && !context.CurrentArea.Contains(position))
                {
                    continue;
                }

                if (Vector3.Distance(position, context.PlayerPosition) > Mathf.Max(0f, maximumLightDistance))
                {
                    continue;
                }

                eligible.Add(candidate);
            }

            return eligible.Count > 0;
        }

        private bool TryChoosePattern(System.Random random, out FlickerPattern pattern)
        {
            float total = Mathf.Max(0f, unevenFlickerWeight)
                + Mathf.Max(0f, cascadeWeight)
                + Mathf.Max(0f, blackoutBeatWeight);
            if (total <= 0f)
            {
                pattern = default;
                return false;
            }

            float previousWeight = _hasPreviousPattern ? previousPatternMultiplier : 1f;
            float unevenWeight = _lastPattern == FlickerPattern.UnevenFlicker
                ? unevenFlickerWeight * previousWeight
                : unevenFlickerWeight;
            float cascadePatternWeight = _lastPattern == FlickerPattern.Cascade
                ? cascadeWeight * previousWeight
                : cascadeWeight;
            float blackoutWeight = _lastPattern == FlickerPattern.BlackoutBeat
                ? blackoutBeatWeight * previousWeight
                : blackoutBeatWeight;
            total = Mathf.Max(0f, unevenWeight) + Mathf.Max(0f, cascadePatternWeight) + Mathf.Max(0f, blackoutWeight);
            if (total <= 0f)
            {
                pattern = default;
                return false;
            }

            double roll = random.NextDouble() * total;
            if (roll < unevenWeight)
            {
                pattern = FlickerPattern.UnevenFlicker;
                return true;
            }

            roll -= unevenWeight;
            if (roll < cascadePatternWeight)
            {
                pattern = FlickerPattern.Cascade;
                return true;
            }

            pattern = FlickerPattern.BlackoutBeat;
            return true;
        }

        private IEnumerator LegacyFlickerRoutine()
        {
            SetLegacyOff();

            float halfPulse = pulseInterval * 0.5f;
            for (int index = 0; index < pulseCount; index++)
            {
                yield return new WaitForSeconds(halfPulse);
                SetLegacyOn();
                yield return new WaitForSeconds(halfPulse);
                SetLegacyOff();
            }

            _flickerRoutine = null;
        }

        private IEnumerator PreparedFlickerRoutine()
        {
            SetAllLights(false);
            switch (_preparedPattern)
            {
                case FlickerPattern.Cascade:
                    for (int index = 0; index < _activeLights.Count; index++)
                    {
                        SetLight(_activeLights[index], true);
                        yield return new WaitForSeconds(_preparedCascadeDelay);
                    }

                    SetAllLights(false);
                    break;
                case FlickerPattern.BlackoutBeat:
                    yield return new WaitForSeconds(_preparedBlackoutDuration);
                    RestoreStates(_activeLights);
                    break;
                default:
                    for (int index = 0; index < _preparedPulseCount; index++)
                    {
                        yield return new WaitForSeconds(_preparedInterval * 0.5f);
                        SetAllLights(true);
                        yield return new WaitForSeconds(_preparedInterval * 0.5f);
                        SetAllLights(false);
                    }

                    break;
            }

            _flickerRoutine = null;
        }

        private void ResolveTargets()
        {
            if (emissiveRenderer == null)
            {
                foreach (Renderer candidate in GetComponentsInChildren<Renderer>(true))
                {
                    if (candidate.transform.name == "CeilingLight")
                    {
                        emissiveRenderer = candidate;
                        break;
                    }
                }
            }

            if (emissiveRenderer == null)
            {
                emissiveRenderer = GetComponentInChildren<Renderer>(true);
            }

            if (targetLight == null && emissiveRenderer != null)
            {
                targetLight = emissiveRenderer.GetComponent<Light>();
                if (targetLight == null)
                {
                    targetLight = emissiveRenderer.gameObject.AddComponent<Light>();
                    targetLight.type = LightType.Point;
                    targetLight.range = createdLightRange;
                    targetLight.intensity = createdLightIntensity;
                    targetLight.color = createdLightColor;
                    targetLight.shadows = LightShadows.None;
                    targetLight.enabled = false;
                }
            }
        }

        private static RuntimeLightState CaptureState(Light light, Renderer renderer, int materialIndex)
        {
            if (light == null && renderer == null)
            {
                return null;
            }

            var state = new RuntimeLightState
            {
                light = light,
                emissiveRenderer = renderer,
                materialIndex = Mathf.Max(0, materialIndex),
                propertyBlock = renderer != null ? new MaterialPropertyBlock() : null
            };

            if (renderer != null)
            {
                Material[] materials = renderer.sharedMaterials;
                if (state.materialIndex >= materials.Length)
                {
                    state.materialIndex = 0;
                }

                if (materials.Length > 0
                    && materials[state.materialIndex] != null
                    && materials[state.materialIndex].HasProperty(EmissionColorId))
                {
                    state.initialEmissionColor = materials[state.materialIndex].GetColor(EmissionColorId);
                    state.hasEmissionColor = true;
                }
            }

            if (light != null)
            {
                state.initialLightEnabled = light.enabled;
                state.initialLightIntensity = light.intensity;
            }

            return state;
        }

        private void RestoreStates(IReadOnlyList<RuntimeLightState> states)
        {
            if (states == null)
            {
                return;
            }

            foreach (RuntimeLightState state in states)
            {
                RestoreState(state);
            }
        }

        private static void RestoreState(RuntimeLightState state)
        {
            if (state == null)
            {
                return;
            }

            if (state.hasEmissionColor && state.emissiveRenderer != null)
            {
                state.emissiveRenderer.GetPropertyBlock(state.propertyBlock, state.materialIndex);
                state.propertyBlock.SetColor(EmissionColorId, state.initialEmissionColor);
                state.emissiveRenderer.SetPropertyBlock(state.propertyBlock, state.materialIndex);
            }

            if (state.light != null)
            {
                state.light.enabled = state.initialLightEnabled;
                state.light.intensity = state.initialLightIntensity;
            }
        }

        private static void SetLight(RuntimeLightState state, bool enabled)
        {
            if (state == null)
            {
                return;
            }

            if (state.hasEmissionColor && state.emissiveRenderer != null)
            {
                state.emissiveRenderer.GetPropertyBlock(state.propertyBlock, state.materialIndex);
                state.propertyBlock.SetColor(EmissionColorId, enabled ? state.initialEmissionColor : Color.black);
                state.emissiveRenderer.SetPropertyBlock(state.propertyBlock, state.materialIndex);
            }

            if (state.light != null)
            {
                state.light.enabled = enabled;
                state.light.intensity = state.initialLightIntensity;
            }
        }

        private void SetAllLights(bool enabled)
        {
            if (_activeLights == null)
            {
                return;
            }

            foreach (RuntimeLightState state in _activeLights)
            {
                SetLight(state, enabled);
            }
        }

        private void SetLegacyOn() => SetLight(_legacyState, true);
        private void SetLegacyOff() => SetLight(_legacyState, false);

        private static Vector3 GetCandidatePosition(AbnormalLightGroup.LightCandidate candidate)
        {
            return candidate.light != null
                ? candidate.light.transform.position
                : candidate.emissiveRenderer.transform.position;
        }

        private static bool IsInFrontOfCamera(
            AbnormalLightGroup.LightCandidate candidate,
            in AbnormalContext context)
        {
            Vector3 offset = GetCandidatePosition(candidate) - context.CameraPosition;
            return offset.sqrMagnitude > 0.001f
                && Vector3.Dot(context.CameraForward.normalized, offset.normalized) > 0f;
        }
    }
}
