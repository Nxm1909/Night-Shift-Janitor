using DG.Tweening;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed class FallingClockAnimation : MonoBehaviour, ITriggerEventAnimation
    {
        [SerializeField] private Transform visualTarget;
        [SerializeField] private Collider landingSurface;
        [SerializeField, Min(0.01f)] private float duration = 0.55f;
        [SerializeField, Min(0.01f)] private float slideDistance = 0.35f;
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

        private Vector3 _initialWorldPosition;
        private Quaternion _initialWorldRotation;
        private Renderer[] _renderers;
        private Tween _motionTween;
        private bool _initialized;

        private void Awake()
        {
            ResolveTarget();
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

            if (!disableSlide)
            {
                fallSequence.OnComplete(() => BeginSlide(GetSlideOffset()));
            }

            _motionTween = fallSequence.SetTarget(this);
        }

        public void ResetToInitialState()
        {
            _motionTween?.Kill();
            _motionTween = null;

            if (!_initialized)
            {
                return;
            }

            visualTarget.SetPositionAndRotation(_initialWorldPosition, _initialWorldRotation);
        }

        private bool TryGetLandingPose(out Vector3 landingPosition, out Quaternion landingRotation)
        {
            landingPosition = _initialWorldPosition;
            landingRotation = _initialWorldRotation * Quaternion.Euler(localRotationOffset);

            if (landingSurface == null)
            {
                Debug.LogError($"[{nameof(FallingClockAnimation)}] '{name}' requires a landing surface collider.", this);
                return false;
            }

            visualTarget.SetPositionAndRotation(_initialWorldPosition, landingRotation);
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
            landingPosition = _initialWorldPosition + Vector3.up * verticalOffset;
            return true;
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
            bounds = default;
            bool hasBounds = false;
            if (_renderers == null)
            {
                return false;
            }

            foreach (Renderer renderer in _renderers)
            {
                if (renderer == null)
                {
                    continue;
                }

                if (!hasBounds)
                {
                    bounds = renderer.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            return hasBounds;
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
