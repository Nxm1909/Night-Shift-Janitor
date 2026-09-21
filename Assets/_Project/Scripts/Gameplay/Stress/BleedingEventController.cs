using System.Collections;
using NightShiftJanitor.Core;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Owns the bleeding event's local timing, visuals, stress ticks, and HUD fade.
    /// </summary>
    public sealed class BleedingEventController : MonoBehaviour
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

        [Header("Entry and fall")]
        [SerializeField, Min(0f)] private float entryDelay = 1f;
        [SerializeField, Min(0.01f)] private float fallDuration = 0.5f;
        [Tooltip("Signed camera-forward offset: positive places the drop in front, negative places it behind.")]
        [SerializeField] private float frontOffset = 1.5f;
        [Tooltip("Signed offset along the ceiling hit normal: negative moves opposite the normal.")]
        [SerializeField] private float ceilingClearance = 0.01f;
        [Tooltip("Signed world-Y offset: positive moves above the floor, negative moves below it.")]
        [SerializeField] private float floorClearance = 0.01f;
        [Tooltip("When enabled, visual blood drops repeat while the player remains inside the zone.")]
        [SerializeField] private bool repeatDrops;
        [Tooltip("Seconds between the impact of one drop and the start of the next drop.")]
        [SerializeField, Min(0.05f)] private float dropInterval = 5f;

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

        public bool IsSessionActive => _sessionActive;
        public float CooldownRemaining => Mathf.Max(0f, _cooldownEndsAt - Time.time);
        public float OverlayAlpha => screenOverlay != null ? screenOverlay.alpha : 0f;

        private void OnDrawGizmosSelected()
        {
            Color previousColor = Gizmos.color;
            Matrix4x4 previousMatrix = Gizmos.matrix;

            DrawColliderGizmo(ceilingSurface, SurfaceGizmoColor);
            DrawColliderGizmo(landingSurface, LandingGizmoColor);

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
            if (stressSystem == null)
            {
                stressSystem = FindFirstObjectByType<StressSystem>();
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
        }

        private void OnDisable()
        {
            _sessionActive = false;
            _activePlayer = null;
            _sessionVersion++;
            StopSessionCoroutines();
            StopFadeRoutine();
            HideDropVisuals();
            if (screenOverlay != null)
            {
                screenOverlay.alpha = 0f;
            }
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
        }

        public void Enter(PlayerController player)
        {
            if (player == null || _sessionActive || CooldownRemaining > 0f)
            {
                return;
            }

            BeginSession(player, true, true);
        }

        public void Exit()
        {
            if (!_sessionActive)
            {
                return;
            }

            _sessionActive = false;
            _activePlayer = null;
            _sessionVersion++;
            StopSessionCoroutines();
            HideDropVisuals();
            FadeOverlayTo(0f, exitFadeDuration);
            _cooldownEndsAt = Mathf.Max(_cooldownEndsAt, Time.time + Mathf.Max(0f, cooldownDuration));
        }

        /// <summary>
        /// Preview the complete visual timeline without stress, cooldown, or a player trigger.
        /// </summary>
        public void PlayVisualOnly()
        {
            ResetTransientState();
            PlayerController player = FindFirstObjectByType<PlayerController>();
            int version = ++_sessionVersion;
            _visualRoutine = StartCoroutine(RunSession(player, version, false));
        }

        /// <summary>
        /// Starts a full event from the Inspector while bypassing the time-only cooldown.
        /// </summary>
        public void StartFullEventForDebug()
        {
            ResetEventForDebug();
            PlayerController player = FindFirstObjectByType<PlayerController>();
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
            _sessionActive = true;
            _activePlayer = player;
            _sessionStartedAt = Time.time;
            int version = ++_sessionVersion;
            _sessionRoutine = StartCoroutine(RunSession(player, version, applyStress));
        }

        private IEnumerator RunSession(PlayerController player, int version, bool applyStress)
        {
            yield return WaitForSecondsOrCancel(entryDelay, version);
            if (!IsVersionActive(version))
            {
                yield break;
            }

            if (!TryResolveDropPoint(player, out DropPose pose))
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
            if (repeatDrops)
            {
                _repeatDropRoutine = StartCoroutine(RepeatDrops(pose, version));
            }
            _sessionRoutine = null;
        }

        private IEnumerator RepeatDrops(DropPose pose, int version)
        {
            while (IsVersionActive(version))
            {
                yield return WaitForSecondsOrCancel(Mathf.Max(0.05f, dropInterval), version);
                if (!IsVersionActive(version))
                {
                    yield break;
                }

                ShowCeilingAndFalling(pose);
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
            }
        }

        private IEnumerator StressTimeline(int version, float sessionStart, float impactAt)
        {
            float initialInterval = GetTickInterval(initialStressDefinition);
            float escalatedInterval = GetTickInterval(escalatedStressDefinition);
            float nextInitialTick = impactAt + initialInterval;

            // The first +2 tick is anchored to the floor impact, never to zone entry.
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

            float startAlpha = screenOverlay.alpha;
            float fadeDuration = Mathf.Max(0.01f, fullTime - overlayStart);
            float elapsed = 0f;
            while (IsVersionActive(version) && elapsed < fadeDuration)
            {
                screenOverlay.alpha = Mathf.Lerp(startAlpha, 1f, elapsed / fadeDuration);
                elapsed += Time.deltaTime;
                yield return null;
            }

            if (IsVersionActive(version))
            {
                screenOverlay.alpha = 1f;
            }

            _overlayRoutine = null;
        }

        private bool TryResolveDropPoint(PlayerController player, out DropPose pose)
        {
            pose = default;
            if (ceilingSurface == null || landingSurface == null)
            {
                Debug.LogError($"[{nameof(BleedingEventController)}] '{name}' requires assigned ceiling and landing colliders.", this);
                return false;
            }

            Transform camera = ResolveCamera(player);
            if (camera == null)
            {
                Debug.LogError($"[{nameof(BleedingEventController)}] '{name}' could not resolve the player camera.", this);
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

            Vector3 sample = camera.position + horizontalForward.normalized * frontOffset;
            const float rayHalfLength = 100f;
            if (!landingSurface.Raycast(
                    new Ray(sample + Vector3.up * rayHalfLength, Vector3.down),
                    out RaycastHit floorHit,
                    rayHalfLength * 2f))
            {
                Debug.LogError($"[{nameof(BleedingEventController)}] '{name}' could not raycast the assigned landing surface in front of the player.", this);
                return false;
            }

            Vector3 ceilingRayOrigin = floorHit.point + Vector3.up * 0.01f;
            if (!ceilingSurface.Raycast(
                    new Ray(ceilingRayOrigin, Vector3.up),
                    out RaycastHit ceilingHit,
                    rayHalfLength * 2f)
                || ceilingHit.point.y <= floorHit.point.y)
            {
                Debug.LogError($"[{nameof(BleedingEventController)}] '{name}' could not raycast an assigned ceiling above the landing point.", this);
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
            _sessionActive = false;
            _activePlayer = null;
            _sessionVersion++;
            StopSessionCoroutines();
            HideDropVisuals();
            StopFadeRoutine();
            if (screenOverlay != null)
            {
                screenOverlay.alpha = 0f;
            }
        }

        private void StopSessionCoroutines()
        {
            StopRoutine(ref _sessionRoutine);
            StopRoutine(ref _stressRoutine);
            StopRoutine(ref _overlayRoutine);
            StopRoutine(ref _visualRoutine);
            StopRoutine(ref _repeatDropRoutine);
        }

        private void FadeOverlayTo(float target, float durationSeconds)
        {
            if (screenOverlay == null)
            {
                return;
            }

            StopFadeRoutine();
            _fadeRoutine = StartCoroutine(FadeOverlay(screenOverlay.alpha, Mathf.Clamp01(target), durationSeconds));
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

            _fadeRoutine = null;
        }

        private void StopFadeRoutine()
        {
            StopRoutine(ref _fadeRoutine);
        }

        private bool IsVersionActive(int version)
        {
            return version == _sessionVersion;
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
