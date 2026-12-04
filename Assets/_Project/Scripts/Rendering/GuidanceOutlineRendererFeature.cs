using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Rendering
{
    public sealed class GuidanceOutlineRendererFeature : ScriptableRendererFeature
    {
        [SerializeField] private Shader maskShader;
        [SerializeField] private Shader compositeShader;
        private Material _mask;
        private Material _composite;
        private OutlinePass _pass;
        public override void Create()
        {
            _pass = null;
            CoreUtils.Destroy(_mask); CoreUtils.Destroy(_composite);
            if (maskShader == null || compositeShader == null) return;
            _mask = CoreUtils.CreateEngineMaterial(maskShader);
            _composite = CoreUtils.CreateEngineMaterial(compositeShader);
            _pass = new OutlinePass(_mask, _composite);
        }
        protected override void Dispose(bool disposing)
        {
            _pass = null;
            CoreUtils.Destroy(_mask); CoreUtils.Destroy(_composite);
        }
        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (_pass != null && _mask != null && _composite != null && renderingData.cameraData.cameraType == CameraType.Game &&
                renderingData.cameraData.renderType != CameraRenderType.Overlay && GuidanceTarget.Targets.Count > 0)
                renderer.EnqueuePass(_pass);
        }
        private sealed class OutlinePass : ScriptableRenderPass
        {
            private readonly Material _mask, _composite;
            private sealed class MaskData { public Material material; public Renderer[] renderers; }
            private sealed class CompositeData { public Material material; public TextureHandle mask; public Vector4 texelSize; }
            public OutlinePass(Material mask, Material composite)
            {
                _mask=mask; _composite=composite;
                // The original pixel/fog/style materials and their injection points remain untouched.
                renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingPostProcessing + 1);
            }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                if (_mask == null || _composite == null) return;
                var visible = new System.Collections.Generic.List<Renderer>();
                foreach (var target in GuidanceTarget.Targets)
                    if (target != null && target.isActiveAndEnabled && target.IsHighlighted && !target.IsCleaningTarget)
                        foreach (var renderer in target.OutlineRenderers)
                            if (renderer != null && renderer.enabled && renderer.gameObject.activeInHierarchy)
                                visible.Add(renderer);
                if (visible.Count == 0) return;
                var desc = graph.GetTextureDesc(resources.activeColorTexture);
                var cameraDescriptor = frameData.Get<UniversalCameraData>().cameraTargetDescriptor;
                desc.sizeMode = TextureSizeMode.Explicit;
                desc.width = Mathf.Max(1, cameraDescriptor.width);
                desc.height = Mathf.Max(1, cameraDescriptor.height);
                desc.name = "Guidance silhouette mask";
                desc.colorFormat = GraphicsFormat.R8_UNorm;
                desc.depthBufferBits = DepthBits.None;
                desc.msaaSamples = MSAASamples.None;
                desc.clearBuffer = true; desc.clearColor = Color.clear;
                var mask = graph.CreateTexture(desc);
                using (var builder = graph.AddRasterRenderPass<MaskData>("Guidance through-wall mask", out var data))
                {
                    data.material = _mask;
                    data.renderers = visible.ToArray();
                    builder.SetRenderAttachment(mask, 0, AccessFlags.Write);
                    builder.SetRenderFunc(static (MaskData pass, RasterGraphContext context) =>
                    {
                        if (pass.material == null) return;
                        // Explicit DrawRenderer bypasses occlusion culling; ZTest Always needs no scene depth.
                        foreach (var renderer in pass.renderers)
                        {
                            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                            for (int i=0; i<renderer.sharedMaterials.Length; i++)
                                context.cmd.DrawRenderer(renderer, pass.material, i, 0);
                        }
                    });
                }
                using (var builder = graph.AddRasterRenderPass<CompositeData>("Guidance crisp outline overlay", out var data))
                {
                    data.material = _composite; data.mask = mask;
                    data.texelSize = new Vector4(1f / Mathf.Max(1, desc.width), 1f / Mathf.Max(1, desc.height), desc.width, desc.height);
                    builder.UseTexture(mask, AccessFlags.Read);
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.SetRenderFunc(static (CompositeData pass, RasterGraphContext context) => {
                        if (pass.material == null) return;
                        pass.material.SetVector("_GuidanceMaskTexelSize", pass.texelSize);
                        Blitter.BlitTexture(context.cmd, pass.mask, new Vector4(1,1,0,0), pass.material, 0);
                    });
                }
            }
        }
    }
}
