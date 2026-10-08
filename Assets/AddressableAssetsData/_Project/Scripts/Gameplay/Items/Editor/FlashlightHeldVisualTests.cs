using NUnit.Framework;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Items.Editor
{
    public sealed class FlashlightHeldVisualTests
    {
        [Test]
        public void HeldPrefabUsesOneForwardSpotLight()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/_Project/Prefabs/HeldItems/FlashLight_Held.prefab");
            Assert.That(prefab, Is.Not.Null);

            Light[] lights = prefab.GetComponentsInChildren<Light>(true);
            Assert.That(lights, Has.Length.EqualTo(1));
            Assert.That(lights[0].type, Is.EqualTo(LightType.Spot));
            Assert.That(lights[0].name, Is.EqualTo("BeamOrigin"));
            Assert.That(lights[0].transform.localPosition.z, Is.GreaterThan(0f));
            Assert.That(Quaternion.Angle(lights[0].transform.localRotation, Quaternion.identity), Is.LessThan(0.001f));
            Assert.That(prefab.GetComponentInChildren<FlashlightHeldVisual>(true), Is.Not.Null);
        }

        [Test]
        public void LitBeamConvergesFromLensToCameraCrosshairTarget()
        {
            GameObject cameraObject = new GameObject("Test Camera");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            target.transform.SetPositionAndRotation(new Vector3(0f, 0f, 8f), Quaternion.identity);
            target.transform.localScale = new Vector3(2f, 2f, 0.1f);

            GameObject heldVisual = new GameObject("FlashLight_Held");
            GameObject beamOrigin = new GameObject("BeamOrigin");
            beamOrigin.transform.SetParent(heldVisual.transform);
            beamOrigin.transform.SetPositionAndRotation(new Vector3(0.5f, -0.25f, 0.5f), Quaternion.identity);
            Light light = beamOrigin.AddComponent<Light>();
            light.type = LightType.Spot;
            light.range = 12f;

            FlashlightHeldVisual visual = heldVisual.AddComponent<FlashlightHeldVisual>();
            InvokeAwake(visual);
            SetPrivateField(visual, "_aimCamera", camera);
            visual.SetLit(true);
            Physics.SyncTransforms();
            InvokeLateUpdate(visual);

            Ray crosshairRay = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f));
            Assert.That(Physics.Raycast(crosshairRay, out RaycastHit crosshairHit, light.range), Is.True);
            Vector3 expectedDirection = crosshairHit.point - light.transform.position;
            Assert.That(Vector3.Angle(light.transform.forward, expectedDirection), Is.LessThan(0.1f));

            Object.DestroyImmediate(heldVisual);
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(cameraObject);
        }

        private static void InvokeLateUpdate(FlashlightHeldVisual visual)
        {
            InvokePrivateMethod(visual, "LateUpdate");
        }

        private static void InvokeAwake(FlashlightHeldVisual visual)
        {
            InvokePrivateMethod(visual, "Awake");
        }

        private static void InvokePrivateMethod(FlashlightHeldVisual visual, string methodName)
        {
            MethodInfo method = typeof(FlashlightHeldVisual).GetMethod(
                methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            method.Invoke(visual, null);
        }

        private static void SetPrivateField(FlashlightHeldVisual visual, string fieldName, object value)
        {
            FieldInfo field = typeof(FlashlightHeldVisual).GetField(
                fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null);
            field.SetValue(visual, value);
        }
    }
}
