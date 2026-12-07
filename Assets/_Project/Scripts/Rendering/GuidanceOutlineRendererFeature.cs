using System;
using System.Collections.Generic;
using NightShiftJanitor.Gameplay;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Rendering
{
    /// <summary>
    /// Crisp screen-space outlines drawn after post-processing (so fog and darkness never hide them), three kinds:
    /// - in the dark: small carried items in view that no lamp lights (or the breaker is down), warm, softly pulsing, with a faint fill
    ///   (<see cref="InteractionHighlight.InDarkness"/>);
    /// - hover: whatever the [E] prompt acts on, so the player sees which object they are about to take or use
    ///   (<see cref="InteractionHighlight.Hovered"/>);
    /// - guidance: the tutorial targets (<see cref="GuidanceTarget"/>), teal, through walls.
    /// Each draws its renderers into a mask (no depth test) and composites the mask's edge over the frame.
    /// </summary>
    public sealed class GuidanceOutlineRendererFeature : ScriptableRendererFeature
    {
        [SerializeField] private Shader maskShader;
        [SerializeField] private Shader compositeShader;
        [Header("Hovered interactable")]
        [SerializeField] private Color hoverColor = new Color(1f, 0.92f, 0.7f, 0.95f);
        [SerializeField, Range(0.5f, 8f)] private float hoverWidthPixels = 1.6f;
        [SerializeField, Range(0f, 8f)] private float hoverGlowPixels = 5f;
        [SerializeField, Range(0f, 0.5f)] private float hoverFill = 0.05f;
        [Header("Items in a blackout")]
        [SerializeField] private Color darkColor = new Color(1f, 0.72f, 0.35f, 0.85f);
        [SerializeField, Range(0.5f, 8f)] private float darkWidthPixels = 1.4f;
        [SerializeField, Range(0f, 8f)] private float darkGlowPixels = 7f;
        [SerializeField, Range(0f, 0.5f)] private float darkFill = 0.16f;

        private Material _mask, _composite, _hoverComposite, _darkComposite;
        private OutlinePass _pass, _hoverPass, _darkPass;

        public override void Create()
        {
            _pass = _hoverPass = _darkPass = null;
            DestroyMaterials();
            if (maskShader == null || compositeShader == null) return;
            _mask = CoreUtils.CreateEngineMaterial(maskShader);
            _composite = CoreUtils.CreateEngineMaterial(compositeShader);
            _hoverComposite = Composite(hoverWidthPixels, hoverGlowPixels, hoverFill);
            _darkComposite = Composite(darkWidthPixels, darkGlowPixels, darkFill);
            _pass = new OutlinePass("Guidance", _mask, _composite, CollectGuidance, null);
            _hoverPass = new OutlinePass("Hover", _mask, _hoverComposite, CollectHover, () => hoverColor);
            _darkPass = new OutlinePass("Blackout item", _mask, _darkComposite, CollectDarkness, DarkColor);
        }

        private Material Composite(float width, float glow, float fill)
        {
            Material material = CoreUtils.CreateEngineMaterial(compositeShader);
            material.SetFloat("_WidthPixels", width);
            material.SetFloat("_GlowPixels", glow);
            material.SetFloat("_FillAlpha", fill);
            return material;
        }

        // Breathes slowly so the items read as "glowing", and fades with the power.
        private Color DarkColor()
        {
            float pulse = 0.78f + 0.22f * Mathf.Sin(Time.unscaledTime * 2.1f);
            Color color = darkColor;
            color.a *= pulse * InteractionHighlight.DarknessFade;
            _darkComposite.SetFloat("_FillAlpha", darkFill * pulse * InteractionHighlight.DarknessFade);
            return color;
        }

        protected override void Dispose(bool disposing)
        {
            _pass = _hoverPass = _darkPass = null;
            DestroyMaterials();
        }

        private void DestroyMaterials()
        {
            CoreUtils.Destroy(_mask); CoreUtils.Destroy(_composite);
            CoreUtils.Destroy(_hoverComposite); CoreUtils.Destroy(_darkComposite);
            _mask = _composite = _hoverComposite = _darkComposite = null;
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            if (_mask == null || renderingData.cameraData.cameraType != CameraType.Game ||
                renderingData.cameraData.renderType == CameraRenderType.Overlay) return;
            if (_darkPass != null && InteractionHighlight.HasDarkness) renderer.EnqueuePass(_darkPass);
            if (_hoverPass != null && InteractionHighlight.HasHover) renderer.EnqueuePass(_hoverPass);
            if (_pass != null && GuidanceTarget.Targets.Count > 0) renderer.EnqueuePass(_pass);
        }

        private static void CollectGuidance(List<Renderer> visible)
        {
            foreach (var target in GuidanceTarget.Targets)
                if (target != null && target.isActiveAndEnabled && target.IsHighlighted && !target.IsCleaningTarget)
                    foreach (var renderer in target.OutlineRenderers)
                        if (renderer != null && renderer.enabled && renderer.gameObject.activeInHierarchy)
                            visible.Add(renderer);
        }

        private static void CollectHover(List<Renderer> visible)
        {
            if (!InteractionHighlight.HasHover) return;
            AddLive(InteractionHighlight.Hovered, visible);
        }

        private static void CollectDarkness(List<Renderer> visible)
        {
            if (!InteractionHighlight.HasDarkness) return;
            AddLive(InteractionHighlight.InDarkness, visible);
        }

        private static void AddLive(List<Renderer> source, List<Renderer> visible)
        {
            foreach (var renderer in source)
                if (renderer != null && renderer.enabled && renderer.gameObject.activeInHierarchy)
                    visible.Add(renderer);
        }

        private sealed class OutlinePass : ScriptableRenderPass
        {
            private readonly string _name;
            private readonly Material _mask, _composite;
            private readonly Action<List<Renderer>> _collect;
            private readonly Func<Color> _color;
            private readonly List<Renderer> _visible = new List<Renderer>();
            private sealed class MaskData { public Material material; public Renderer[] renderers; }
            private sealed class CompositeData
            {
                public Material material; public TextureHandle mask; public Vector4 texelSize;
                public bool setColor; public Color color;
            }

            public OutlinePass(string name, Material mask, Material composite, Action<List<Renderer>> collect, Func<Color> color)
            {
                _name = name; _mask = mask; _composite = composite; _collect = collect; _color = color;
                // The original pixel/fog/style materials and their injection points remain untouched.
                renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingPostProcessing + 1);
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                if (_mask == null || _composite == null) return;
                _visible.Clear();
                _collect(_visible);
                if (_visible.Count == 0) return;
                var desc = graph.GetTextureDesc(resources.activeColorTexture);
                var cameraDescriptor = frameData.Get<UniversalCameraData>().cameraTargetDescriptor;
                desc.sizeMode = TextureSizeMode.Explicit;
                desc.width = Mathf.Max(1, cameraDescriptor.width);
                desc.height = Mathf.Max(1, cameraDescriptor.height);
                desc.name = _name + " silhouette mask";
                desc.colorFormat = GraphicsFormat.R8_UNorm;
                desc.depthBufferBits = DepthBits.None;
                desc.msaaSamples = MSAASamples.None;
                desc.clearBuffer = true; desc.clearColor = Color.clear;
                var mask = graph.CreateTexture(desc);
                using (var builder = graph.AddRasterRenderPass<MaskData>(_name + " outline mask", out var data))
                {
                    data.material = _mask;
                    data.renderers = _visible.ToArray();
                    builder.SetRenderAttachment(mask, 0, AccessFlags.Write);
                    builder.SetRenderFunc(static (MaskData pass, RasterGraphContext context) =>
                    {
                        if (pass.material == null) return;
                        // Explicit DrawRenderer bypasses occlusion culling; ZTest Always needs no scene depth.
                        foreach (var renderer in pass.renderers)
                        {
                            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                            for (int i = 0; i < renderer.sharedMaterials.Length; i++)
                                context.cmd.DrawRenderer(renderer, pass.material, i, 0);
                        }
                    });
                }
                using (var builder = graph.AddRasterRenderPass<CompositeData>(_name + " outline overlay", out var data))
                {
                    data.material = _composite; data.mask = mask;
                    data.texelSize = new Vector4(1f / Mathf.Max(1, desc.width), 1f / Mathf.Max(1, desc.height), desc.width, desc.height);
                    data.setColor = _color != null;
                    if (data.setColor) data.color = _color();
                    builder.UseTexture(mask, AccessFlags.Read);
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.SetRenderFunc(static (CompositeData pass, RasterGraphContext context) =>
                    {
                        if (pass.material == null) return;
                        pass.material.SetVector("_GuidanceMaskTexelSize", pass.texelSize);
                        if (pass.setColor) pass.material.SetColor("_Color", pass.color);
                        Blitter.BlitTexture(context.cmd, pass.mask, new Vector4(1, 1, 0, 0), pass.material, 0);
                    });
                }
            }
        }
    }
}
