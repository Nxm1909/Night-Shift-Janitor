using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;

namespace NightShiftJanitor.Rendering.Editor
{
    public sealed class LightingModeTests
    {
        GameObject root;
        Light sun;
        SkyRenderer sky;
        Material skyMaterial;
        SkyPresetData sunset, night;
        static void Set(object target, string field, object value) => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            root = new GameObject("Lighting test");
            sun = root.AddComponent<Light>();
            sun.type = LightType.Directional;
            sky = root.AddComponent<SkyRenderer>();
            skyMaterial = new Material(Shader.Find("TimeShift/SkyGradient"));
            sunset = ScriptableObject.CreateInstance<SkyPresetData>();
            sunset.sunIntensity = 0.55f; sunset.sunColor = new Color(1f, 0.82f, 0.66f);
            night = ScriptableObject.CreateInstance<SkyPresetData>();
            night.sunIntensity = 0.075f; night.nightPanoramaBlend = 1f;
            Set(sky, "sunLight", sun);
            Set(sky, "skyboxMaterial", skyMaterial);
            Set(sky, "_nextEnvironmentUpdate", float.MaxValue);
            Set(sky, "presetMap", new[]
            {
                new SkyRenderer.SkyPresetEntry { preset = SkyPreset.SUNSET, data = sunset },
                new SkyRenderer.SkyPresetEntry { preset = SkyPreset.NIGHT, data = night }
            });
            sky.ApplyTimeBlend(SkyPreset.SUNSET, SkyPreset.SUNSET, 0);
        }
        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(skyMaterial);
            Object.DestroyImmediate(sunset);
            Object.DestroyImmediate(night);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        [Test]
        public void IndoorSkyStillAnimatesWithoutOverwritingLightingAndResumesCurrentNight()
        {
            sky.SetEnvironmentLightingEnabled(false);
            sun.intensity = 0f;
            Color indoor = new Color(0.14f, 0.15f, 0.18f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = indoor;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.reflectionIntensity = 0.03f;
            sky.ApplyTimeBlend(SkyPreset.SUNSET, SkyPreset.NIGHT, 1f);
            Assert.That(skyMaterial.GetFloat("_NightBlend"), Is.EqualTo(1f));
            Assert.That(sun.intensity, Is.Zero);
            Assert.That(RenderSettings.ambientLight, Is.EqualTo(indoor));
            Assert.That(RenderSettings.defaultReflectionMode, Is.EqualTo(DefaultReflectionMode.Custom));
            Assert.That(RenderSettings.reflectionIntensity, Is.EqualTo(0.03f));
            sky.SetEnvironmentLightingEnabled(true);
            Assert.That(sun.intensity, Is.EqualTo(0.075f).Within(0.0001f));
            Assert.That(RenderSettings.ambientMode, Is.EqualTo(AmbientMode.Skybox));
            Assert.That(RenderSettings.defaultReflectionMode, Is.EqualTo(DefaultReflectionMode.Skybox));
            Assert.That(RenderSettings.reflectionIntensity, Is.EqualTo(1f));
        }

        [Test]
        public void RealTeleporterMoveAppliesDestinationLightingImmediatelyAndRestoresCamera()
        {
            var player = new GameObject("Passenger"); player.transform.SetParent(root.transform);
            player.transform.position = new Vector3(20f, 0f, 0f);
            var camera = player.AddComponent<Camera>(); camera.farClipPlane = 1000f;
            var modeObject = new GameObject("Mode"); modeObject.transform.SetParent(root.transform);
            var mode = modeObject.AddComponent<LightingModeController>();
            // Edit Mode tests do not run the normal Play Mode MonoBehaviour enable lifecycle.
            typeof(LightingModeController).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(mode, null);
            Set(mode, "player", player.transform); Set(mode, "gameplayCamera", camera);
            Set(mode, "skyRenderer", sky); Set(mode, "sun", sun);
            Set(mode, "indoorBounds", new Bounds(Vector3.zero, Vector3.one * 10f));
            mode.Refresh();
            var move = typeof(ElevatorTeleporter).GetMethod("MovePassenger", BindingFlags.Static | BindingFlags.NonPublic);
            move.Invoke(null, new object[] { player.transform, Vector3.zero, Quaternion.identity });
            Assert.That(mode.IsIndoors, Is.True);
            Assert.That(sun.intensity, Is.Zero);
            Assert.That(camera.farClipPlane, Is.EqualTo(120f));
            sky.ApplyTimeBlend(SkyPreset.SUNSET, SkyPreset.NIGHT, 1f);
            move.Invoke(null, new object[] { player.transform, new Vector3(20f, 0f, 0f), Quaternion.identity });
            Assert.That(mode.IsIndoors, Is.False);
            Assert.That(sun.intensity, Is.EqualTo(0.075f).Within(0.0001f));
            Assert.That(camera.farClipPlane, Is.EqualTo(1000f));
        }

        [Test]
        public void PendingOutdoorEnvironmentUpdateCannotAffectTheIndoorCamera()
        {
            var passenger = new GameObject("Passenger"); passenger.transform.SetParent(root.transform);
            var camera = passenger.AddComponent<Camera>();
            var mode = passenger.AddComponent<LightingModeController>();
            Set(mode, "player", passenger.transform); Set(mode, "gameplayCamera", camera);
            Set(mode, "skyRenderer", sky); Set(mode, "sun", sun);
            Set(mode, "indoorBounds", new Bounds(Vector3.zero, Vector3.one * 10f));
            mode.Refresh();
            sun.intensity = 0.55f;
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.ambientLight = new Color(1f, 0.3f, 0.02f);
            RenderSettings.reflectionIntensity = 1f;
            typeof(LightingModeController).GetMethod("BeforeCameraRendering", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(mode, new object[] { default(ScriptableRenderContext), camera });
            Assert.That(sun.intensity, Is.Zero);
            Assert.That(RenderSettings.ambientMode, Is.EqualTo(AmbientMode.Flat));
            Assert.That(RenderSettings.ambientLight, Is.EqualTo(new Color(0.04f, 0.04f, 0.05f)));
            Assert.That(RenderSettings.reflectionIntensity, Is.EqualTo(0.03f));
        }
    }
}
