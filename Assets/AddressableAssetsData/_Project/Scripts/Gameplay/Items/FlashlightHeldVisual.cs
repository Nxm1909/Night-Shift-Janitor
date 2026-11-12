using UnityEngine;
using UnityEngine.Rendering;

namespace NightShiftJanitor.Gameplay.Items
{
    [DisallowMultipleComponent]
    public sealed class FlashlightHeldVisual : MonoBehaviour
    {
        [SerializeField] private Light flashlight;
        [SerializeField] private bool startsOn;

        public bool IsOn { get; private set; }
        public Light BeamLight => flashlight;

        private Camera _aimCamera;
        private Light _floorFill;
        private Vector3 _beamLocalPosition;
        private Quaternion _beamLocalRotation;

        private void Awake()
        {
            flashlight ??= GetComponentInChildren<Light>(true);
            if (flashlight != null && flashlight.type != LightType.Spot)
            {
                Debug.LogWarning($"{name} expects a Spot Light for its forward beam.", this);
            }

            if (flashlight != null)
            {
                _beamLocalPosition = flashlight.transform.localPosition;
                _beamLocalRotation = flashlight.transform.localRotation;
                var fill = new GameObject("Flashlight Floor Fill");
                fill.transform.SetParent(flashlight.transform, false);
                _floorFill = fill.AddComponent<Light>();
                _floorFill.type = LightType.Spot;
                _floorFill.lightUnit = flashlight.lightUnit;
                _floorFill.color = flashlight.color;
                _floorFill.intensity = flashlight.intensity * 0.24f;
                _floorFill.range = flashlight.range * 0.5f;
                _floorFill.spotAngle = 80f;
                _floorFill.innerSpotAngle = 48f;
                _floorFill.shadows = LightShadows.None;
                _floorFill.cullingMask = flashlight.cullingMask;
                _floorFill.renderingLayerMask = flashlight.renderingLayerMask;
            }

            // The view model sits in front of the projection and must not shadow the scene.
            foreach (Renderer renderer in GetComponentsInChildren<Renderer>(true))
                renderer.shadowCastingMode = ShadowCastingMode.Off;

            SetLit(startsOn);
        }

        private void LateUpdate()
        {
            if (IsOn && flashlight != null) AlignBeamToView();
        }

        private void AlignBeamToView()
        {
            if (_aimCamera == null) _aimCamera = Camera.main;
            if (_aimCamera == null) return;

            // Project from the viewing point to avoid parallax shadows from nearby walls and pillars.
            Transform view = _aimCamera.transform;
            flashlight.transform.SetPositionAndRotation(view.position, view.rotation);
            if (_floorFill != null)
            {
                // Overlap the lower edge of the main cone so shallow angles still light the floor.
                Vector3 downBeam = Vector3.RotateTowards(view.forward, Vector3.down, 25f * Mathf.Deg2Rad, 0f);
                _floorFill.transform.rotation = Quaternion.LookRotation(downBeam, view.up);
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
            if (flashlight == null) return;
            flashlight.enabled = value;
            if (_floorFill != null) _floorFill.enabled = value;
            if (value) AlignBeamToView();
            else flashlight.transform.SetLocalPositionAndRotation(_beamLocalPosition, _beamLocalRotation);
        }
    }
}
