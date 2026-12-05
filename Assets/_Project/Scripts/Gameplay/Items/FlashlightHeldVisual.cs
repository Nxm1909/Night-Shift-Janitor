using UnityEngine;
using NightShiftJanitor.Core;

namespace NightShiftJanitor.Gameplay.Items
{
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(40)]
    public sealed class FlashlightHeldVisual : MonoBehaviour
    {
        [SerializeField] private Light flashlight;
        [SerializeField] private bool startsOn;
        [SerializeField] private LayerMask aimMask = Physics.DefaultRaycastLayers;
        [SerializeField, Min(0.1f)] private float closeDimmingDistance = 4f;
        [SerializeField, Min(0.01f)] private float wallClearance = 0.85f;
        [SerializeField, Min(0f)] private float maxRetraction = 0.42f;
        [SerializeField, Range(0f, 1f)] private float swayAmount = 0f;
        [SerializeField, Min(0.01f)] private float aimFollowTime = 0.11f;
        [SerializeField, Min(0f)] private float beamStepSway = 1.4f;
        [SerializeField] private bool emitFromFlashlightForward = true;

        public bool IsOn { get; private set; }
        public Light BeamLight => flashlight;

        private Camera _aimCamera;
        private float _fullBeamIntensity;
        private PlayerLook _playerLook;
        private Vector3 _restPosition;
        private Vector3 _restLensPosition;
        private Quaternion _restLensRotation;
        private Quaternion _followRotation;
        private bool _hasFollowRotation;
        private Quaternion _beamRotation;
        private bool _hasBeamRotation;
        private Vector2 _filteredStep;
        private Vector2 _heldStep;
        private float _retraction;
        private float _retractionVelocity;
        private bool _beamSuppressed;
        private Quaternion _beamInHeldSpace;

        private void Awake()
        {
            flashlight ??= GetComponentInChildren<Light>(true);
            _fullBeamIntensity = flashlight != null ? flashlight.intensity : 0f;
            if (flashlight != null)
            {
                _restLensPosition = flashlight.transform.localPosition;
                _restLensRotation = flashlight.transform.localRotation;
                _beamInHeldSpace = Quaternion.LookRotation(transform.InverseTransformDirection(flashlight.transform.forward),
                    transform.InverseTransformDirection(flashlight.transform.up));
            }
            _playerLook = GetComponentInParent<PlayerLook>();
            _restPosition = transform.localPosition;
            if (flashlight != null && flashlight.type != LightType.Spot)
            {
                Debug.LogWarning($"{name} expects a Spot Light for its forward beam.", this);
            }

            SetLit(startsOn);
        }

        private void LateUpdate()
        {
            if (flashlight == null)
            {
                return;
            }

            if (_aimCamera == null)
            {
                Transform playerCamera = _playerLook != null ? _playerLook.PlayerCamera : null;
                _aimCamera = playerCamera != null ? playerCamera.GetComponent<Camera>() : Camera.main;
            }
            if (_aimCamera == null)
            {
                return;
            }

            float range = flashlight.range;
            Ray crosshairRay = _aimCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f));
            if (_playerLook != null && transform.parent != null)
            {
                UpdateHeldMotion(crosshairRay);
                KeepLensInFrontOfWall(crosshairRay.origin);
            }

            if (!IsOn) return;

            Transform lens = flashlight.transform;
            float deltaTime = Time.deltaTime;
            bool firstFrame = !_hasBeamRotation;

            if (emitFromFlashlightForward)
            {
                lens.localRotation = _restLensRotation;
                _hasBeamRotation = true;
            }
            else
            {
                Vector3 target = crosshairRay.GetPoint(range);
                if (Physics.Raycast(crosshairRay, out RaycastHit aimHit, range, aimMask,
                    QueryTriggerInteraction.Ignore))
                {
                    target = aimHit.point;
                }

                Vector3 direction = target - lens.position;
                if (direction.sqrMagnitude <= 0.0001f) direction = crosshairRay.direction;

                // Filter the emitted rotation in world space so a change in hit depth cannot snap the beam.
                Quaternion targetRotation = Quaternion.LookRotation(direction, _aimCamera.transform.up);
                _beamRotation = firstFrame ? targetRotation : Quaternion.Slerp(_beamRotation, targetRotation,
                    1f - Mathf.Exp(-deltaTime / aimFollowTime));
                _hasBeamRotation = true;
                Quaternion emittedRotation = _beamRotation;
                if (_playerLook != null)
                {
                    // Keep the light moving with the hand independently of aim smoothing.
                    emittedRotation *= Quaternion.Euler(_heldStep.x * beamStepSway,
                        _heldStep.y * beamStepSway * 0.55f, 0f);
                }
                lens.rotation = emittedRotation;
            }

            // Dim against the surface the emitted light is actually sweeping over.
            bool hasSurface = Physics.Raycast(lens.position, lens.forward, out RaycastHit beamHit,
                closeDimmingDistance, aimMask, QueryTriggerInteraction.Ignore);
            float distanceRatio = hasSurface ? Mathf.Clamp01(beamHit.distance / closeDimmingDistance) : 1f;
            float intensity = _fullBeamIntensity * distanceRatio * distanceRatio;
            float brightnessTime = intensity < flashlight.intensity ? 0.025f : 0.1f;
            flashlight.intensity = firstFrame ? intensity : Mathf.Lerp(flashlight.intensity, intensity,
                1f - Mathf.Exp(-deltaTime / brightnessTime));
        }

        private void UpdateHeldMotion(Ray viewRay)
        {
            Transform view = _aimCamera.transform;
            float targetRetraction = 0f;
            if (Physics.Raycast(viewRay, out RaycastHit wall, wallClearance, aimMask, QueryTriggerInteraction.Ignore))
                targetRetraction = Mathf.Min(maxRetraction, wallClearance - wall.distance);

            float deltaTime = Time.deltaTime;
            Vector2 stepMotion = new Vector2(_playerLook.StepBob, _playerLook.StepSway);
            _filteredStep = Vector2.Lerp(_filteredStep, stepMotion, 1f - Mathf.Exp(-deltaTime / 0.085f));
            Vector2 runningStep = new Vector2(_filteredStep.x * 0.48f, _filteredStep.y * 0.75f);
            _heldStep = Vector2.Lerp(stepMotion, runningStep, _playerLook.SprintMotion);

            float response = targetRetraction > _retraction ? 0.055f : 0.13f;
            _retraction = Mathf.SmoothDamp(_retraction, targetRetraction, ref _retractionVelocity, response, Mathf.Infinity, deltaTime);

            if (!_hasFollowRotation)
            {
                _followRotation = view.rotation;
                _hasFollowRotation = true;
            }

            _followRotation = Quaternion.Slerp(_followRotation, view.rotation, 1f - Mathf.Exp(-deltaTime / aimFollowTime));
            Vector3 lag = (Quaternion.Inverse(view.rotation) * _followRotation).eulerAngles;
            float pitch = Mathf.Clamp(Mathf.DeltaAngle(0f, lag.x), -5f, 5f) * swayAmount;
            float yaw = Mathf.Clamp(Mathf.DeltaAngle(0f, lag.y), -6f, 6f) * swayAmount;
            float step = _heldStep.x * swayAmount;

            Vector3 offset = view.right * (yaw * 0.002f - step * 0.009f)
                + view.up * (pitch * -0.0015f + step * 0.008f)
                - viewRay.direction * _retraction;
            transform.localPosition = _restPosition + transform.parent.InverseTransformVector(offset);
            transform.rotation = Quaternion.LookRotation(viewRay.direction, view.up) *
                Quaternion.Euler(pitch, yaw + step * 0.75f, -yaw * 0.3f) * Quaternion.Inverse(_beamInHeldSpace);
        }

        private void KeepLensInFrontOfWall(Vector3 viewOrigin)
        {
            Transform lens = flashlight.transform;
            if (lens == transform) return;

            lens.localPosition = _restLensPosition;
            Vector3 toLens = lens.position - viewOrigin;
            if (Physics.Raycast(viewOrigin, toLens.normalized, out RaycastHit wall, toLens.magnitude,
                    aimMask, QueryTriggerInteraction.Ignore))
            {
                lens.position = viewOrigin + toLens.normalized * Mathf.Max(0f, wall.distance - 0.08f);
            }
        }

        private void OnDestroy()
        {
            SetLit(false);
        }

        public void Toggle()
        {
            SetLit(!IsOn);
        }

        public void SetLit(bool value)
        {
            if (IsOn != value) _hasBeamRotation = false;
            IsOn = value;
            RefreshBeam();
        }

        internal void SetBeamSuppressed(bool suppressed)
        {
            _beamSuppressed = suppressed;
            RefreshBeam();
        }

        private void RefreshBeam()
        {
            if (flashlight != null)
            {
                flashlight.enabled = IsOn && !_beamSuppressed;
            }
        }
    }
}
