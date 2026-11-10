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
        private Color[][] _baseColors;
        private Color[][] _emissions;
        private bool? _lastOn;
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int Emission = Shader.PropertyToID("_EmissionColor");

        private void Awake()
        {
            if (source == null) source = GetComponentInChildren<Light>(true);
            if (surfaces == null || surfaces.Length == 0) surfaces = GetComponentsInChildren<Renderer>(true);
            _block = new MaterialPropertyBlock();
            _baseColors = new Color[surfaces.Length][];
            _emissions = new Color[surfaces.Length][];
            for (int i = 0; i < surfaces.Length; i++)
            {
                if (surfaces[i] == null) continue;
                var materials = surfaces[i].sharedMaterials;
                _baseColors[i] = new Color[materials.Length];
                _emissions[i] = new Color[materials.Length];
                for (int j = 0; j < materials.Length; j++)
                {
                    var material = materials[j];
                    if (material == null) continue;
                    _baseColors[i][j] = material.HasProperty(BaseColor) ? material.GetColor(BaseColor) :
                        material.HasProperty(ColorId) ? material.GetColor(ColorId) : Color.white;
                    _emissions[i][j] = material.HasProperty(Emission) ? material.GetColor(Emission) : Color.black;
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
            _lastOn = on;
            for (int i = 0; i < surfaces.Length; i++)
            {
                if (surfaces[i] == null || _baseColors[i] == null) continue;
                for (int j = 0; j < _baseColors[i].Length; j++)
                {
                    surfaces[i].GetPropertyBlock(_block, j);
                    Color color = on ? _baseColors[i][j] : new Color(.025f, .025f, .025f, _baseColors[i][j].a);
                    _block.SetColor(BaseColor, color);
                    _block.SetColor(ColorId, color);
                    _block.SetColor(Emission, on ? _emissions[i][j] : Color.black);
                    surfaces[i].SetPropertyBlock(_block, j);
                }
            }
        }
    }
}
