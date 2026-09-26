using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class StressEffectsConfigurationTests
    {
        [TestCase("Assets/Settings/PC_Renderer.asset")]
        [TestCase("Assets/Settings/Mobile_Renderer.asset")]
        public void RendererKeepsSleepyBlurAndAddsInactiveStressVisionAfterIt(string rendererPath)
        {
            ScriptableRendererData rendererData = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(rendererPath);
            Assert.That(rendererData, Is.Not.Null, $"Could not load renderer data at {rendererPath}.");

            FullScreenPassRendererFeature[] features = rendererData.rendererFeatures
                .OfType<FullScreenPassRendererFeature>()
                .ToArray();
            int sleepyIndex = System.Array.FindIndex(features, feature => feature.name == "SleepyBlur");
            int stressIndex = System.Array.FindIndex(features, feature => feature.name == "StressVision");

            Assert.That(sleepyIndex, Is.GreaterThanOrEqualTo(0), $"Missing SleepyBlur feature in {rendererPath}.");
            Assert.That(stressIndex, Is.GreaterThan(sleepyIndex), $"StressVision must run after SleepyBlur in {rendererPath}.");

            FullScreenPassRendererFeature feature = features[stressIndex];
            Assert.That(feature.isActive, Is.False);
            Assert.That(feature.injectionPoint,
                Is.EqualTo(FullScreenPassRendererFeature.InjectionPoint.AfterRenderingPostProcessing));
            Assert.That(feature.fetchColorBuffer, Is.True);
            Assert.That(feature.requirements, Is.EqualTo(ScriptableRenderPassInput.None));
            Assert.That(feature.passMaterial, Is.Not.Null);
            Assert.That(feature.passMaterial.shader.name, Is.EqualTo("Hidden/NightShiftJanitor/StressVision"));
        }

        [Test]
        public void StressVisionGlobalsAreSeparateFromSleepyBlurGlobals()
        {
            string shader = System.IO.File.ReadAllText("Assets/_Project/Shaders/StressVision.shader");

            Assert.That(shader, Does.Contain("_StressVisionBlurStrength"));
            Assert.That(shader, Does.Contain("_StressVisionDistortionStrength"));
            Assert.That(shader, Does.Contain("_StressVisionDistortionAmplitude"));
            Assert.That(shader, Does.Not.Contain("_SleepyBlurStrength"));
            Assert.That(shader, Does.Not.Contain("_SleepyBlurMaxRadiusPixels"));
        }
    }
}
