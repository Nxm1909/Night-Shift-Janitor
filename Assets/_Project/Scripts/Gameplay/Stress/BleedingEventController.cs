using System;
using System.Collections;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.Gameplay.Stress
{
    public enum BleedingDripVariant
    {
        SingleDrip,
        RepeatingDrip
    }

    /// <summary>
    /// Owns the bleeding event's local timing, visuals, stress ticks, and HUD fade.
    /// </summary>
    public sealed class BleedingEventController : MonoBehaviour, ITriggerEventAnimation, IAbnormalPreparedPresentation
    {
        private static readonly Color SurfaceGizmoColor = new(0.7f, 0.3f, 1f, 0.8f);
        private static readonly Color LandingGizmoColor = new(0.2f, 1f, 0.35f, 0.8f);
        private static readonly Color DirectionGizmoColor = new(1f, 0.65f, 0.1f, 0.9f);

        [Header("References")]
        [SerializeField] private StressSystem stressSystem;
        [SerializeField] private StressEventDefinition initialStressDefinition;
        [SerializeField] private StressEventDefinition escalatedStressDefinition;
        [SerializeField] private Collider ceilingSurface;
        [SerializeField] private Collider landingSurface;
        [SerializeField] private SpriteRenderer ceilingBlood;
        [SerializeField] private SpriteRenderer fallingBlood;
        [SerializeField] private BleedingFloorStain floorStain;
        [SerializeField] private CanvasGroup screenOverlay;
        [SerializeField] private Image overlayEdgeLayer;
        [SerializeField] private Image overlayInnerLayer;

        private Image _mainOverlayImage;
        private BleedingFloorStain _observedStain;

        [Header("Prepared Surface Regions")]
        [SerializeField] private List<SurfaceRegion> surfaceRegions = new();

        [Header("Entry and fall")]
        [SerializeField, Min(0f)] private float entryDelay = 1f;
        [SerializeField, Min(0.01f)] private float fallDuration = 0.5f;
        [Tooltip("Signed camera-forward offset: positive places the drop in front, negative places it behind.")]
        [SerializeField] private float frontOffset = 1.5f;
        [Tooltip("Signed offset along the ceiling hit normal: negative moves opposite the normal.")]
        [SerializeField] private float ceilingClearance = 0.01f;
        [Tooltip("Signed world-Y offset: positive moves above the floor, negative moves below it.")]
        [SerializeField] private float floorClearance = 0.01f;
        [Tooltip("When enabled, visual blood drops repeat while the event session remains active.")]
        [SerializeField] private bool repeatDrops;
        [Tooltip("Seconds between the impact of one drop and the start of the next drop.")]
        [SerializeField, Min(0.05f)] private float dropInterval = 5f;

        [Header("Controlled Variation")]
        [SerializeField] private bool useControlledVariation = true;
        [SerializeField, Min(0f)] private float singleDripWeight = 1f;
        [SerializeField, Min(0f)] private float repeatingDripWeight = 1f;
        [SerializeField, Min(0f)] private float forwardOffsetMinimum = 1f;
        [SerializeField, Min(0f)] private float forwardOffsetMaximum = 1.8f;
        [SerializeField] private float lateralOffsetMinimum = -0.4f;
        [SerializeField] private float lateralOffsetMaximum = 0.4f;
        [SerializeField, Min(0.05f)] private float dropIntervalMinimum = 1.8f;
        [SerializeField, Min(0.05f)] private float dropIntervalMaximum = 2.8f;

        [Header("Escalation and overlay")]
        [SerializeField, Min(0f)] private float escalationTime = 15f;
        [SerializeField, Min(0f)] private float fullOverlayTime = 30f;
        [SerializeField, Min(0.01f)] private float exitFadeDuration = 1f;
        [SerializeField, Min(0f)] private float cooldownDuration = 45f;

        private Coroutine _sessionRoutine;
        private Coroutine _stressRoutine;
        private Coroutine _overlayRoutine;
        private Coroutine _fadeRoutine;
        private Coroutine _visualRoutine;
        private Coroutine _repeatDropRoutine;
        private PlayerController _activePlayer;
        private int _sessionVersion;
        private float _sessionStartedAt;
        private float _cooldownEndsAt;
        private bool _sessionActive;
        private bool _prepared;
        private SurfaceRegion _preparedRegion;
        private DropPose _preparedPose;
        private PlayerController _preparedPlayer;
        private BleedingDripVariant _preparedVariant;
        private float _preparedForwardOffset;
        private float _preparedLateralOffset;
        private float _preparedDropInterval;
        private System.Random _preparedRandom;
        private AbnormalContext _preparedContext;
        private SurfaceRegion _activeRegion;
        private BleedingDripVariant _activeVariant;
        private float _activeForwardOffset;
        private float _activeLateralOffset;
        private float _activeDropInterval;
        private System.Random _activeRandom;
        private AbnormalContext _activeContext;

        public bool IsSessionActive => _sessionActive;
        public float CooldownRemaining => Mathf.Max(0f, _cooldownEndsAt - Time.time);
        public float OverlayAlpha => screenOverlay != null ? screenOverlay.alpha : 0f;
        public bool IsResetComplete => !_sessionActive
            && _sessionRoutine == null
            && _stressRoutine == null
            && _overlayRoutine == null
            && _visualRoutine == null
            && _repeatDropRoutine == null
            && _fadeRoutine == null;
        public bool IsPrepared => _prepared;
        public string PreparedRegionId => _preparedRegion != null ? _preparedRegion.StableId : string.Empty;
        public BleedingDripVariant PreparedVariant => _preparedVariant;
        public float PreparedForwardOffset => _preparedForwardOffset;
        public float PreparedLateralOffset => _preparedLateralOffset;
        public float PreparedDropInterval => _preparedDropInterval;
        public Vector3 PreparedFloorPosition => _preparedPose.floorPosition;

        [Serializable]
        public sealed class SurfaceRegion
        {
            [SerializeField] private string stableId = "BleedingSurface";
            [SerializeField] private AbnormalArea area;
            [SerializeField] private Collider ceilingCollider;
            [SerializeField] private Collider floorCollider;
            [SerializeField] private Bounds allowedBounds;
            [SerializeField, Min(0f)] private float selectionWeight = 1f;

            public string StableId => stableId;
            public AbnormalArea Area => area;
            public Collider CeilingCollider => ceilingCollider;
            public Collider FloorCollider => floorCollider;
            public Bounds AllowedBounds => allowedBounds;
            public float SelectionWeight => selectionWeight;

            public bool HasReferences => ceilingCollider != null && floorCollider != null && selectionWeight > 0f;
        }

        private void OnDrawGizmosSelected()
        {
            Color previousColor = Gizmos.color;
            Matrix4x4 previousMatrix = Gizmos.matrix;

            DrawColliderGizmo(ceilingSurface, SurfaceGizmoColor);
            DrawColliderGizmo(landingSurface, LandingGizmoColor);

            if (surfaceRegions != null)
            {
                Gizmos.color = new Color(0.85f, 0.2f, 1f, 0.65f);
                foreach (SurfaceRegion region in surfaceRegions)
                {
                    if (region == null || region.AllowedBounds.size.sqrMagnitude < 0.0001f)
                    {
                        continue;
                    }

                    Gizmos.DrawWireCube(region.AllowedBounds.center, region.AllowedBounds.size);
                }
            }

            Vector3 origin = transform.position;
            Vector3 direction = transform.forward;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
            {
                direction = Vector3.forward;
            }

            Vector3 target = origin + direction.normalized * frontOffset;
            Gizmos.color = DirectionGizmoColor;
            Gizmos.DrawLine(origin, target);
            Gizmos.DrawWireSphere(target, 0.08f);

            Gizmos.color = previousColor;
            Gizmos.matrix = previousMatrix;
        }

        private static void DrawColliderGizmo(Collider collider, Color color)
        {
            if (collider == null)
            {
                return;
            }

            Gizmos.color = color;
            Gizmos.matrix = Matrix4x4.identity;
            Gizmos.DrawWireCube(collider.bounds.center, collider.bounds.size);
        }

        private void Awake()
        {
            BindStainCleanup();
            if (stressSystem == null)
            {
                stressSystem = NightShiftJanitor.Core.SceneLookup.Find<StressSystem>();
            }

            HideDropVisuals();
            if (floorStain != null)
            {
                floorStain.ClearStain();
            }

            if (screenOverlay != null)
            {
                screenOverlay.alpha = 0f;
                screenOverlay.interactable = false;
                screenOverlay.blocksRaycasts = false;
            }
            ResolveOverlayImages();
            ResetOverlayImages();
        }

        private void OnDisable()
        {
            if (_observedStain != null) _observedStain.Cleaned -= HandleStainCleaned;
            _observedStain = null;
            _sessionActive = false;
            _activePlayer = null;
            _sessionVersion++;
            StopSessionCoroutines();
            StopFadeRoutine();
            ClearPreparedState();
            ClearActiveVariationState();
            HideDropVisuals();
            if (screenOverlay != null)
            {
                screenOverlay.alpha = 0f;
            }
            ResetOverlayImages();
        }

        private void OnEnable() => BindStainCleanup();

        private void BindStainCleanup()
        {
            if (_observedStain == floorStain) return;
            if (_observedStain != null) _observedStain.Cleaned -= HandleStainCleaned;
            _observedStain = floorStain;
            if (_observedStain != null) _observedStain.Cleaned += HandleStainCleaned;
        }

        private void HandleStainCleaned()
        {
            AbnormalEvent abnormal = GetComponent<AbnormalEvent>();
            if (abnormal != null && abnormal.IsActive) abnormal.Stop();
            ResetTransientState();
            _cooldownEndsAt = Mathf.Max(_cooldownEndsAt, Time.time + cooldownDuration);
        }

        private void OnValidate()
        {
            entryDelay = Mathf.Max(0f, entryDelay);
            fallDuration = Mathf.Max(0.01f, fallDuration);
            dropInterval = Mathf.Max(0.05f, dropInterval);
            escalationTime = Mathf.Max(0f, escalationTime);
            fullOverlayTime = Mathf.Max(escalationTime, fullOverlayTime);
            exitFadeDuration = Mathf.Max(0.01f, exitFadeDuration);
            cooldownDuration = Mathf.Max(0f, cooldownDuration);
            singleDripWeight = Mathf.Max(0f, singleDripWeight);
            repeatingDripWeight = Mathf.Max(0f, repeatingDripWeight);
            forwardOffsetMinimum = Mathf.Max(0f, forwardOffsetMinimum);
            forwardOffsetMaximum = Mathf.Max(forwardOffsetMinimum, forwardOffsetMaximum);
            dropIntervalMinimum = Mathf.Max(0.05f, dropIntervalMinimum);
            dropIntervalMaximum = Mathf.Max(dropIntervalMinimum, dropIntervalMaximum);
        }

        public void Enter(PlayerController player)
        {
            if (player == null || _sessionActive || CooldownRemaining > 0f)
            {
                return;
            }

            BeginSession(player, true, true);
        }

        public void Play()
        {
            PlayerController player = NightShiftJanitor.Core.SceneLookup.Find<PlayerController>();
            if (player != null)
            {
                BeginSession(player, true, true);
            }
        }

        public void ResetToInitialState()
        {
            _sessionActive = false;
            _activePlayer = null;
            _sessionVersion++;
            StopSessionCoroutines();
            ClearPreparedState();
            ClearActiveVariationState();
            HideDropVisuals();
            FadeOverlayTo(0f, exitFadeDuration);
        }

        public bool CanResetNow() => !_sessionActive || floorStain == null || floorStain.IsCleanedThisActivation;

        public bool HasCandidates(in AbnormalContext context)
        {
            if (_sessionActive || CooldownRemaining > 0f)
            {
                return false;
            }

            if (surfaceRegions != null && surfaceRegions.Count > 0)
            {
                foreach (SurfaceRegion region in surfaceRegions)
                {
                    if (IsRegionEligible(region, context))
                    {
                        return true;
                    }
                }

                return false;
            }

            return ceilingSurface != null && landingSurface != null;
        }

        public bool TryPrepare(in AbnormalContext context, System.Random random)
        {
            ClearPreparedState();
            PlayerController player = NightShiftJanitor.Core.SceneLookup.Find<PlayerController>();
            if (player == null || random == null)
            {
                return false;
            }

            List<SurfaceRegion> candidates = new();
            if (surfaceRegions != null && surfaceRegions.Count > 0)
            {
                foreach (SurfaceRegion region in surfaceRegions)
                {
                    if (IsRegionEligible(region, context))
                    {
                        candidates.Add(region);
                    }
                }
            }

            SurfaceRegion selected = candidates.Count > 0
                ? AbnormalRandomSelection.ChooseWeighted(candidates, region => region.SelectionWeight, random)
                : null;
            if (selected != null)
            {
                BleedingDripVariant variant = useControlledVariation
                    ? ChooseVariant(random)
                    : (repeatDrops ? BleedingDripVariant.RepeatingDrip : BleedingDripVariant.SingleDrip);
                float forwardOffset = useControlledVariation
                    ? SampleRange(random, forwardOffsetMinimum, forwardOffsetMaximum)
                    : frontOffset;
                float lateralOffset = useControlledVariation
                    ? SampleRange(random, lateralOffsetMinimum, lateralOffsetMaximum)
                    : 0f;
                float interval = useControlledVariation
                    ? SampleRange(random, dropIntervalMinimum, dropIntervalMaximum)
                    : dropInterval;
                DropPose pose;
                bool resolved = context.HasPlacementAnchor
                    ? TryResolveTaskPlacement(player, selected, context, random, out pose)
                    : TryResolveDropPoint(
                        player,
                        selected.CeilingCollider,
                        selected.FloorCollider,
                        selected.AllowedBounds,
                        forwardOffset,
                        lateralOffset,
                        out pose,
                        false);
                if (!resolved)
                {
                    return false;
                }

                _preparedPlayer = player;
                _preparedRegion = selected;
                _preparedPose = pose;
                _prepared = true;
                _preparedVariant = variant;
                _preparedForwardOffset = forwardOffset;
                _preparedLateralOffset = lateralOffset;
                _preparedDropInterval = interval;
                _preparedRandom = random;
                _preparedContext = context;
                return true;
            }

            if (surfaceRegions != null && surfaceRegions.Count > 0)
            {
                return false;
            }

            if (!TryResolveDropPoint(
                    player,
                    ceilingSurface,
                    landingSurface,
                    null,
                    frontOffset,
                    0f,
                    out DropPose legacyPose,
                    true))
            {
                return false;
            }

            _preparedPlayer = player;
            _preparedPose = legacyPose;
            _prepared = true;
            _preparedVariant = repeatDrops ? BleedingDripVariant.RepeatingDrip : BleedingDripVariant.SingleDrip;
            _preparedForwardOffset = frontOffset;
            _preparedLateralOffset = 0f;
            _preparedDropInterval = dropInterval;
            _preparedRandom = null;
            _preparedContext = context;
            return true;
        }

        public bool TryPlayPrepared()
        {
            if (!_prepared || _preparedPlayer == null)
            {
                return false;
            }

            PlayerController player = _preparedPlayer;
            DropPose pose = _preparedPose;
            SurfaceRegion region = _preparedRegion;
            BleedingDripVariant variant = _preparedVariant;
            float forwardOffset = _preparedForwardOffset;
            float lateralOffset = _preparedLateralOffset;
            float interval = _preparedDropInterval;
            System.Random random = _preparedRandom;
            AbnormalContext context = _preparedContext;
            if (context.HasPlacementAnchor
                && (region == null
                    || !TryResolveDropPointAtSample(
                        player,
                        region.CeilingCollider,
                        region.FloorCollider,
                        region.AllowedBounds,
                        pose.floorPosition,
                        region.Area,
                        context,
                        out pose,
                        false)))
            {
                ClearPreparedState();
                return false;
            }

            ClearPreparedState();
            BeginPreparedSession(player, pose, region, variant, forwardOffset, lateralOffset, interval, random, true, context);
            return _sessionActive;
        }

        public void ClearPreparedState()
        {
            _prepared = false;
            _preparedRegion = null;
            _preparedPlayer = null;
            _preparedPose = default;
            _preparedVariant = BleedingDripVariant.SingleDrip;
            _preparedForwardOffset = 0f;
            _preparedLateralOffset = 0f;
            _preparedDropInterval = 0f;
            _preparedRandom = null;
            _preparedContext = default;
        }

        public void SetPaused(bool paused)
        {
            // Bleeding timelines use scaled time and therefore pause with the shift clock.
        }

        public void Exit()
        {
            // Leaving the trigger cannot clean an existing blood source.
            if (floorStain != null && floorStain.IsVisible && !floorStain.IsCleanedThisActivation) return;
            if (!_sessionActive)
            {
                return;
            }

            _sessionActive = false;
            _activePlayer = null;
            _sessionVersion++;
            StopSessionCoroutines();
            HideDropVisuals();
            ClearActiveVariationState();
            FadeOverlayTo(0f, exitFadeDuration);
            _cooldownEndsAt = Mathf.Max(_cooldownEndsAt, Time.time + Mathf.Max(0f, cooldownDuration));
        }

        /// <summary>
        /// Preview the complete visual timeline without stress, cooldown, or a player trigger.
        /// </summary>
        public void PlayVisualOnly()
        {
            PlayVisualOnly(NightShiftJanitor.Core.SceneLookup.Find<PlayerController>());
        }

        public void PlayVisualOnly(PlayerController player)
        {
            ResetTransientState();
            floorStain?.BeginActivation(false);
            _activeVariant = repeatDrops ? BleedingDripVariant.RepeatingDrip : BleedingDripVariant.SingleDrip;
            _activeForwardOffset = frontOffset;
            _activeLateralOffset = 0f;
            _activeDropInterval = dropInterval;
            int version = ++_sessionVersion;
            _visualRoutine = StartCoroutine(RunSession(player, version, false, false, default, entryDelay));
        }

        /// <summary>
        /// Starts a full event from the Inspector while bypassing the time-only cooldown.
        /// </summary>
        public void StartFullEventForDebug()
        {
            ResetEventForDebug();
            PlayerController player = NightShiftJanitor.Core.SceneLookup.Find<PlayerController>();
            if (player == null)
            {
                Debug.LogWarning($"[{nameof(BleedingEventController)}] '{name}' could not find a PlayerController for the debug event.", this);
                return;
            }

            BeginSession(player, true, false);
        }

        /// <summary>
        /// Stops the event, clears the cooldown, and hides the debug stain so the event can be replayed.
        /// </summary>
        public void ResetEventForDebug()
        {
            ResetTransientState();
            ClearPreparedState();
            _cooldownEndsAt = 0f;
            if (floorStain != null)
            {
                floorStain.ClearStain();
            }
        }

        private void BeginSession(PlayerController player, bool applyStress, bool respectCooldown)
        {
            if (respectCooldown && CooldownRemaining > 0f)
            {
                return;
            }

            ResetTransientState();
            floorStain?.BeginActivation(applyStress);
            _sessionActive = true;
            _activePlayer = player;
            _sessionStartedAt = Time.time;
            int version = ++_sessionVersion;
            _activeRegion = null;
            _activeVariant = repeatDrops ? BleedingDripVariant.RepeatingDrip : BleedingDripVariant.SingleDrip;
            _activeForwardOffset = frontOffset;
            _activeLateralOffset = 0f;
            _activeDropInterval = dropInterval;
            _activeRandom = null;
            _activeContext = default;
            _sessionRoutine = StartCoroutine(RunSession(player, version, applyStress, false, default, entryDelay));
        }

        private void BeginPreparedSession(
            PlayerController player,
            DropPose pose,
            SurfaceRegion region,
            BleedingDripVariant variant,
            float forwardOffset,
            float lateralOffset,
            float interval,
            System.Random random,
            bool applyStress,
            in AbnormalContext context)
        {
            ResetTransientState();
            floorStain?.BeginActivation(applyStress);
            _sessionActive = true;
            _activePlayer = player;
            _sessionStartedAt = Time.time;
            _activeRegion = region;
            _activeVariant = variant;
            _activeForwardOffset = forwardOffset;
            _activeLateralOffset = lateralOffset;
            _activeDropInterval = interval;
            _activeRandom = random;
            _activeContext = context;
            int version = ++_sessionVersion;
            float startDelay = context.SkipPresentationEntryDelay ? 0f : entryDelay;
            _sessionRoutine = StartCoroutine(RunSession(player, version, applyStress, true, pose, startDelay));
        }

        private IEnumerator RunSession(
            PlayerController player,
            int version,
            bool applyStress,
            bool usePreparedPose,
            DropPose preparedPose,
            float startDelay)
        {
            if (startDelay > 0f)
            {
                yield return WaitForSecondsOrCancel(startDelay, version);
            }
            if (!IsVersionActive(version))
            {
                yield break;
            }

            DropPose pose = preparedPose;
            if (!usePreparedPose
                && !TryResolveDropPoint(
                    player,
                    ceilingSurface,
                    landingSurface,
                    null,
                    _activeForwardOffset,
                    _activeLateralOffset,
                    out pose,
                    true))
            {
                _sessionActive = false;
                _activePlayer = null;
                _sessionRoutine = null;
                yield break;
            }

            ShowCeilingAndFalling(pose);
            float impactAt = Time.time + Mathf.Max(0.01f, fallDuration);
            float durationSeconds = Mathf.Max(0.01f, fallDuration);
            float elapsed = 0f;
            while (IsVersionActive(version) && elapsed < durationSeconds)
            {
                float normalized = Mathf.Clamp01(elapsed / durationSeconds);
                if (fallingBlood != null)
                {
                    fallingBlood.transform.position = Vector3.Lerp(pose.ceilingPosition, pose.floorPosition, normalized);
                }

                elapsed += Time.deltaTime;
                yield return null;
            }

            if (!IsVersionActive(version))
            {
                yield break;
            }

            HideFallingVisual();
            if (fallingBlood != null)
            {
                fallingBlood.transform.position = pose.floorPosition;
            }
            if (floorStain != null)
            {
                floorStain.ShowAt(pose.floorPosition, pose.floorRotation);
            }

            if (applyStress)
            {
                _stressRoutine = StartCoroutine(StressTimeline(version, _sessionStartedAt, impactAt));
            }

            _overlayRoutine = StartCoroutine(OverlayTimeline(version, _sessionStartedAt));
            _repeatDropRoutine = StartCoroutine(RepeatDrops(pose, version));
            _sessionRoutine = null;
        }

        private IEnumerator RepeatDrops(DropPose pose, int version)
        {
            while (IsVersionActive(version))
            {
                yield return WaitForSecondsOrCancel(Mathf.Max(0.05f, _activeDropInterval), version);
                if (!IsVersionActive(version))
                {
                    yield break;
                }

                if (floorStain != null && floorStain.IsCleanedThisActivation)
                {
                    _repeatDropRoutine = null;
                    yield break;
                }

                // Continue dripping onto this same stain; do not relocate it beneath a moving player.
                DropPose nextPose = pose;

                ShowCeilingAndFalling(nextPose);
                float durationSeconds = Mathf.Max(0.01f, fallDuration);
                float elapsed = 0f;
                while (IsVersionActive(version) && elapsed < durationSeconds)
                {
                    float normalized = Mathf.Clamp01(elapsed / durationSeconds);
                    if (fallingBlood != null)
                    {
                        fallingBlood.transform.position = Vector3.Lerp(nextPose.ceilingPosition, nextPose.floorPosition, normalized);
                    }

                    elapsed += Time.deltaTime;
                    yield return null;
                }

                if (!IsVersionActive(version))
                {
                    yield break;
                }

                HideFallingVisual();
                if (fallingBlood != null)
                {
                    fallingBlood.transform.position = nextPose.floorPosition;
                }

                // The first impact owns the stain. Repeated impacts must not reset its hold-to-clean scale.

                if (floorStain != null && !floorStain.IsVisible)
                {
                    // Cleaning ends repeated visible drops for this activation.
                    _repeatDropRoutine = null;
                    yield break;
                }
            }
        }

        private bool TryResolveRepeatDrop(PlayerController player, SurfaceRegion region, out DropPose pose)
        {
            pose = default;
            if (player == null || region == null || !IsSurfaceRegionStillValid(player, region))
            {
                return false;
            }

            if (_activeContext.HasPlacementAnchor)
            {
                return TryResolveTaskPlacement(player, region, _activeContext, _activeRandom, out pose);
            }

            float forwardOffset = SampleRange(_activeRandom, forwardOffsetMinimum, forwardOffsetMaximum);
            float lateralOffset = SampleRange(_activeRandom, lateralOffsetMinimum, lateralOffsetMaximum);
            return TryResolveDropPoint(
                player,
                region.CeilingCollider,
                region.FloorCollider,
                region.AllowedBounds,
                forwardOffset,
                lateralOffset,
                out pose,
                false);
        }

        private bool IsSurfaceRegionStillValid(PlayerController player, SurfaceRegion region)
        {
            return region.HasReferences
                && (_activeContext.HasPlacementAnchor
                    ? region.Area != null
                        ? region.Area.Contains(_activeContext.PlacementAnchor)
                        : region.AllowedBounds.Contains(_activeContext.PlacementAnchor)
                    : region.Area == null || region.Area.Contains(player.transform.position));
        }

        private BleedingDripVariant ChooseVariant(System.Random random)
        {
            float total = Mathf.Max(0f, singleDripWeight) + Mathf.Max(0f, repeatingDripWeight);
            if (total <= 0f)
            {
                return BleedingDripVariant.SingleDrip;
            }

            float roll = SampleRange(random, 0f, total);
            return roll < Mathf.Max(0f, singleDripWeight)
                ? BleedingDripVariant.SingleDrip
                : BleedingDripVariant.RepeatingDrip;
        }

        private static float SampleRange(System.Random random, float minimum, float maximum)
        {
            if (random == null)
            {
                return (minimum + maximum) * 0.5f;
            }

            return AbnormalRandomSelection.Range(random, minimum, maximum);
        }

        private IEnumerator StressTimeline(int version, float sessionStart, float impactAt)
        {
            float initialInterval = GetTickInterval(initialStressDefinition);
            float escalatedInterval = GetTickInterval(escalatedStressDefinition);
            float nextInitialTick = impactAt + initialInterval;

            // The first tick is anchored to the floor impact, never to zone entry.
            ApplyStress(initialStressDefinition);

            while (IsVersionActive(version) && Time.time - sessionStart < GetEscalationTime())
            {
                float now = Time.time;
                if (now >= nextInitialTick)
                {
                    ApplyStress(initialStressDefinition);
                    nextInitialTick += initialInterval;
                }

                yield return null;
            }

            if (!IsVersionActive(version))
            {
                yield break;
            }

            ApplyStress(escalatedStressDefinition);
            float nextEscalatedTick = Time.time + escalatedInterval;
            while (IsVersionActive(version))
            {
                if (Time.time >= nextEscalatedTick)
                {
                    ApplyStress(escalatedStressDefinition);
                    nextEscalatedTick += escalatedInterval;
                }

                yield return null;
            }
        }

        private IEnumerator OverlayTimeline(int version, float sessionStart)
        {
            if (screenOverlay == null)
            {
                yield break;
            }

            float overlayStart = GetEscalationTime();
            float fullTime = Mathf.Max(overlayStart, fullOverlayTime);
            while (IsVersionActive(version) && Time.time - sessionStart < overlayStart)
            {
                yield return null;
            }

            if (!IsVersionActive(version))
            {
                yield break;
            }

            float fadeDuration = Mathf.Max(0.01f, fullTime - overlayStart);
            float elapsed = 0f;
            while (IsVersionActive(version) && elapsed < fadeDuration)
            {
                SetOverlayProgress(elapsed / fadeDuration);
                elapsed += Time.deltaTime;
                yield return null;
            }

            if (IsVersionActive(version))
            {
                SetOverlayProgress(1f);
            }

            _overlayRoutine = null;
        }

        private bool IsRegionEligible(SurfaceRegion region, in AbnormalContext context)
        {
            if (region == null || !region.HasReferences)
            {
                return false;
            }

            if (!context.HasPlacementAnchor)
            {
                return region.Area == null || region.Area == context.CurrentArea;
            }

            return region.Area != null
                ? region.Area.Contains(context.PlacementAnchor)
                : region.AllowedBounds.size.sqrMagnitude > 0.0001f
                    && region.AllowedBounds.Contains(context.PlacementAnchor);
        }

        internal bool HasTaskSurface(AbnormalArea area, Collider floor, Vector3 position)
        {
            if (surfaceRegions == null) return false;
            foreach (SurfaceRegion region in surfaceRegions)
            {
                if (region == null || !region.HasReferences || region.Area != area || region.FloorCollider != floor) continue;
                if (TryRaycastDropFloor(floor, position, out RaycastHit hit) &&
                    region.AllowedBounds.Contains(hit.point) && area.Contains(hit.point) && !area.IsProtected(hit.point) &&
                    TryRaycastDropCeiling(region.CeilingCollider, hit.point, out _)) return true;
            }
            return false;
        }

        private bool TryResolveTaskPlacement(
            PlayerController player,
            SurfaceRegion region,
            in AbnormalContext context,
            System.Random random,
            out DropPose pose)
        {
            pose = default;
            if (player == null || region == null || random == null || !context.HasPlacementAnchor
                || ResolveCamera(player) == null)
            {
                return false;
            }

            float radius = Mathf.Max(0f, context.PlacementRadius);
            for (int attempt = 0; attempt < 8; attempt++)
            {
                float angle = SampleRange(random, 0f, Mathf.PI * 2f);
                float distance = Mathf.Sqrt(SampleRange(random, 0f, 1f)) * radius;
                Vector3 sample = context.PlacementAnchor
                    + new Vector3(Mathf.Cos(angle) * distance, 0f, Mathf.Sin(angle) * distance);
                if (TryResolveDropPointAtSample(
                        player,
                        region.CeilingCollider,
                        region.FloorCollider,
                        region.AllowedBounds,
                        sample,
                        region.Area,
                        context,
                        out pose,
                        false))
                {
                    return true;
                }
            }

            return false;
        }

        private bool TryResolveDropPoint(
            PlayerController player,
            Collider ceilingCollider,
            Collider floorCollider,
            Bounds? allowedBounds,
            float forwardOffset,
            float lateralOffset,
            out DropPose pose,
            bool logErrors)
        {
            pose = default;
            if (ceilingCollider == null || floorCollider == null)
            {
                if (logErrors)
                {
                    Debug.LogError($"[{nameof(BleedingEventController)}] '{name}' requires assigned ceiling and landing colliders.", this);
                }

                return false;
            }

            Transform camera = ResolveCamera(player);
            if (camera == null)
            {
                if (logErrors)
                {
                    Debug.LogError($"[{nameof(BleedingEventController)}] '{name}' could not resolve the player camera.", this);
                }

                return false;
            }

            Vector3 horizontalForward = camera.forward;
            horizontalForward.y = 0f;
            if (horizontalForward.sqrMagnitude < 0.0001f)
            {
                horizontalForward = transform.forward;
                horizontalForward.y = 0f;
            }

            if (horizontalForward.sqrMagnitude < 0.0001f)
            {
                horizontalForward = Vector3.forward;
            }

            Vector3 horizontalDirection = horizontalForward.normalized;
            Vector3 horizontalRight = Vector3.Cross(Vector3.up, horizontalDirection).normalized;
            Vector3 sample = camera.position
                + horizontalDirection * forwardOffset
                + horizontalRight * lateralOffset;
            return TryResolveDropPointAtSample(
                player,
                ceilingCollider,
                floorCollider,
                allowedBounds,
                sample,
                null,
                default,
                out pose,
                logErrors);
        }

        private bool TryResolveDropPointAtSample(
            PlayerController player,
            Collider ceilingCollider,
            Collider floorCollider,
            Bounds? allowedBounds,
            Vector3 sample,
            AbnormalArea area,
            in AbnormalContext context,
            out DropPose pose,
            bool logErrors)
        {
            pose = default;
            Transform camera = ResolveCamera(player);
            if (player == null || camera == null || ceilingCollider == null || floorCollider == null)
            {
                return false;
            }

            if (!TryRaycastDropFloor(floorCollider, sample, out RaycastHit floorHit))
            {
                if (logErrors)
                {
                    Debug.LogError($"[{nameof(BleedingEventController)}] '{name}' could not raycast the assigned landing surface in front of the player.", this);
                }

                return false;
            }

            if (allowedBounds.HasValue
                && allowedBounds.Value.size.sqrMagnitude > 0.0001f
                && !allowedBounds.Value.Contains(floorHit.point))
            {
                return false;
            }

            if (context.HasPlacementAnchor)
            {
                Vector3 fromAnchor = floorHit.point - context.PlacementAnchor;
                fromAnchor.y = 0f;
                // MeshCollider.Raycast can return an X/Z value a few floating-point units
                // away from the vertical ray origin. Keep an exact authored encounter local
                // while allowing that harmless contact-point precision difference.
                float placementTolerance = Mathf.Max(context.PlacementRadius, 0.01f);
                Vector3 fromPlayer = floorHit.point - player.transform.position;
                fromPlayer.y = 0f;
                Vector3 toDrop = floorHit.point - camera.position;
                toDrop.y = 0f;
                Vector3 horizontalForward = camera.forward;
                horizontalForward.y = 0f;
                float lookAwayThreshold = Mathf.Cos(context.PlacementLookAwayAngle * Mathf.Deg2Rad);
                if (area == null
                    || fromAnchor.sqrMagnitude > placementTolerance * placementTolerance
                    // A zero-radius objective encounter is an authored exact task point.
                    // Its blood visual has no collision, so it may start where the player just cleaned.
                    || (context.PlacementRadius > 0f && fromPlayer.sqrMagnitude < 0.25f)
                    || !area.Contains(floorHit.point)
                    || area.IsProtected(floorHit.point)
                    || (context.RequirePlacementBehindCamera
                        && (toDrop.sqrMagnitude < 0.0001f
                            || horizontalForward.sqrMagnitude < 0.0001f
                            || Vector3.Dot(toDrop.normalized, horizontalForward.normalized) > lookAwayThreshold)))
                {
                    return false;
                }
            }

            if (!TryRaycastDropCeiling(ceilingCollider, floorHit.point, out RaycastHit ceilingHit))
            {
                if (logErrors)
                {
                    Debug.LogError($"[{nameof(BleedingEventController)}] '{name}' could not raycast an assigned ceiling above the landing point.", this);
                }

                return false;
            }

            Vector3 floorPosition = floorHit.point + Vector3.up * floorClearance;
            Vector3 ceilingPosition = ceilingHit.point + ceilingHit.normal.normalized * ceilingClearance;
            Quaternion floorRotation = Quaternion.FromToRotation(Vector3.forward, Vector3.up);
            Quaternion ceilingRotation = Quaternion.FromToRotation(Vector3.forward, ceilingHit.normal);
            Quaternion fallingRotation = ResolveBillboardRotation(camera, ceilingPosition);
            pose = new DropPose(
                ceilingPosition,
                floorPosition,
                ceilingRotation,
                floorRotation,
                fallingRotation);
            return true;
        }

        private const float DropRayHalfLength = 100f;

        private static bool TryRaycastDropFloor(Collider floor, Vector3 sample, out RaycastHit hit) =>
            floor.Raycast(new Ray(sample + Vector3.up * DropRayHalfLength, Vector3.down), out hit, DropRayHalfLength * 2f);

        private static bool TryRaycastDropCeiling(Collider ceiling, Vector3 floor, out RaycastHit hit)
        {
            if (ceiling.Raycast(new Ray(floor + Vector3.up * 0.01f, Vector3.up), out hit, DropRayHalfLength * 2f) &&
                hit.point.y > floor.y) return true;

            // Support either winding on the authored ceiling collider.
            return ceiling.Raycast(new Ray(floor + Vector3.up * DropRayHalfLength, Vector3.down), out hit,
                DropRayHalfLength * 2f) && hit.point.y > floor.y;
        }

        private void ShowCeilingAndFalling(DropPose pose)
        {
            if (ceilingBlood != null)
            {
                ceilingBlood.transform.SetPositionAndRotation(pose.ceilingPosition, pose.ceilingRotation);
                ceilingBlood.enabled = true;
            }

            if (fallingBlood != null)
            {
                fallingBlood.transform.SetPositionAndRotation(pose.ceilingPosition, pose.fallingRotation);
                fallingBlood.enabled = true;
            }
        }

        private void HideDropVisuals()
        {
            HideCeilingVisual();
            HideFallingVisual();
        }

        private void HideCeilingVisual()
        {
            if (ceilingBlood != null)
            {
                ceilingBlood.enabled = false;
            }
        }

        private void HideFallingVisual()
        {
            if (fallingBlood != null)
            {
                fallingBlood.enabled = false;
            }
        }

        private void ResetTransientState()
        {
            BindStainCleanup();
            _sessionActive = false;
            _activePlayer = null;
            _sessionVersion++;
            StopSessionCoroutines();
            HideDropVisuals();
            StopFadeRoutine();
            ClearActiveVariationState();
            if (screenOverlay != null)
            {
                screenOverlay.alpha = 0f;
            }
            ResetOverlayImages();
        }

        private void ResolveOverlayImages()
        {
            if (screenOverlay == null) return;
            _mainOverlayImage ??= screenOverlay.GetComponent<Image>();
            Transform overlayTransform = screenOverlay.transform;
            if (overlayEdgeLayer == null)
                overlayEdgeLayer = overlayTransform.Find("BloodOverlayEdgeLayer")?.GetComponent<Image>();
            if (overlayInnerLayer == null)
                overlayInnerLayer = overlayTransform.Find("BloodOverlayInnerLayer")?.GetComponent<Image>();
        }

        private void SetOverlayProgress(float progress)
        {
            ResolveOverlayImages();
            float t = Mathf.Clamp01(progress);
            if (screenOverlay != null) screenOverlay.alpha = 0.75f;

            float edgeIn = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.2f, t));
            float innerIn = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.16f, 0.42f, t));
            float mainIn = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.82f, 1f, t));
            float edgeOut = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 0.7f, t));
            float innerOut = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.58f, 0.82f, t));

            SetImageAlpha(overlayEdgeLayer, 0.4f * edgeIn * edgeOut);
            SetImageAlpha(overlayInnerLayer, 0.4f * innerIn * innerOut);
            SetImageAlpha(_mainOverlayImage, mainIn);
        }

        private void ResetOverlayImages()
        {
            ResolveOverlayImages();
            SetImageAlpha(overlayEdgeLayer, 0f);
            SetImageAlpha(overlayInnerLayer, 0f);
            SetImageAlpha(_mainOverlayImage, 0f);
        }

        private static void SetImageAlpha(Image image, float alpha)
        {
            if (image == null) return;
            Color color = image.color;
            color.a = Mathf.Clamp01(alpha);
            image.color = color;
        }

        private void StopSessionCoroutines()
        {
            StopRoutine(ref _sessionRoutine);
            StopRoutine(ref _stressRoutine);
            StopRoutine(ref _overlayRoutine);
            StopRoutine(ref _visualRoutine);
            StopRoutine(ref _repeatDropRoutine);
        }

        private void ClearActiveVariationState()
        {
            _activeRegion = null;
            _activeRandom = null;
            _activeVariant = BleedingDripVariant.SingleDrip;
            _activeForwardOffset = 0f;
            _activeLateralOffset = 0f;
            _activeDropInterval = 0f;
            _activeContext = default;
        }

        private void FadeOverlayTo(float target, float durationSeconds)
        {
            if (screenOverlay == null)
            {
                return;
            }

            StopFadeRoutine();
            if (!isActiveAndEnabled || !gameObject.activeInHierarchy)
            {
                screenOverlay.alpha = Mathf.Clamp(target, 0f, 0.75f);
                if (target <= 0f) ResetOverlayImages();
                return;
            }

            _fadeRoutine = StartCoroutine(FadeOverlay(screenOverlay.alpha, Mathf.Clamp(target, 0f, 0.75f), durationSeconds));
        }

        private IEnumerator FadeOverlay(float from, float to, float durationSeconds)
        {
            float duration = Mathf.Max(0.01f, durationSeconds);
            float elapsed = 0f;
            while (elapsed < duration)
            {
                if (screenOverlay == null)
                {
                    yield break;
                }

                screenOverlay.alpha = Mathf.Lerp(from, to, elapsed / duration);
                elapsed += Time.deltaTime;
                yield return null;
            }

            if (screenOverlay != null)
            {
                screenOverlay.alpha = to;
            }

            if (to <= 0f) ResetOverlayImages();

            _fadeRoutine = null;
        }

        private void StopFadeRoutine()
        {
            StopRoutine(ref _fadeRoutine);
        }

        private bool IsVersionActive(int version)
        {
            return version == _sessionVersion && (floorStain == null || !floorStain.IsCleanedThisActivation);
        }

        private IEnumerator WaitForSecondsOrCancel(float seconds, int version)
        {
            float end = Time.time + Mathf.Max(0f, seconds);
            while (IsVersionActive(version) && Time.time < end)
            {
                yield return null;
            }
        }

        private void ApplyStress(StressEventDefinition definition)
        {
            if (stressSystem == null || definition == null)
            {
                return;
            }

            stressSystem.ApplyEvent(definition, this);
        }

        private float GetTickInterval(StressEventDefinition definition)
        {
            return definition == null ? 2f : Mathf.Max(0.05f, definition.TickInterval);
        }

        private float GetEscalationTime()
        {
            return Mathf.Max(0f, escalationTime);
        }

        private static Transform ResolveCamera(PlayerController player)
        {
            if (player != null)
            {
                PlayerLook look = player.GetComponent<PlayerLook>();
                if (look != null && look.PlayerCamera != null)
                {
                    return look.PlayerCamera;
                }

                Camera childCamera = player.GetComponentInChildren<Camera>();
                if (childCamera != null)
                {
                    return childCamera.transform;
                }
            }

            return Camera.main != null ? Camera.main.transform : null;
        }

        private static Quaternion ResolveBillboardRotation(Transform camera, Vector3 position)
        {
            if (camera == null)
            {
                return Quaternion.identity;
            }

            Vector3 toCamera = camera.position - position;
            if (toCamera.sqrMagnitude < 0.0001f)
            {
                return Quaternion.identity;
            }

            return Quaternion.LookRotation(toCamera.normalized, Vector3.up);
        }

        private void StopRoutine(ref Coroutine routine)
        {
            if (routine != null)
            {
                StopCoroutine(routine);
                routine = null;
            }
        }

        private readonly struct DropPose
        {
            public readonly Vector3 ceilingPosition;
            public readonly Vector3 floorPosition;
            public readonly Quaternion ceilingRotation;
            public readonly Quaternion floorRotation;
            public readonly Quaternion fallingRotation;

            public DropPose(
                Vector3 ceilingPosition,
                Vector3 floorPosition,
                Quaternion ceilingRotation,
                Quaternion floorRotation,
                Quaternion fallingRotation)
            {
                this.ceilingPosition = ceilingPosition;
                this.floorPosition = floorPosition;
                this.ceilingRotation = ceilingRotation;
                this.floorRotation = floorRotation;
                this.fallingRotation = fallingRotation;
            }
        }
    }
}
