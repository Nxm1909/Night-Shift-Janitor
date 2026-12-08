using UnityEngine;

namespace NightShiftJanitor.Rendering
{
    /// <summary>Keeps the diffuser dark when its actual light is switched off or flickers.</summary>
    [DisallowMultipleComponent]
    public sealed class CeilingFixtureVisual : MonoBehaviour
    {
        [SerializeField] private Light source;
        [SerializeField] private NightShiftJanitor.Gameplay.LightSwitchInteract owner;
        [SerializeField] private Renderer[] surfaces;
        [SerializeField] private Light ceilingFill;
        [SerializeField, Min(0f)] private float ceilingFillIntensityRatio = 0.1f;
        private MaterialPropertyBlock _block;
        private bool[][] _hasEmission;
        private MaterialPropertyBlock[][] _originalProperties;
        private bool? _lastOn;
        private static readonly int Emission = Shader.PropertyToID("_EmissionColor");

        private void Awake()
        {
            if (source == null) source = GetComponentInChildren<Light>(true);
            if (surfaces == null || surfaces.Length == 0) surfaces = GetComponentsInChildren<Renderer>(true);
            _block = new MaterialPropertyBlock();
            _hasEmission = new bool[surfaces.Length][];
            _originalProperties = new MaterialPropertyBlock[surfaces.Length][];
            for (int i = 0; i < surfaces.Length; i++)
            {
                if (surfaces[i] == null) continue;
                var materials = surfaces[i].sharedMaterials;
                _hasEmission[i] = new bool[materials.Length];
                _originalProperties[i] = new MaterialPropertyBlock[materials.Length];
                for (int j = 0; j < materials.Length; j++)
                {
                    var material = materials[j];
                    if (material == null || !material.HasProperty(Emission)) continue;
                    _hasEmission[i][j] = true;
                    var original = new MaterialPropertyBlock();
                    surfaces[i].GetPropertyBlock(original, j);
                    _originalProperties[i][j] = original;
                }
            }
            LateUpdate();
        }

        private void LateUpdate()
        {
            // An event restoring a cached light state must not override the player's off switch.
            if (owner != null && !owner.LightsOn && source != null) source.enabled = false;
            bool on = source != null && source.isActiveAndEnabled && source.intensity > .001f;
            if (ceilingFill != null)
            {
                if (ceilingFill.enabled != on) ceilingFill.enabled = on;
                if (on)
                {
                    float intensity = source.intensity * ceilingFillIntensityRatio;
                    if (!Mathf.Approximately(ceilingFill.intensity, intensity))
                        ceilingFill.intensity = intensity;
                }
            }
            if (_lastOn == on && on) return;
            bool wasInitialized = _lastOn.HasValue;
            _lastOn = on;
            if (on)
            {
                if (!wasInitialized) return;
                for (int i = 0; i < surfaces.Length; i++)
                {
                    if (surfaces[i] == null || _hasEmission[i] == null) continue;
                    for (int j = 0; j < _hasEmission[i].Length; j++)
                    {
                        if (!_hasEmission[i][j]) continue;
                        var original = _originalProperties[i][j];
                        surfaces[i].SetPropertyBlock(original.isEmpty ? null : original, j);
                    }
                }
                return;
            }
            for (int i = 0; i < surfaces.Length; i++)
            {
                if (surfaces[i] == null || _hasEmission[i] == null) continue;
                for (int j = 0; j < _hasEmission[i].Length; j++)
                {
                    if (!_hasEmission[i][j]) continue;
                    surfaces[i].GetPropertyBlock(_block, j);
                    _block.SetColor(Emission, Color.black);
                    surfaces[i].SetPropertyBlock(_block, j);
                }
            }
        }
    }
}
