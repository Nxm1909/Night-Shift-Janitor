using NightShiftJanitor.Core;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Rendering
{
    /// <summary>
    /// Indoor darkness fog (Hidden/NightShiftJanitor/DarknessFog): distance sinks into near-black in a few dithered
    /// bands, the PSX-horror way of limiting sight instead of lowering the lights. How thick it is follows
    /// <see cref="LightingModeController.IndoorDarkness"/>: with the nearby lamps off or the breaker down it closes in
    /// a few metres away; in a lit corridor only the far end fades. Lit surfaces (a far lamp, the flashlight's spot)
    /// stay visible. One full-screen pass on the gameplay camera, indoors only; nothing at all outdoors or in menus.
    /// </summary>
    public sealed class DarknessFogRendererFeature : FullScreenPassRendererFeature
    {
        [Header("Dark (lamps off, breaker down)")]
        [SerializeField, Min(0f)] private float darkClearDistance = 2.5f;
        [SerializeField, Min(0.1f)] private float darkFullDistance = 22f;
        [Header("Lit corridor")]
        [SerializeField, Range(0f, 1f)] private float litStrength = 0.5f;
        [SerializeField, Min(0f)] private float litClearDistance = 14f;
        [SerializeField, Min(0.1f)] private float litFullDistance = 60f;
        [Header("Look")]
        [SerializeField] private Color darknessColor = new Color(0.004f, 0.005f, 0.008f, 1f);
        [SerializeField, Range(0.3f, 3f)] private float falloffCurve = 1.3f;
        [SerializeField, Range(1, 8)] private int bands = 4;
        [Tooltip("Height of the dither grid; matches the game's low-resolution look.")]
        [SerializeField, Min(0f)] private float ditherGridHeight = 360f;
        [Tooltip("Scene luminance from which a lit surface starts to stay out of the darkness, and where it fully does.")]
        [SerializeField, Min(0f)] private float litProtectionFrom = 0.12f;
        [SerializeField, Min(0f)] private float litProtectionFull = 0.45f;
        [SerializeField, Range(0f, 1f)] private float litProtection = 0.85f;

        private static readonly int ColorId = Shader.PropertyToID("_FogColor");
        private static readonly int StartId = Shader.PropertyToID("_FogStart");
        private static readonly int EndId = Shader.PropertyToID("_FogEnd");
        private static readonly int CurveId = Shader.PropertyToID("_FogCurve");
        private static readonly int StrengthId = Shader.PropertyToID("_FogStrength");
        private static readonly int BandsId = Shader.PropertyToID("_FogBands");
        private static readonly int DitherHeightId = Shader.PropertyToID("_DitherHeight");
        private static readonly int LitLowId = Shader.PropertyToID("_LitLow");
        private static readonly int LitHighId = Shader.PropertyToID("_LitHigh");
        private static readonly int LitKeepId = Shader.PropertyToID("_LitKeep");

        public override void Create()
        {
            // After transparents (floor stains and decals fade too), before post-processing (bloom sees the result).
            // The guidance and dark-item outlines draw after post-processing, so they stay visible in the dark.
            injectionPoint = InjectionPoint.BeforeRenderingPostProcessing;
            requirements = ScriptableRenderPassInput.Depth;
            fetchColorBuffer = true;
            passIndex = 0;
            base.Create();
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            Camera camera = renderingData.cameraData.camera;
            if (passMaterial == null || renderingData.cameraData.renderType == CameraRenderType.Overlay ||
                camera == null || camera != LightingModeController.FogCamera)
                return;
            float darkness = Mathf.Clamp01(LightingModeController.IndoorDarkness);
            float strength = Mathf.Lerp(litStrength, 1f, darkness);
            if (strength <= 0.001f) return;

            passMaterial.SetColor(ColorId, darknessColor);
            float start = Mathf.Lerp(litClearDistance, darkClearDistance, darkness);
            passMaterial.SetFloat(StartId, start);
            passMaterial.SetFloat(EndId, Mathf.Max(start + 0.1f, Mathf.Lerp(litFullDistance, darkFullDistance, darkness)));
            passMaterial.SetFloat(CurveId, falloffCurve);
            passMaterial.SetFloat(StrengthId, strength);
            passMaterial.SetFloat(BandsId, bands);
            passMaterial.SetFloat(DitherHeightId, ditherGridHeight);
            passMaterial.SetFloat(LitLowId, litProtectionFrom);
            passMaterial.SetFloat(LitHighId, Mathf.Max(litProtectionFrom + 0.001f, litProtectionFull));
            passMaterial.SetFloat(LitKeepId, litProtection);
            base.AddRenderPasses(renderer, ref renderingData);
        }
    }
}
