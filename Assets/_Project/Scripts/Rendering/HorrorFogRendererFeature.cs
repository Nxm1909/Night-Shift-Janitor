using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Rendering
{
    /// <summary>Uses URP's built-in Render Graph full-screen pass with the current sky's fog data.</summary>
    public sealed class HorrorFogRendererFeature : FullScreenPassRendererFeature
    {
        [SerializeField, Min(0f)] private float densityMultiplier = 1.7f;
        [SerializeField, Min(0f)] private float minimumDensity = 0.024f;
        [SerializeField, Min(0f)] private float clearNearDistance = 5f;
        [SerializeField, Range(0f, 1f)] private float maximumOpacity = 0.75f;

        private static readonly int ColorId = Shader.PropertyToID("_FogColor");
        private static readonly int DensityId = Shader.PropertyToID("_FogDensity");
        private static readonly int StartId = Shader.PropertyToID("_FogStart");
        private static readonly int OpacityId = Shader.PropertyToID("_FogMaxOpacity");

        public override void Create()
        {
            injectionPoint = InjectionPoint.BeforeRenderingTransparents;
            requirements = ScriptableRenderPassInput.Depth;
            fetchColorBuffer = true;
            passIndex = 0;
            base.Create();
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (renderingData.cameraData.renderType == CameraRenderType.Overlay || passMaterial == null)
                return;

            // SkyRenderer already crossfades these values. No second day/night controller is needed.
            passMaterial.SetColor(ColorId, RenderSettings.fogColor);
            passMaterial.SetFloat(DensityId, Mathf.Max(minimumDensity, RenderSettings.fogDensity * densityMultiplier));
            passMaterial.SetFloat(StartId, Mathf.Max(0f, clearNearDistance));
            passMaterial.SetFloat(OpacityId, Mathf.Clamp01(maximumOpacity));
            base.AddRenderPasses(renderer, ref renderingData);
        }
    }
}
