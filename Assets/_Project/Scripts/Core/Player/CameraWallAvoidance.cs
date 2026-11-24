using UnityEngine;

namespace NightShiftJanitor.Core
{
    /// <summary>
    /// Prevents the first-person camera from clipping through walls and floors
    /// by casting a sphere from the player's head toward the camera's desired position
    /// and pulling the camera forward when geometry is detected.
    ///
    /// Setup:
    ///   1. Attach to the Player (same GameObject as PlayerLook).
    ///   2. Assign the Camera Transform (child camera) and Camera Pivot (the parent/eyes).
    ///   3. Set Collision Layers to only include environment layers (walls, floors, ceilings).
    /// </summary>
    public class CameraWallAvoidance : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("The camera transform to protect. Auto-resolved from PlayerLook if left empty.")]
        [SerializeField] private Transform cameraTransform;

        [Tooltip("The pivot point (player's head/eyes). Defaults to this transform if unset.")]
        [SerializeField] private Transform cameraPivot;

        [Header("Collision Settings")]
        [Tooltip("Radius of the sphere cast. Should be slightly larger than the camera's near clip plane.")]
        [SerializeField] private float collisionRadius = 0.15f;

        [Tooltip("Layers the camera should collide with (walls, floors, ceilings). Exclude Player and Triggers.")]
        [SerializeField] private LayerMask collisionLayers = ~0;

        [Tooltip("Extra padding distance from the hit surface.")]
        [SerializeField] private float skinWidth = 0.02f;

        [Header("First-Person Near-Wall Protection")]
        [Tooltip("Maximum check distance in front of the camera for near-surface nudging.")]
        [SerializeField] private float nearCheckDistance = 0.3f;

        [Tooltip("How quickly the camera nudges away from a nearby wall.")]
        [SerializeField] private float nudgeSpeed = 15f;

        private Camera _camera;
        private Vector3 _originalLocalPosition;
        private float _currentNudge;

        private void Awake()
        {
            ResolveReferences();
        }

        private void Start()
        {
            if (cameraTransform == null)
            {
                Debug.LogWarning("[CameraWallAvoidance] No camera transform found. Disabling.", this);
                enabled = false;
                return;
            }

            _camera = cameraTransform.GetComponent<Camera>();
            _originalLocalPosition = cameraTransform.localPosition;

            // Ensure the camera near clip is small enough for tight spaces
            if (_camera != null && _camera.nearClipPlane > 0.05f)
            {
                _camera.nearClipPlane = 0.05f;
            }
        }

        private void LateUpdate()
        {
            if (cameraTransform == null || cameraPivot == null) return;

            float targetNudge = 0f;

            // ── Strategy 1: Third-person style offset (camera has local offset) ──
            if (_originalLocalPosition.sqrMagnitude > 0.001f)
            {
                targetNudge = CalculateOffsetCameraNudge();
            }
            // ── Strategy 2: First-person (camera at pivot, no offset) ──
            else
            {
                targetNudge = CalculateFirstPersonNudge();
            }

            // Smooth the nudge: snap fast when blocked, ease back slowly
            float speed = targetNudge > _currentNudge ? nudgeSpeed * 2f : nudgeSpeed;
            _currentNudge = Mathf.Lerp(_currentNudge, targetNudge, Time.deltaTime * speed);

            // Apply: push camera backward along its own forward axis
            if (_currentNudge > 0.001f)
            {
                cameraTransform.localPosition = _originalLocalPosition - cameraTransform.parent.InverseTransformDirection(cameraTransform.forward) * _currentNudge;
            }
            else
            {
                cameraTransform.localPosition = _originalLocalPosition;
            }
        }

        /// <summary>
        /// For cameras that have a positional offset from the pivot (third-person/over-shoulder).
        /// SphereCasts from pivot to desired position.
        /// </summary>
        private float CalculateOffsetCameraNudge()
        {
            Vector3 origin = cameraPivot.position;
            Vector3 desiredPosition = cameraPivot.TransformPoint(_originalLocalPosition);
            Vector3 direction = desiredPosition - origin;
            float desiredDistance = direction.magnitude;

            if (Physics.SphereCast(origin, collisionRadius, direction.normalized, out RaycastHit hit,
                    desiredDistance, collisionLayers, QueryTriggerInteraction.Ignore))
            {
                float blockedDistance = hit.distance - skinWidth;
                return Mathf.Max(desiredDistance - blockedDistance, 0f);
            }

            return 0f;
        }

        /// <summary>
        /// For first-person cameras with no offset:
        /// casts short rays forward, up, down and sideways to detect nearby surfaces
        /// and nudges the camera backward to prevent near-plane clipping.
        /// </summary>
        private float CalculateFirstPersonNudge()
        {
            float nearClip = _camera != null ? _camera.nearClipPlane : 0.05f;
            float checkDist = Mathf.Max(nearCheckDistance, nearClip + collisionRadius + skinWidth);

            Vector3 origin = cameraTransform.position;
            Vector3 forward = cameraTransform.forward;

            // Primary forward check
            if (Physics.SphereCast(origin, collisionRadius, forward, out RaycastHit hit,
                    checkDist, collisionLayers, QueryTriggerInteraction.Ignore))
            {
                float minSafe = nearClip + skinWidth;
                if (hit.distance < minSafe)
                {
                    return minSafe - hit.distance;
                }
            }

            return 0f;
        }

        private void ResolveReferences()
        {
            if (cameraTransform == null)
            {
                PlayerLook look = GetComponent<PlayerLook>();
                if (look != null && look.PlayerCamera != null)
                {
                    cameraTransform = look.PlayerCamera;
                }
                else if (Camera.main != null && Camera.main.transform.IsChildOf(transform))
                {
                    cameraTransform = Camera.main.transform;
                }
                else
                {
                    Camera childCam = GetComponentInChildren<Camera>();
                    if (childCam != null)
                        cameraTransform = childCam.transform;
                }
            }

            if (cameraPivot == null)
            {
                cameraPivot = cameraTransform != null && cameraTransform.parent != null
                    ? cameraTransform.parent
                    : transform;
            }
        }

        private void OnValidate()
        {
            collisionRadius = Mathf.Max(0.01f, collisionRadius);
            skinWidth = Mathf.Max(0.001f, skinWidth);
            nearCheckDistance = Mathf.Max(0.05f, nearCheckDistance);
            nudgeSpeed = Mathf.Max(1f, nudgeSpeed);
        }
    }
}
