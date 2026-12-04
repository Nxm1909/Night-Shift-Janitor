using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Gameplay.Items.Editor
{
    public sealed class SleepyBlurConfigurationTests
    {
        [TestCase("Assets/Settings/PC_Renderer.asset")]
        [TestCase("Assets/Settings/Mobile_Renderer.asset")]
        public void RendererContainsInactiveSleepyBlurFeature(string rendererPath)
        {
            FullScreenPassRendererFeature feature = AssetDatabase
                .LoadAllAssetsAtPath(rendererPath)
                .OfType<FullScreenPassRendererFeature>()
                .SingleOrDefault(candidate => candidate.name == "SleepyBlur");

            Assert.That(feature, Is.Not.Null, $"Missing SleepyBlur feature in {rendererPath}.");
            Assert.That(feature, Is.TypeOf<NightShiftJanitor.Rendering.WorldVisionBlurRendererFeature>(),
                "Vision blur must exclude the CRT UI overlay camera.");
            Assert.That(feature.isActive, Is.False);
            Assert.That(feature.injectionPoint,
                Is.EqualTo(FullScreenPassRendererFeature.InjectionPoint.AfterRenderingPostProcessing));
            Assert.That(feature.fetchColorBuffer, Is.True);
            Assert.That(feature.requirements, Is.EqualTo(ScriptableRenderPassInput.None));
            Assert.That(feature.passMaterial, Is.Not.Null);
        }
    }
}
