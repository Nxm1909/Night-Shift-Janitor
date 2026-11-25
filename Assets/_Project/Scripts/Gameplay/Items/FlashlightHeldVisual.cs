using UnityEngine;

namespace NightShiftJanitor.Gameplay.Items
{
    [DisallowMultipleComponent]
    public sealed class FlashlightHeldVisual : MonoBehaviour
    {
        [SerializeField] private Light flashlight;
        [SerializeField] private bool startsOn;
        [SerializeField] private LayerMask aimMask = Physics.DefaultRaycastLayers;

        public bool IsOn { get; private set; }
        public Light BeamLight => flashlight;

        private Camera _aimCamera;
        private bool _beamSuppressed;

        private void Awake()
        {
            flashlight ??= GetComponentInChildren<Light>(true);
            if (flashlight != null && flashlight.type != LightType.Spot)
            {
                Debug.LogWarning($"{name} expects a Spot Light for its forward beam.", this);
            }

            SetLit(startsOn);
        }

        private void LateUpdate()
        {
            if (!IsOn || flashlight == null)
            {
                return;
            }

            _aimCamera ??= Camera.main;
            if (_aimCamera == null)
            {
                return;
            }

            float range = flashlight.range;
            Ray crosshairRay = _aimCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f));
            Vector3 target = crosshairRay.GetPoint(range);
            if (Physics.Raycast(crosshairRay, out RaycastHit crosshairHit, range, aimMask, QueryTriggerInteraction.Ignore))
            {
                target = crosshairHit.point;
            }

            Vector3 direction = target - flashlight.transform.position;
            if (direction.sqrMagnitude <= 0.0001f)
            {
                return;
            }

            // Keep the beam from shining through a surface between its lens and the crosshair target.
            if (Physics.Raycast(flashlight.transform.position, direction.normalized, out RaycastHit beamHit,
                    direction.magnitude, aimMask, QueryTriggerInteraction.Ignore))
            {
                direction = beamHit.point - flashlight.transform.position;
            }

            if (direction.sqrMagnitude > 0.0001f)
            {
                flashlight.transform.rotation = Quaternion.LookRotation(direction, _aimCamera.transform.up);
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
