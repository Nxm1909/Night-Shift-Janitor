using DG.Tweening;
using NightShiftJanitor.Gameplay.Detection;
using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class FallingClockAnimation : MonoBehaviour, ITriggerEventAnimation, IAbnormalPreparedPresentation
    {
        public enum LandingVariant
        {
            DropOnly,
            DropAndSlide
        }

        [SerializeField] private Transform visualTarget;
        [SerializeField] private Collider landingSurface;
        [SerializeField] private Vector3 landingOffset;
        [SerializeField, Min(0.01f)] private float duration = 0.55f;
        [SerializeField] private float slideDistance = 0.35f;
        [SerializeField, Min(0.01f)] private float slideDuration = 0.2f;
        [SerializeField, Min(0f)] private float groundClearance = 0.01f;
        [SerializeField] private bool useRandomSlideDirection = true;
        [SerializeField] private float slideDirectionDegrees;
        [SerializeField] private bool useCustomSlideOffset;
        [SerializeField] private float slideOffsetX;
        [SerializeField] private float slideOffsetZ;
        [SerializeField] private bool disableSlide;
        [SerializeField] private Vector3 localRotationOffset = new(-90f, 0f, 0f);
        [SerializeField] private Ease ease = Ease.InQuad;
        [SerializeField] private Ease slideEase = Ease.OutQuad;
        [SerializeField] private AudioClip landingSfx;
        [SerializeField, Range(0f, 1f)] private float landingSfxVolume = 0.85f;

        [Header("Controlled Landing Variation")]
        [SerializeField] private bool useControlledLandingVariation;
        [SerializeField, Min(0f)] private float controlledDelayMinimum;
        [SerializeField, Min(0f)] private float controlledDelayMaximum = 0.3f;
        [SerializeField, Min(0f)] private float controlledSlideDistanceMinimum = 0.15f;
        [SerializeField, Min(0f)] private float controlledSlideDistanceMaximum = 0.35f;
        [SerializeField] private float controlledLandingYawMinimum = -8f;
        [SerializeField] private float controlledLandingYawMaximum = 8f;
        [SerializeField] private bool allowDropOnly = true;
        [SerializeField] private bool allowDropAndSlide = true;
        [SerializeField] private List<Vector3> authoredSafeSlideDirections = new() { Vector3.right, Vector3.forward };
        [SerializeField, Min(0f)] private float minimumPlayerClearance = 0.5f;

        [Header("Reset")]
        [SerializeField] private bool resetOnlyAfterLookAway;
        [SerializeField] private VisionDetector visionDetector;
        [SerializeField] private Camera playerCamera;

        private Vector3 _initialWorldPosition;
        private Quaternion _initialWorldRotation;
        private Renderer[] _renderers;
        private Tween _motionTween;
        private bool _initialized;
        private bool _wasSeenSincePlay;
        private bool _visibilityConfigurationErrorReported;
        private bool _prepared;
        private LandingVariant _preparedVariant;
        private Vector3 _preparedLandingPosition;
        private Quaternion _preparedLandingRotation;
        private Vector3 _preparedSlideOffset;
        private float _preparedDelay;

        private void Awake()
        {
            ResolveTarget();
            if (playerCamera == null && Camera.main != null)
            {
                playerCamera = Camera.main;
            }

            if (visualTarget != null)
            {
                _initialWorldPosition = visualTarget.position;
                _initialWorldRotation = visualTarget.rotation;
                _renderers = visualTarget.GetComponentsInChildren<Renderer>(true);
                _initialized = _renderers.Length > 0;
            }
        }

        private void OnDisable()
        {
            ResetToInitialState();
        }

        public void Play()
        {
            _wasSeenSincePlay = false;

            if (!_initialized)
            {
                return;
            }

            ResetToInitialState();
            if (!TryGetLandingPose(out Vector3 landingPosition, out Quaternion landingRotation))
            {
                return;
            }

            Sequence fallSequence = DOTween.Sequence()
                .Append(visualTarget.DOMove(landingPosition, duration).SetEase(ease))
                .Join(visualTarget.DORotateQuaternion(landingRotation, duration).SetEase(ease));

            fallSequence.OnComplete(() =>
            {
                PlayLandingSound();
                if (!disableSlide) BeginSlide(GetSlideOffset());
            });

            _motionTween = fallSequence.SetTarget(this);
        }

        private void PlayPrepared()
        {
            _wasSeenSincePlay = false;
            ResetToInitialState();

            Sequence fallSequence = DOTween.Sequence()
                .AppendInterval(_preparedDelay)
                .Append(visualTarget.DOMove(_preparedLandingPosition, duration).SetEase(ease))
                .Join(visualTarget.DORotateQuaternion(_preparedLandingRotation, duration).SetEase(ease));

            fallSequence.OnComplete(() =>
            {
                PlayLandingSound();
                if (_preparedVariant == LandingVariant.DropAndSlide) BeginSlide(_preparedSlideOffset);
            });

            _motionTween = fallSequence.SetTarget(this);
        }

        private void PlayLandingSound()
        {
            if (landingSfx != null) AudioSource.PlayClipAtPoint(landingSfx, visualTarget.position, landingSfxVolume);
        }

        public void ResetToInitialState()
        {
            _wasSeenSincePlay = false;
            _motionTween?.Kill();
            _motionTween = null;

            if (!_initialized)
            {
                return;
            }

            visualTarget.SetPositionAndRotation(_initialWorldPosition, _initialWorldRotation);
        }

        public bool CanResetNow()
        {
            if (!resetOnlyAfterLookAway)
            {
                return true;
            }

            if (visualTarget == null || playerCamera == null || visionDetector == null)
            {
                if (!_visibilityConfigurationErrorReported)
                {
                    _visibilityConfigurationErrorReported = true;
                    Debug.LogError(
                        $"[{nameof(FallingClockAnimation)}] '{name}' requires a visual target, Player Camera, and Vision Detector when look-away reset is enabled. Falling back to timed reset.",
                        this);
                }

                return true;
            }

            Vector3 viewportPosition = playerCamera.WorldToViewportPoint(visualTarget.position);
            bool insideViewport = viewportPosition.z > 0f
                && viewportPosition.x >= 0f
                && viewportPosition.x <= 1f
                && viewportPosition.y >= 0f
                && viewportPosition.y <= 1f;
            bool isVisible = insideViewport && visionDetector.IsVisible(visualTarget);
            if (isVisible)
            {
                _wasSeenSincePlay = true;
            }

            return _wasSeenSincePlay && !isVisible;
        }

        public bool IsResetComplete => _motionTween == null;
        public LandingVariant PreparedLandingVariant => _preparedVariant;
        public Vector3 PreparedSlideOffset => _preparedSlideOffset;
        public Vector3 PreparedLandingPosition => _preparedLandingPosition;

        public bool HasCandidates(in AbnormalContext context) => _initialized && landingSurface != null;

        public bool TryPrepare(in AbnormalContext context, System.Random random)
        {
            _prepared = false;
            if (!HasCandidates(context)
                || !TryGetLandingPose(0f, out Vector3 landingPosition, out Quaternion landingRotation))
            {
                return false;
            }

            _preparedLandingPosition = landingPosition;
            _preparedLandingRotation = landingRotation;
            _preparedVariant = LandingVariant.DropOnly;
            _preparedSlideOffset = Vector3.zero;
            _preparedDelay = 0f;

            if (useControlledLandingVariation
                && (random == null || !TryPrepareControlledLanding(context, random)))
            {
                return false;
            }

            _prepared = true;
            return _prepared;
        }

        public bool TryPlayPrepared()
        {
            if (!_prepared)
            {
                return false;
            }

            _prepared = false;
            if (useControlledLandingVariation)
            {
                PlayPrepared();
            }
            else
            {
                Play();
            }

            return _motionTween != null;
        }

        public void ClearPreparedState() => _prepared = false;

        public void SetPaused(bool paused) { }

        private bool TryGetLandingPose(out Vector3 landingPosition, out Quaternion landingRotation)
        {
            return TryGetLandingPose(0f, out landingPosition, out landingRotation);
        }

        private bool TryGetLandingPose(float yawDegrees, out Vector3 landingPosition, out Quaternion landingRotation)
        {
            landingPosition = _initialWorldPosition;
            landingRotation = _initialWorldRotation
                * Quaternion.Euler(localRotationOffset)
                * Quaternion.Euler(0f, yawDegrees, 0f);

            if (landingSurface == null)
            {
                Debug.LogError($"[{nameof(FallingClockAnimation)}] '{name}' requires a landing surface collider.", this);
                return false;
            }

            Vector3 dropPosition = _initialWorldPosition + landingOffset;
            visualTarget.SetPositionAndRotation(dropPosition, landingRotation);
            if (!TryGetRendererBounds(out Bounds bounds))
            {
                visualTarget.SetPositionAndRotation(_initialWorldPosition, _initialWorldRotation);
                Debug.LogError($"[{nameof(FallingClockAnimation)}] '{name}' requires a renderer under the visual target.", this);
                return false;
            }

            if (!TryRaycastLandingSurface(bounds.center, out RaycastHit hit))
            {
                visualTarget.SetPositionAndRotation(_initialWorldPosition, _initialWorldRotation);
                Debug.LogError($"[{nameof(FallingClockAnimation)}] '{name}' could not find the landing surface below the clock.", this);
                return false;
            }

            float verticalOffset = hit.point.y + groundClearance - bounds.min.y;
            visualTarget.SetPositionAndRotation(_initialWorldPosition, _initialWorldRotation);
            landingPosition = dropPosition + Vector3.up * verticalOffset;
            return true;
        }

        private bool TryPrepareControlledLanding(
            in AbnormalContext context,
            System.Random random)
        {
            bool canDropOnly = allowDropOnly;
            bool canDropAndSlide = allowDropAndSlide
                && !disableSlide
                && authoredSafeSlideDirections != null
                && authoredSafeSlideDirections.Count > 0;
            if (!canDropOnly && !canDropAndSlide)
            {
                return false;
            }

            _preparedVariant = canDropOnly && canDropAndSlide
                ? (random.NextDouble() < 0.5 ? LandingVariant.DropOnly : LandingVariant.DropAndSlide)
                : canDropAndSlide ? LandingVariant.DropAndSlide : LandingVariant.DropOnly;
            _preparedDelay = AbnormalRandomSelection.Range(
                random,
                Mathf.Min(controlledDelayMinimum, controlledDelayMaximum),
                Mathf.Max(controlledDelayMinimum, controlledDelayMaximum));

            float minimumYaw = Mathf.Min(controlledLandingYawMinimum, controlledLandingYawMaximum);
            float maximumYaw = Mathf.Max(controlledLandingYawMinimum, controlledLandingYawMaximum);
            float yaw = AbnormalRandomSelection.Range(random, minimumYaw, maximumYaw);
            if (!TryGetLandingPose(yaw, out Vector3 landingPosition, out Quaternion landingRotation))
            {
                return false;
            }

            _preparedLandingPosition = landingPosition;
            _preparedLandingRotation = landingRotation;
            if (_preparedVariant == LandingVariant.DropOnly)
            {
                return TryValidatePose(context, landingPosition, landingRotation, Vector3.zero);
            }

            Vector3 direction = ChooseAuthoredSafeDirection(random);
            float minimumDistance = Mathf.Min(controlledSlideDistanceMinimum, controlledSlideDistanceMaximum);
            float maximumDistance = Mathf.Max(controlledSlideDistanceMinimum, controlledSlideDistanceMaximum);
            float distance = AbnormalRandomSelection.Range(random, minimumDistance, maximumDistance);
            _preparedSlideOffset = direction * distance;
            if (TryValidatePose(context, landingPosition, landingRotation, _preparedSlideOffset))
            {
                return true;
            }

            // A safe drop is a valid fallback when the sampled slide corridor is blocked.
            _preparedVariant = LandingVariant.DropOnly;
            _preparedSlideOffset = Vector3.zero;
            return TryValidatePose(context, landingPosition, landingRotation, Vector3.zero);
        }

        private bool TryValidatePose(
            in AbnormalContext context,
            Vector3 landingPosition,
            Quaternion landingRotation,
            Vector3 slideOffset)
        {
            Vector3 currentPosition = visualTarget.position;
            Quaternion currentRotation = visualTarget.rotation;
            visualTarget.SetPositionAndRotation(landingPosition, landingRotation);
            bool valid = AbnormalPlacementValidation.IsSafePath(
                visualTarget,
                context,
                slideOffset,
                landingSurface,
                minimumPlayerClearance);
            visualTarget.SetPositionAndRotation(currentPosition, currentRotation);
            return valid;
        }

        private Vector3 ChooseAuthoredSafeDirection(System.Random random)
        {
            var directions = new List<Vector3>();
            foreach (Vector3 candidate in authoredSafeSlideDirections)
            {
                Vector3 flattened = Vector3.ProjectOnPlane(candidate, Vector3.up);
                if (flattened.sqrMagnitude > 0.0001f)
                {
                    directions.Add(flattened.normalized);
                }
            }

            if (directions.Count == 0)
            {
                return Vector3.right;
            }

            return directions[random.Next(0, directions.Count)];
        }

        private void BeginSlide(Vector3 slideOffset)
        {
            if (!TrySnapToLandingSurface())
            {
                ResetToInitialState();
                return;
            }

            _motionTween = visualTarget
                .DOMove(visualTarget.position + slideOffset, slideDuration)
                .SetEase(slideEase)
                .SetTarget(this);
        }

        private bool TrySnapToLandingSurface()
        {
            if (!TryGetRendererBounds(out Bounds bounds))
            {
                Debug.LogError($"[{nameof(FallingClockAnimation)}] '{name}' requires a renderer under the visual target.", this);
                return false;
            }

            if (!TryRaycastLandingSurface(bounds.center, out RaycastHit hit))
            {
                Debug.LogError($"[{nameof(FallingClockAnimation)}] '{name}' could not find the landing surface below the clock.", this);
                return false;
            }

            float verticalCorrection = hit.point.y + groundClearance - bounds.min.y;
            visualTarget.position += Vector3.up * verticalCorrection;
            return true;
        }

        private bool TryRaycastLandingSurface(Vector3 samplePosition, out RaycastHit hit)
        {
            hit = default;
            if (landingSurface == null)
            {
                return false;
            }

            const float rayHalfLength = 100f;
            Ray ray = new(samplePosition + Vector3.up * rayHalfLength, Vector3.down);
            return landingSurface.Raycast(ray, out hit, rayHalfLength * 2f);
        }

        private bool TryGetRendererBounds(out Bounds bounds)
        {
            return AbnormalPlacementValidation.TryGetRendererBounds(visualTarget, Vector3.zero, out bounds);
        }

        private static Vector2 DirectionFromDegrees(float degrees)
        {
            float radians = degrees * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
        }

        private Vector3 GetSlideOffset()
        {
            if (useCustomSlideOffset)
            {
                return new Vector3(slideOffsetX, 0f, slideOffsetZ);
            }

            Vector2 slideDirection = useRandomSlideDirection
                ? Random.insideUnitCircle
                : DirectionFromDegrees(slideDirectionDegrees);
            if (slideDirection.sqrMagnitude < 0.0001f)
            {
                slideDirection = Vector2.right;
            }

            return new Vector3(slideDirection.x, 0f, slideDirection.y).normalized * slideDistance;
        }

        private void OnValidate()
        {
            duration = Mathf.Max(0.01f, duration);
            slideDuration = Mathf.Max(0.01f, slideDuration);
            groundClearance = Mathf.Max(0f, groundClearance);
            controlledDelayMinimum = Mathf.Max(0f, controlledDelayMinimum);
            controlledDelayMaximum = Mathf.Max(0f, controlledDelayMaximum);
            controlledSlideDistanceMinimum = Mathf.Max(0f, controlledSlideDistanceMinimum);
            controlledSlideDistanceMaximum = Mathf.Max(0f, controlledSlideDistanceMaximum);
            minimumPlayerClearance = Mathf.Max(0f, minimumPlayerClearance);
            if (authoredSafeSlideDirections == null)
            {
                authoredSafeSlideDirections = new List<Vector3>();
            }
        }

        private void ResolveTarget()
        {
            if (visualTarget != null)
            {
                return;
            }

            foreach (Transform candidate in GetComponentsInChildren<Transform>(true))
            {
                if (candidate.name.ToLowerInvariant() == "clock")
                {
                    visualTarget = candidate;
                    return;
                }
            }
        }
    }
}
