using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;

namespace NightShiftJanitor.Rendering.Editor
{
    public sealed class LightSwitchLightingTests
    {
        GameObject root;
        Light source;
        Renderer panel;
        Material material;
        LightSwitchInteract lightSwitch;
        static readonly Color Yellow = new Color(1f, 0.89f, 0.69f);
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int Emission = Shader.PropertyToID("_EmissionColor");
        static void Set(object target, string field, object value) => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
        static void Call(object target, string method, params object[] args) => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);

        [SetUp]
        public void SetUp()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            root = new GameObject("Switch lighting test");
            var group = new GameObject("Fixtures"); group.transform.SetParent(root.transform);
            source = group.AddComponent<Light>(); source.type = LightType.Point; source.intensity = 2.25f; source.range = 8f;
            source.transform.localPosition = Vector3.up * 3f;
            var diffuser = GameObject.CreatePrimitive(PrimitiveType.Quad); diffuser.transform.SetParent(group.transform, false);
            diffuser.transform.localPosition = Vector3.up * 0.3f;
            panel = diffuser.GetComponent<Renderer>();
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            material.EnableKeyword("_EMISSION"); material.SetColor(Emission, Yellow);
            panel.sharedMaterial = material;
            lightSwitch = root.AddComponent<LightSwitchInteract>();
            Set(lightSwitch, "controlledLightGroups", new[] { group });
            Set(lightSwitch, "emissivePanels", new[] { panel });
            Set(lightSwitch, "emissivePanelLights", new[] { source });
            Call(lightSwitch, "Awake");
        }
        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(material);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }
        Color DisplayedEmission()
        {
            var properties = new MaterialPropertyBlock();
            panel.GetPropertyBlock(properties, 0);
            return properties.HasProperty(Emission) ? properties.GetColor(Emission) : material.GetColor(Emission);
        }
        [Test]
        public void InteractionTurnsLightAndEmissionOffAndRestoresAuthoredOnMaterial()
        {
            Vector3 position = source.transform.position;
            lightSwitch.Interact(root);
            Assert.That(source.enabled, Is.False);
            Assert.That(DisplayedEmission(), Is.EqualTo(Color.black));
            Assert.That(panel.gameObject.activeSelf, Is.True);
            Assert.That(material.GetColor(Emission), Is.EqualTo(Yellow));
            lightSwitch.Interact(root);
            Assert.That(source.enabled, Is.True);
            Assert.That(DisplayedEmission(), Is.EqualTo(Yellow));
            var properties = new MaterialPropertyBlock(); panel.GetPropertyBlock(properties, 0);
            Assert.That(properties.isEmpty, Is.True, "On fixtures should retain the SRP-batchable authored material path.");
            Assert.That(source.intensity, Is.EqualTo(2.25f));
            Assert.That(source.range, Is.EqualTo(8f));
            Assert.That(source.transform.position, Is.EqualTo(position));
        }
        [Test]
        public void PowerCutDarkensPanelWithoutChangingTheSavedSwitchSetting()
        {
            lightSwitch.SetPowerCut(true);
            Assert.That(lightSwitch.SwitchOn, Is.True);
            Assert.That(lightSwitch.LightsOn, Is.False);
            Assert.That(source.enabled, Is.False);
            Assert.That(DisplayedEmission(), Is.EqualTo(Color.black));
            lightSwitch.SetPowerCut(false);
            Assert.That(lightSwitch.LightsOn, Is.True);
            Assert.That(source.enabled, Is.True);
            Assert.That(DisplayedEmission(), Is.EqualTo(Yellow));
        }
        [Test]
        public void LocalAmbientTransitionsSmoothlyEvenWhenAnotherRoomStaysLit()
        {
            var passenger = new GameObject("Player"); passenger.transform.SetParent(root.transform);
            var camera = passenger.AddComponent<Camera>(); camera.transform.localPosition = Vector3.up * 1.5f;
            var sunObject = new GameObject("Sun"); sunObject.transform.SetParent(root.transform);
            var sun = sunObject.AddComponent<Light>(); sun.type = LightType.Directional;
            var sky = sunObject.AddComponent<SkyRenderer>();
            var otherObject = new GameObject("Other room light"); otherObject.transform.SetParent(root.transform);
            otherObject.transform.position = new Vector3(20f, 3f, 0f);
            var otherLight = otherObject.AddComponent<Light>(); otherLight.intensity = 2.25f;
            var mode = root.AddComponent<LightingModeController>();
            Set(mode, "player", passenger.transform); Set(mode, "gameplayCamera", camera);
            Set(mode, "sun", sun); Set(mode, "skyRenderer", sky); Set(mode, "indoorRoot", root.transform);
            Set(mode, "indoorBounds", new Bounds(Vector3.zero, Vector3.one * 100f));
            Call(mode, "OnEnable");
            mode.Refresh();
            lightSwitch.SetLights(false);
            Call(mode, "UpdateIndoorAmbient", 0.2f);
            Call(mode, "BeforeCameraRendering", default(ScriptableRenderContext), camera);
            Assert.That(RenderSettings.ambientLight.r, Is.InRange(0.031f, 0.039f));
            Call(mode, "UpdateIndoorAmbient", 0.2f);
            Call(mode, "BeforeCameraRendering", default(ScriptableRenderContext), camera);
            Assert.That(RenderSettings.ambientLight, Is.EqualTo(new Color(0.03f, 0.03f, 0.04f)));
            Assert.That(otherLight.enabled, Is.True);
            lightSwitch.SetLights(true);
            Call(mode, "UpdateIndoorAmbient", 0.4f);
            Call(mode, "BeforeCameraRendering", default(ScriptableRenderContext), camera);
            Assert.That(RenderSettings.ambientLight, Is.EqualTo(new Color(0.04f, 0.04f, 0.05f)));
        }
        [Test]
        public void CeilingFixtureVisualTurnsOffEmissionWithoutDarkeningBaseColor()
        {
            var pale = new Color(0.906f, 0.906f, 0.906f, 1f);
            material.SetColor(BaseColor, pale);
            material.SetColor(ColorId, pale);
            var visual = panel.gameObject.AddComponent<CeilingFixtureVisual>();
            Set(visual, "source", source);
            Set(visual, "owner", lightSwitch);
            Set(visual, "surfaces", new[] { panel });
            Call(visual, "Awake");

            lightSwitch.SetLights(false);
            Call(visual, "LateUpdate");
            Assert.That(DisplayedEmission(), Is.EqualTo(Color.black));
            var properties = new MaterialPropertyBlock();
            panel.GetPropertyBlock(properties, 0);
            Assert.That(properties.HasProperty(BaseColor), Is.False, "Off fixture must keep its authored _BaseColor so ambient and flashlights illuminate it.");
            Assert.That(properties.HasProperty(ColorId), Is.False);
            Assert.That(material.GetColor(BaseColor), Is.EqualTo(pale));

            lightSwitch.SetLights(true);
            Call(visual, "LateUpdate");
            Assert.That(DisplayedEmission(), Is.EqualTo(Yellow));
            panel.GetPropertyBlock(properties, 0);
            Assert.That(properties.isEmpty, Is.True);

            lightSwitch.SetLights(false);
            source.enabled = true;
            Call(visual, "LateUpdate");
            Assert.That(source.enabled, Is.False);
            Assert.That(DisplayedEmission(), Is.EqualTo(Color.black));
        }
    }
}
