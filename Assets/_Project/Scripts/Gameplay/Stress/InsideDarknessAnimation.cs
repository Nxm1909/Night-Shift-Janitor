using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Prepares a bounded darkness situation from an authored region and light group.
    /// The region is context only; it never triggers the event by itself.
    /// </summary>
    public sealed class InsideDarknessAnimation : MonoBehaviour, ITriggerEventAnimation, IAbnormalPreparedPresentation
    {
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        public enum DarknessVariant
        {
            DimHold,
            PartialBlackout
        }

        [Serializable]
        public sealed class DarknessRegion
        {
            public string stableId = "DarknessRegion";
            public AbnormalArea area;
            public List<Bounds> bounds = new();
            public List<AbnormalLightGroup> lightGroups = new();
            [Min(2)] public int minimumAffectedLights = 2;
            [Range(0f, 1f)] public float minimumAffectedPercent = 0.5f;
            [Range(0f, 1f)] public float maximumAffectedPercent = 0.75f;

            public bool Contains(Transform owner, Vector3 worldPosition)
            {
                if (bounds == null || bounds.Count == 0)
                {
                    return area != null && area.Contains(worldPosition);
                }

                Vector3 localPosition = owner.InverseTransformPoint(worldPosition);
                foreach (Bounds bound in bounds)
                {
                    if (bound.Contains(localPosition))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        private sealed class RuntimeLightState
        {
            public Light light;
            public Renderer renderer;
            public int materialIndex;
            public MaterialPropertyBlock propertyBlock;
            public Color emissionColor;
            public bool hasEmissionColor;
            public bool initialEnabled;
            public float initialIntensity;
        }

        [SerializeField] private List<DarknessRegion> darknessRegions = new();
        [SerializeField, Min(0.01f)] private float rampDurationMinimum = 0.4f;
        [SerializeField, Min(0.01f)] private float rampDurationMaximum = 0.8f;
        [SerializeField, Range(0f, 1f)] private float dimIntensityMinimum = 0.15f;
        [SerializeField, Range(0f, 1f)] private float dimIntensityMaximum = 0.30f;
        [SerializeField, Min(0f)] private float dimHoldWeight = 1f;
        [SerializeField, Min(0f)] private float partialBlackoutWeight = 1f;
        [SerializeField, Range(0f, 1f)] private float recentGroupMultiplier = 0.5f;

        private DarknessRegion _lastRegion;
        private AbnormalLightGroup _lastGroup;
        private DarknessRegion _preparedRegion;
        private DarknessVariant _preparedVariant;
        private float _preparedDimMultiplier;
        private float _preparedRampDuration;
        private List<RuntimeLightState> _preparedStates;
        private List<RuntimeLightState> _activeStates;
        private AbnormalLightGroup _reservedGroup;
        private Coroutine _darknessRoutine;
        private bool _prepared;

        public IReadOnlyList<DarknessRegion> DarknessRegions => darknessRegions;
        public DarknessRegion ActiveRegion => _preparedRegion ?? _lastRegion;
        public bool IsResetComplete => _darknessRoutine == null;

        private void OnDisable()
        {
            ResetToInitialState();
            ClearPreparedState();
            _lastRegion = null;
        }

        public void Play()
        {
            // Director-managed play goes through TryPrepare/TryPlayPrepared so that
            // a region and a safe light set are selected before any visual changes.
        }

        public bool CanResetNow() => true;

        public bool HasCandidates(in AbnormalContext context)
        {
            return TryFindRegion(context.PlayerPosition, context.CurrentArea, out DarknessRegion region)
                && HasEligibleGroup(region, context);
        }

        public bool TryPrepare(in AbnormalContext context, System.Random random)
        {
            ClearPreparedState();
            if (random == null
                || !TryFindRegion(context.PlayerPosition, context.CurrentArea, out DarknessRegion region)
                || !TryChooseGroup(region, context, random, out AbnormalLightGroup group)
                || !TryCollectLights(group, out List<AbnormalLightGroup.LightCandidate> candidates))
            {
                return false;
            }

            int minimum = Mathf.Max(2, region.minimumAffectedLights);
            if (candidates.Count < minimum)
            {
                return false;
            }

            float minimumPercent = Mathf.Clamp01(Mathf.Min(region.minimumAffectedPercent, region.maximumAffectedPercent));
            float maximumPercent = Mathf.Clamp01(Mathf.Max(region.minimumAffectedPercent, region.maximumAffectedPercent));
            float selectedPercent = AbnormalRandomSelection.Range(random, minimumPercent, maximumPercent);
            int quantity = Mathf.Clamp(
                Mathf.CeilToInt(candidates.Count * selectedPercent),
                minimum,
                candidates.Count);
            var selected = new List<AbnormalLightGroup.LightCandidate>(quantity);
            while (selected.Count < quantity && candidates.Count > 0)
            {
                AbnormalLightGroup.LightCandidate candidate = AbnormalRandomSelection.ChooseWeighted(
                    candidates,
                    item => item.selectionWeight,
                    random);
                if (candidate == null)
                {
                    break;
                }

                selected.Add(candidate);
                candidates.Remove(candidate);
            }

            if (selected.Count != quantity || !TryChooseVariant(random, out DarknessVariant variant))
            {
                return false;
            }

            var states = new List<RuntimeLightState>(selected.Count);
            foreach (AbnormalLightGroup.LightCandidate candidate in selected)
            {
                RuntimeLightState state = CaptureState(candidate);
                if (state == null || (!state.hasEmissionColor && state.light == null))
                {
                    return false;
                }

                states.Add(state);
            }

            if (!group.TryReserve())
            {
                return false;
            }

            _reservedGroup = group;
            _preparedRegion = region;
            _preparedVariant = variant;
            _preparedDimMultiplier = AbnormalRandomSelection.Range(
                random,
                Mathf.Min(dimIntensityMinimum, dimIntensityMaximum),
                Mathf.Max(dimIntensityMinimum, dimIntensityMaximum));
            _preparedRampDuration = AbnormalRandomSelection.Range(
                random,
                Mathf.Min(rampDurationMinimum, rampDurationMaximum),
                Mathf.Max(rampDurationMinimum, rampDurationMaximum));
            _preparedStates = states;
            _prepared = true;
            return true;
        }

        public bool TryPlayPrepared()
        {
            if (!_prepared || _preparedStates == null || _preparedStates.Count == 0)
            {
                return false;
            }

            _activeStates = new List<RuntimeLightState>(_preparedStates);
            _lastRegion = _preparedRegion;
            _lastGroup = _reservedGroup;
            _prepared = false;
            _darknessRoutine = StartCoroutine(DarknessRoutine());
            return _darknessRoutine != null;
        }

        public void ClearPreparedState()
        {
            if (_prepared && _preparedStates != null)
            {
                RestoreStates(_preparedStates);
            }

            _prepared = false;
            _preparedRegion = null;
            _preparedStates = null;
            _reservedGroup?.Release();
            _reservedGroup = null;
        }

        public void ResetToInitialState()
        {
            if (_darknessRoutine != null)
            {
                StopCoroutine(_darknessRoutine);
                _darknessRoutine = null;
            }

            RestoreStates(_activeStates);
            RestoreStates(_preparedStates);
            _activeStates = null;
            _lastRegion = null;
        }

        public void SetPaused(bool paused)
        {
            // Darkness uses scaled Time.deltaTime, so pausing the game naturally
            // pauses the ramp without losing the selected region or snapshots.
        }

        public bool ContainsAffectedPosition(Vector3 worldPosition)
        {
            DarknessRegion region = _lastRegion;
            return region != null && region.Contains(transform, worldPosition);
        }

        private void OnDrawGizmosSelected()
        {
            if (darknessRegions == null)
            {
                return;
            }

            Gizmos.color = new Color(0.15f, 0.1f, 0.35f, 0.45f);
            Matrix4x4 previous = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;
            foreach (DarknessRegion region in darknessRegions)
            {
                if (region?.bounds == null)
                {
                    continue;
                }

                foreach (Bounds bound in region.bounds)
                {
                    Gizmos.DrawWireCube(bound.center, bound.size);
                }
            }

            Gizmos.matrix = previous;
        }

        private IEnumerator DarknessRoutine()
        {
            float duration = Mathf.Max(0.01f, _preparedRampDuration);
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                ApplyCurrentState(Mathf.Clamp01(elapsed / duration));
                yield return null;
            }

            ApplyCurrentState(1f);
            while (true)
            {
                yield return null;
            }
        }

        private void ApplyCurrentState(float progress)
        {
            if (_activeStates == null)
            {
                return;
            }

            foreach (RuntimeLightState state in _activeStates)
            {
                if (state == null)
                {
                    continue;
                }

                float multiplier = _preparedVariant == DarknessVariant.DimHold
                    ? Mathf.Lerp(1f, _preparedDimMultiplier, progress)
                    : Mathf.Lerp(1f, 0f, progress);
                if (state.hasEmissionColor && state.renderer != null)
                {
                    state.renderer.GetPropertyBlock(state.propertyBlock, state.materialIndex);
                    state.propertyBlock.SetColor(EmissionColorId, state.emissionColor * multiplier);
                    state.renderer.SetPropertyBlock(state.propertyBlock, state.materialIndex);
                }

                if (state.light != null)
                {
                    state.light.enabled = _preparedVariant == DarknessVariant.PartialBlackout
                        ? progress < 1f || state.initialEnabled
                        : state.initialEnabled;
                    state.light.intensity = state.initialIntensity * multiplier;
                }
            }
        }

        private bool TryFindRegion(Vector3 playerPosition, AbnormalArea currentArea, out DarknessRegion result)
        {
            result = null;
            if (darknessRegions == null)
            {
                return false;
            }

            foreach (DarknessRegion candidate in darknessRegions)
            {
                if (candidate == null
                    || (candidate.area != null && candidate.area != currentArea)
                    || !candidate.Contains(transform, playerPosition))
                {
                    continue;
                }

                result = candidate;
                return true;
            }

            return false;
        }

        private bool HasEligibleGroup(DarknessRegion region, in AbnormalContext context)
        {
            if (region.lightGroups == null)
            {
                return false;
            }

            foreach (AbnormalLightGroup group in region.lightGroups)
            {
                if (group != null && group.Matches(context) && TryCollectLights(group, out List<AbnormalLightGroup.LightCandidate> candidates)
                    && candidates.Count >= Mathf.Max(2, region.minimumAffectedLights))
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryChooseGroup(
            DarknessRegion region,
            in AbnormalContext context,
            System.Random random,
            out AbnormalLightGroup result)
        {
            var eligible = new List<AbnormalLightGroup>();
            if (region == null || region.lightGroups == null)
            {
                result = null;
                return false;
            }

            foreach (AbnormalLightGroup group in region.lightGroups)
            {
                if (group != null
                    && group.SelectionWeight > 0f
                    && group.Matches(context)
                    && TryCollectLights(group, out List<AbnormalLightGroup.LightCandidate> candidates)
                    && candidates.Count >= Mathf.Max(2, region.minimumAffectedLights))
                {
                    eligible.Add(group);
                }
            }

            result = AbnormalRandomSelection.ChooseWeighted(
                eligible,
                group => group.SelectionWeight * (group == _lastGroup ? recentGroupMultiplier : 1f),
                random);
            return result != null;
        }

        private bool TryCollectLights(AbnormalLightGroup group, out List<AbnormalLightGroup.LightCandidate> result)
        {
            result = new List<AbnormalLightGroup.LightCandidate>();
            if (group == null || group.Candidates == null)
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

                result.Add(candidate);
            }

            return result.Count > 0;
        }

        private bool TryChooseVariant(System.Random random, out DarknessVariant variant)
        {
            float dimWeight = Mathf.Max(0f, dimHoldWeight);
            float blackoutWeight = Mathf.Max(0f, partialBlackoutWeight);
            float total = dimWeight + blackoutWeight;
            if (total <= 0f)
            {
                variant = default;
                return false;
            }

            variant = random.NextDouble() * total < dimWeight
                ? DarknessVariant.DimHold
                : DarknessVariant.PartialBlackout;
            return true;
        }

        private static RuntimeLightState CaptureState(AbnormalLightGroup.LightCandidate candidate)
        {
            if (candidate == null || (candidate.light == null && candidate.emissiveRenderer == null))
            {
                return null;
            }

            var state = new RuntimeLightState
            {
                light = candidate.light,
                renderer = candidate.emissiveRenderer,
                materialIndex = Mathf.Max(0, candidate.materialIndex),
                propertyBlock = candidate.emissiveRenderer != null ? new MaterialPropertyBlock() : null
            };

            if (state.renderer != null)
            {
                Material[] materials = state.renderer.sharedMaterials;
                if (state.materialIndex >= materials.Length)
                {
                    state.materialIndex = 0;
                }

                if (materials.Length > 0
                    && materials[state.materialIndex] != null
                    && materials[state.materialIndex].HasProperty(EmissionColorId))
                {
                    state.emissionColor = materials[state.materialIndex].GetColor(EmissionColorId);
                    state.hasEmissionColor = true;
                }
            }

            if (state.light != null)
            {
                state.initialEnabled = state.light.enabled;
                state.initialIntensity = state.light.intensity;
            }

            return state;
        }

        private static void RestoreStates(IReadOnlyList<RuntimeLightState> states)
        {
            if (states == null)
            {
                return;
            }

            foreach (RuntimeLightState state in states)
            {
                if (state == null)
                {
                    continue;
                }

                if (state.hasEmissionColor && state.renderer != null)
                {
                    state.renderer.GetPropertyBlock(state.propertyBlock, state.materialIndex);
                    state.propertyBlock.SetColor(EmissionColorId, state.emissionColor);
                    state.renderer.SetPropertyBlock(state.propertyBlock, state.materialIndex);
                }

                if (state.light != null)
                {
                    state.light.enabled = state.initialEnabled;
                    state.light.intensity = state.initialIntensity;
                }
            }
        }
    }
}
