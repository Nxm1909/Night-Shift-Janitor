using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using NightShiftJanitor.Gameplay.Stress;

namespace NightShiftJanitor.Rendering.Editor
{
    public sealed class SmillyScareLightingTests
    {
        GameObject root, monster;
        SmillyFirstEntryEncounter encounter;
        Renderer renderer;
        static void Set(object o,string n,object v)=>o.GetType().GetField(n,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(o,v);
        static object Call(object o,string n)=>o.GetType().GetMethod(n,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(o,null);
        [SetUp] public void Setup()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            root=new GameObject("Scare lighting test");
            encounter=root.AddComponent<SmillyFirstEntryEncounter>();
            var camera=new GameObject("Camera").AddComponent<Camera>();camera.transform.SetParent(root.transform);
            monster=GameObject.CreatePrimitive(PrimitiveType.Sphere);monster.transform.SetParent(root.transform);monster.transform.position=Vector3.forward*1.65f;
            renderer=monster.GetComponent<Renderer>();renderer.renderingLayerMask=65;
            Set(encounter,"smilly",monster);Set(encounter,"classroomCamera",camera);Set(encounter,"_smillyHead",monster.transform);
        }
        [TearDown] public void Cleanup()=>Object.DestroyImmediate(root);
        [Test] public void CloseupLightOnlyAffectsMonsterAndDoesNotModifyMaterial()
        {
            var material=renderer.sharedMaterial;
            Call(encounter,"BeginScareLighting");
            var light=root.GetComponentInChildren<Light>();
            Assert.That(renderer.renderingLayerMask,Is.EqualTo(32u));
            Assert.That((uint)light.GetUniversalAdditionalLightData().renderingLayers,Is.EqualTo(32u));
            Assert.That((light.GetUniversalAdditionalLightData().renderingLayers & 1u),Is.EqualTo(0u));
            Assert.That(light.shadows,Is.EqualTo(LightShadows.None));
            Assert.That(light.intensity,Is.EqualTo(1.2f).Within(.001f));
            Assert.That(renderer.sharedMaterial,Is.SameAs(material));
        }
        [Test] public void RepeatedStartAndCancelRestoreOriginalLayersAndDisableLight()
        {
            Call(encounter,"BeginScareLighting");Call(encounter,"BeginScareLighting");
            Call(encounter,"FinishLightScare");
            Assert.That(renderer.renderingLayerMask,Is.EqualTo(65u));
            Assert.That(root.GetComponentsInChildren<Light>().Length,Is.EqualTo(1));
            Assert.That(root.GetComponentInChildren<Light>().enabled,Is.False);
        }
        [Test] public void CloseWallFramingReducesLightIntensityWithDistance()
        {
            Call(encounter,"BeginScareLighting");
            monster.transform.position=Vector3.forward*.825f;
            Call(encounter,"UpdateScareLighting");
            Assert.That(root.GetComponentInChildren<Light>().intensity,Is.EqualTo(.3f).Within(.001f));
        }
    }
}
