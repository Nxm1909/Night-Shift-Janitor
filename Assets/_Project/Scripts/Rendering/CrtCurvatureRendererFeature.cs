using NightShiftJanitor.UI;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Rendering
{
    public sealed class CrtCurvatureRendererFeature : FullScreenPassRendererFeature
    {
        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            var camera = renderingData.cameraData;
            if (DisplayCurvature.Current <= 0f || camera.cameraType != CameraType.Game ||
                !camera.resolveFinalTarget || camera.targetTexture != null) return;

            base.AddRenderPasses(renderer, ref renderingData);
        }
    }
}
