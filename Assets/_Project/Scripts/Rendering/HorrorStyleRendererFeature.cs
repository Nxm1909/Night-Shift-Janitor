using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Rendering
{
    public sealed class HorrorStyleRendererFeature : FullScreenPassRendererFeature
    {
        [SerializeField, Range(0f, 1f)] private float strength = 1f;
        [SerializeField, Min(0f)] private float virtualHeight = 360f;
        [SerializeField, Range(0f, 1f)] private float softness = 0f;
        [SerializeField, Min(0f)] private float farBlurStart = 6f;
        [SerializeField, Min(0f)] private float farBlurEnd = 28f;
        [SerializeField, Range(0f, 6f)] private float farBlurRadius = 3f;
        [SerializeField, Range(0f, 1f)] private float farBlurStrength = 1f;
        [SerializeField, Range(2, 32)] private int shadowBands = 8;
        [SerializeField, Min(0.001f)] private float shadowThreshold = 0.35f;
        [SerializeField, Range(0f, 1f)] private float shadowStylization = 0.45f;
        [SerializeField, Range(0f, 0.1f)] private float grain = 0.0015f;
        [SerializeField, Range(0f, 0.02f)] private float dither = 0.0005f;

        private static readonly int StrengthId = Shader.PropertyToID("_StyleStrength");
        private static readonly int HeightId = Shader.PropertyToID("_VirtualHeight");
        private static readonly int SoftnessId = Shader.PropertyToID("_Softness");
        private static readonly int GrainId = Shader.PropertyToID("_Grain");
        private static readonly int DitherId = Shader.PropertyToID("_Dither");
        private static readonly int BlurStartId = Shader.PropertyToID("_FarBlurStart");
        private static readonly int BlurEndId = Shader.PropertyToID("_FarBlurEnd");
        private static readonly int BlurRadiusId = Shader.PropertyToID("_FarBlurRadius");
        private static readonly int BlurStrengthId = Shader.PropertyToID("_FarBlurStrength");
        private static readonly int ShadowBandsId = Shader.PropertyToID("_ShadowBands");
        private static readonly int ShadowThresholdId = Shader.PropertyToID("_ShadowThreshold");
        private static readonly int ShadowStyleId = Shader.PropertyToID("_ShadowStylization");

        public override void Create()
        {
            injectionPoint = InjectionPoint.BeforeRenderingPostProcessing;
            requirements = ScriptableRenderPassInput.Depth;
            fetchColorBuffer = true;
            passIndex = 1;
            base.Create();
        }

        /// <summary>Wire a graphics/accessibility slider to this without altering gameplay vision.</summary>
        public void SetStrength(float value) => strength = Mathf.Clamp01(value);

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (renderingData.cameraData.renderType == CameraRenderType.Overlay || passMaterial == null || strength <= 0f)
                return;

            passMaterial.SetFloat(StrengthId, strength);
            passMaterial.SetFloat(HeightId, Mathf.Max(0f, virtualHeight));
            passMaterial.SetFloat(SoftnessId, softness);
            passMaterial.SetFloat(GrainId, grain);
            passMaterial.SetFloat(DitherId, dither);
            passMaterial.SetFloat(BlurStartId, farBlurStart);
            passMaterial.SetFloat(BlurEndId, Mathf.Max(farBlurStart + 0.01f, farBlurEnd));
            passMaterial.SetFloat(BlurRadiusId, farBlurRadius);
            passMaterial.SetFloat(BlurStrengthId, farBlurStrength);
            passMaterial.SetFloat(ShadowBandsId, shadowBands);
            passMaterial.SetFloat(ShadowThresholdId, shadowThreshold);
            passMaterial.SetFloat(ShadowStyleId, shadowStylization);
            base.AddRenderPasses(renderer, ref renderingData);
        }
    }
}
