using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift.Editor
{
    public sealed class SkyLightingTests
    {
        [Test]
        public void ShiftTransitionStartsFromCurrentLightingAndCanSnapToClock()
        {
            Color previous = RenderSettings.ambientLight;
            Color previousFog = RenderSettings.fogColor;
            float previousDensity = RenderSettings.fogDensity;
            var previousMode = RenderSettings.ambientMode;
            var go = new GameObject("Sky transition test");
            var from = ScriptableObject.CreateInstance<SkyPresetData>();
            var to = ScriptableObject.CreateInstance<SkyPresetData>();
            var sky = new Material(Shader.Find("TimeShift/SkyGradient"));
            try
            {
                from.ambientColor = Color.white;
                to.ambientColor = Color.black;
                to.nightPanoramaBlend = 1f;
                var renderer = go.AddComponent<SkyRenderer>();
                var serialized = new SerializedObject(renderer);
                serialized.FindProperty("skyboxMaterial").objectReferenceValue = sky;
                var map = serialized.FindProperty("presetMap");
                map.arraySize = 2;
                map.GetArrayElementAtIndex(0).FindPropertyRelative("preset").enumValueIndex = (int)SkyPreset.AFTERNOON;
                map.GetArrayElementAtIndex(0).FindPropertyRelative("data").objectReferenceValue = from;
                map.GetArrayElementAtIndex(1).FindPropertyRelative("preset").enumValueIndex = (int)SkyPreset.NIGHT;
                map.GetArrayElementAtIndex(1).FindPropertyRelative("data").objectReferenceValue = to;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                RenderSettings.ambientLight = Color.white;
                renderer.BeginShiftTransition();
                renderer.ApplyTimeBlend(SkyPreset.NIGHT, SkyPreset.NIGHT, 0f);
                Assert.That(RenderSettings.ambientLight.r, Is.EqualTo(1f).Within(0.01f));
                Assert.That(sky.GetFloat("_NightBlend"), Is.EqualTo(0f).Within(0.01f));
                renderer.CancelShiftTransition();
                renderer.ApplyTimeBlend(SkyPreset.NIGHT, SkyPreset.NIGHT, 0f);
                Assert.That(RenderSettings.ambientLight.r, Is.EqualTo(0f).Within(0.01f));
                Assert.That(sky.GetFloat("_NightBlend"), Is.EqualTo(1f).Within(0.01f));
            }
            finally
            {
                RenderSettings.ambientLight = previous;
                RenderSettings.ambientMode = previousMode;
                RenderSettings.fogColor = previousFog;
                RenderSettings.fogDensity = previousDensity;
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(from);
                Object.DestroyImmediate(to);
                Object.DestroyImmediate(sky);
            }
        }
        [TestCase(18f, SkyPreset.SUNSET, SkyPreset.NIGHT, 0f)]
        [TestCase(18.25f, SkyPreset.SUNSET, SkyPreset.NIGHT, 0.25f)]
        [TestCase(18.5f, SkyPreset.SUNSET, SkyPreset.NIGHT, 0.5f)]
        [TestCase(19f, SkyPreset.NIGHT, SkyPreset.NIGHT, 0f)]
        [TestCase(22f, SkyPreset.NIGHT, SkyPreset.NIGHT, 0f)]
        public void ClockProvidesContinuousDuskAndHoldsNight(float hour, SkyPreset expectedFrom,
            SkyPreset expectedTo, float expectedBlend)
        {
            var config = ScriptableObject.CreateInstance<ShiftConfig>();
            try
            {
                config.GetSkyBlendForHour(hour, out var from, out var to, out float blend);
                Assert.That(from, Is.EqualTo(expectedFrom));
                Assert.That(to, Is.EqualTo(expectedTo));
                Assert.That(blend, Is.EqualTo(expectedBlend).Within(0.0001f));
            }
            finally { Object.DestroyImmediate(config); }
        }

        [Test]
        public void DuskDarkensEarlyAndIsMonotonicWithExactEndpoints()
        {
            Assert.That(SkyRenderer.EvaluateDuskBlend(0f, 2.4f), Is.EqualTo(0f));
            Assert.That(SkyRenderer.EvaluateDuskBlend(1f, 2.4f), Is.EqualTo(1f));
            Assert.That(SkyRenderer.EvaluateDuskBlend(0.25f, 2.4f), Is.GreaterThan(0.49f));
            Assert.That(SkyRenderer.EvaluateDuskBlend(0.5f, 2.4f), Is.GreaterThan(0.80f));
            float previous = 0f;
            for (int i = 0; i <= 60; i++)
            {
                float next = SkyRenderer.EvaluateDuskBlend(i / 60f, 2.4f);
                Assert.That(next, Is.GreaterThanOrEqualTo(previous));
                previous = next;
            }
        }
    }
}
