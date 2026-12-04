using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Rendering
{
    /// <summary>Blur the world camera once, before the CRT UI overlay camera is composited.</summary>
    public sealed class WorldVisionBlurRendererFeature : FullScreenPassRendererFeature
    {
        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (renderingData.cameraData.cameraType != CameraType.Game ||
                renderingData.cameraData.renderType == CameraRenderType.Overlay) return;
            base.AddRenderPasses(renderer, ref renderingData);
        }
    }
}
