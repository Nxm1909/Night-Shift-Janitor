using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Gameplay.Stress
{
    public sealed partial class SmillyFirstEntryEncounter
    {
        // Light Layer 5 is reserved for this close-up. No room geometry uses it.
        private const uint ScareRenderingLayer = 1u << 5;
        [Header("Jumpscare Lighting")]
        [SerializeField, Min(0f)] private float scareLightIntensity = 1.2f;
        [SerializeField] private Color scareLightColor = new(1f, 0.96f, 0.9f);
        private Light _scareLight;
        private Renderer[] _scareRenderers;
        private uint[] _scareOriginalLayers;

        private void BeginScareLighting()
        {
            EndScareLighting();
            if (smilly == null || classroomCamera == null) return;
            _scareRenderers = smilly.GetComponentsInChildren<Renderer>(true);
            _scareOriginalLayers = new uint[_scareRenderers.Length];
            for (int i = 0; i < _scareRenderers.Length; i++)
            {
                _scareOriginalLayers[i] = _scareRenderers[i].renderingLayerMask;
                // Exclude room/spill/held-item lights while the model is in front of the lens.
                _scareRenderers[i].renderingLayerMask = ScareRenderingLayer;
            }
            if (_scareLight == null)
            {
                var lightObject = new GameObject("Smilly jumpscare key light");
                lightObject.transform.SetParent(transform, false);
                _scareLight = lightObject.AddComponent<Light>();
                _scareLight.type = LightType.Spot;
#if UNITY_EDITOR
                // Editor-only API (player builds fail on it); lights made at runtime are realtime anyway.
                _scareLight.lightmapBakeType = LightmapBakeType.Realtime;
#endif
                _scareLight.shadows = LightShadows.None;
                _scareLight.spotAngle = 85f;
                _scareLight.innerSpotAngle = 65f;
                _scareLight.range = 4f;
                _scareLight.GetUniversalAdditionalLightData().renderingLayers = ScareRenderingLayer;
            }
            _scareLight.color = scareLightColor;
            _scareLight.intensity = scareLightIntensity;
            _scareLight.enabled = true;
            UpdateScareLighting();
        }

        private void UpdateScareLighting()
        {
            if (_scareLight == null || !_scareLight.enabled || classroomCamera == null) return;
            Transform view = classroomCamera.transform;
            // Off-axis illumination leaves a visible light-to-dark gradient across the face.
            // Scale the offset with the close-up distance when framing against a nearby wall.
            float distance = Vector3.Distance(view.position, SmillyFacePosition);
            float scale = Mathf.Min(1f, distance / 1.65f);
            _scareLight.intensity = scareLightIntensity * scale * scale;
            _scareLight.transform.position = view.position +
                (-view.right * 0.5f + view.up * 0.3f - view.forward * 0.1f) * scale;
            _scareLight.transform.rotation = Quaternion.LookRotation(SmillyFacePosition - _scareLight.transform.position, view.up);
        }

        private void EndScareLighting()
        {
            if (_scareLight != null) _scareLight.enabled = false;
            if (_scareRenderers != null)
                for (int i = 0; i < _scareRenderers.Length; i++)
                    if (_scareRenderers[i] != null) _scareRenderers[i].renderingLayerMask = _scareOriginalLayers[i];
            _scareRenderers = null;
            _scareOriginalLayers = null;
        }
    }
}
