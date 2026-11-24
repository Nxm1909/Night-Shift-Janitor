using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using NightShiftJanitor.EditorTools;

namespace NightShiftJanitor.Rendering.Editor
{
    public sealed class HorrorRenderingTests
    {
        [TestCase("Assets/Settings/PC_Renderer.asset")]
        [TestCase("Assets/Settings/Mobile_Renderer.asset")]
        public void FogAndStyleHaveValidMaterialsAndRunBeforeGameplayBlur(string path)
        {
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
            var fog = renderer.rendererFeatures.OfType<HorrorFogRendererFeature>().Single();
            var style = renderer.rendererFeatures.OfType<HorrorStyleRendererFeature>().Single();
            Assert.That(fog.isActive && style.isActive, Is.True);
            Assert.That(fog.injectionPoint, Is.EqualTo(FullScreenPassRendererFeature.InjectionPoint.BeforeRenderingTransparents));
            Assert.That(fog.requirements, Is.EqualTo(ScriptableRenderPassInput.Depth));
            Assert.That(style.injectionPoint, Is.EqualTo(FullScreenPassRendererFeature.InjectionPoint.BeforeRenderingPostProcessing));
            Assert.That(style.requirements, Is.EqualTo(ScriptableRenderPassInput.Depth));
            foreach (var feature in new FullScreenPassRendererFeature[] { fog, style })
            {
                Assert.That(feature.passMaterial, Is.Not.Null);
                Assert.That(feature.passIndex, Is.LessThan(feature.passMaterial.passCount));
                Assert.That(ShaderUtil.ShaderHasError(feature.passMaterial.shader), Is.False);
            }
            Assert.That(renderer.rendererFeatures.Count(f => f.name == "SleepyBlur"), Is.EqualTo(1));
            Assert.That(renderer.rendererFeatures.Count(f => f.name == "StressVision"), Is.EqualTo(1));
        }

        [Test]
        public void DisabledStylePreservesHdrAndAlphaOnGpu()
        {
            Color source = new Color(2f, 0.5f, 0.25f, 0.6f);
            Color result = RenderStyle(source, 0f);
            AssertColor(result, source);
        }

        [Test]
        public void NeutralStyleDoesNotClampBrightPixelsOrChangeAlphaOnGpu()
        {
            Color source = new Color(3f, 1.5f, 0.25f, 0.4f);
            Color result = RenderStyle(source, 1f);
            AssertColor(result, source);
        }

        [Test]
        public void DepthBlurKeepsNearPixelsSharpAndSoftensFarPixelsOnGpu()
        {
            Color near = RenderStyle(Color.white, 1f, 1f, 2f, true);
            Color far = RenderStyle(Color.white, 1f, 1f, 30f, true);
            Assert.That(near.r, Is.EqualTo(1f).Within(0.003f));
            Assert.That(far.r, Is.LessThan(near.r - 0.2f));
            Assert.That(far.a, Is.EqualTo(1f).Within(0.003f));
        }

        private static Color RenderStyle(Color sourceColor, float strength,
            float farBlur = 0f, float eyeDepth = 2f, bool striped = false)
        {
            if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat))
                Assert.Ignore("GPU does not support the floating-point test target.");
            var material = new Material(AssetDatabase.LoadAssetAtPath<Material>(HorrorRenderingSetup.StyleMaterialPath));
            var source = new Texture2D(8, 8, TextureFormat.RGBAFloat, false, true);
            var depth = new Texture2D(8, 8, TextureFormat.RGBAFloat, false, true);
            var target = new RenderTexture(8, 8, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var readback = new Texture2D(8, 8, TextureFormat.RGBAFloat, false, true);
            var cmd = new CommandBuffer();
            RenderTexture previous = RenderTexture.active;
            try
            {
                source.SetPixels(Enumerable.Range(0, 64)
                    .Select(i => striped && i % 2 == 1 ? Color.black : sourceColor).ToArray());
                source.Apply();
                depth.SetPixels(Enumerable.Repeat(new Color(0.5f, 0f, 0f, 1f), 64).ToArray());
                depth.Apply();
                target.Create();
                material.SetFloat("_StyleStrength", strength);
                material.SetFloat("_VirtualHeight", 0);
                material.SetFloat("_Softness", 0);
                material.SetFloat("_Grain", 0);
                material.SetFloat("_Dither", 0);
                material.SetFloat("_FarBlurStrength", farBlur);
                material.SetFloat("_FarBlurStart", 6);
                material.SetFloat("_FarBlurEnd", 28);
                material.SetFloat("_FarBlurRadius", 3);
                material.SetFloat("_ShadowStylization", 0);
                var properties = new MaterialPropertyBlock();
                properties.SetTexture("_BlitTexture", source);
                properties.SetVector("_BlitTexture_TexelSize", new Vector4(0.125f, 0.125f, 8f, 8f));
                properties.SetVector("_BlitScaleBias", new Vector4(1f, 1f, 0f, 0f));
                cmd.SetRenderTarget(target);
                // Synthetic uniform depth isolates the depth-to-blur response from camera/scene state.
                cmd.SetGlobalTexture("_CameraDepthTexture", depth);
                cmd.SetGlobalVector("_ZBufferParams", new Vector4(0, 0, 0, 1f / eyeDepth));
                cmd.SetGlobalVector("unity_OrthoParams", Vector4.zero);
                cmd.DrawProcedural(Matrix4x4.identity, material, 1, MeshTopology.Triangles, 3, 1, properties);
                cmd.SetGlobalTexture("_CameraDepthTexture", Shader.GetGlobalTexture("_CameraDepthTexture"));
                cmd.SetGlobalVector("_ZBufferParams", Shader.GetGlobalVector("_ZBufferParams"));
                cmd.SetGlobalVector("unity_OrthoParams", Shader.GetGlobalVector("unity_OrthoParams"));
                Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.active = target;
                readback.ReadPixels(new Rect(0, 0, 8, 8), 0, 0);
                readback.Apply();
                return readback.GetPixel(4, 4);
            }
            finally
            {
                RenderTexture.active = previous;
                cmd.Release();
                target.Release();
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(depth);
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(readback);
            }
        }

        private static void AssertColor(Color actual, Color expected)
        {
            Assert.That(actual.r, Is.EqualTo(expected.r).Within(0.003f));
            Assert.That(actual.g, Is.EqualTo(expected.g).Within(0.003f));
            Assert.That(actual.b, Is.EqualTo(expected.b).Within(0.003f));
            Assert.That(actual.a, Is.EqualTo(expected.a).Within(0.003f));
        }
    }
}
