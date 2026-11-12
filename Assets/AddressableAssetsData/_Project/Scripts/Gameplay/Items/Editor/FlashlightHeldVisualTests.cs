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
                "Assets/AddressableAssetsData/_Project/Prefabs/HeldItems/FlashLight_Held.prefab");
            Assert.That(prefab, Is.Not.Null);

            Light[] lights = prefab.GetComponentsInChildren<Light>(true);
            Assert.That(lights, Has.Length.EqualTo(1));
            Assert.That(lights[0].type, Is.EqualTo(LightType.Spot));
            Assert.That(lights[0].shadows, Is.EqualTo(LightShadows.None));
            Assert.That(lights[0].name, Is.EqualTo("BeamOrigin"));
            Assert.That(lights[0].transform.localPosition.z, Is.GreaterThan(0f));
            Assert.That(Quaternion.Angle(lights[0].transform.localRotation, Quaternion.identity), Is.LessThan(0.001f));
            Assert.That(prefab.GetComponentInChildren<FlashlightHeldVisual>(true), Is.Not.Null);
        }

        [Test]
        public void LitBeamProjectsFromTheViewAndReturnsToTheLensWhenOff()
        {
            GameObject cameraObject = new GameObject("Test Camera");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.transform.SetPositionAndRotation(new Vector3(2f, 1f, 3f), Quaternion.Euler(10f, 20f, 0f));

            GameObject heldVisual = new GameObject("FlashLight_Held");
            GameObject beamOrigin = new GameObject("BeamOrigin");
            beamOrigin.transform.SetParent(heldVisual.transform);
            beamOrigin.transform.SetPositionAndRotation(new Vector3(0.5f, -0.25f, 0.5f), Quaternion.identity);
            Vector3 lensPosition = beamOrigin.transform.localPosition;
            Light light = beamOrigin.AddComponent<Light>();
            light.type = LightType.Spot;
            light.range = 12f;

            FlashlightHeldVisual visual = heldVisual.AddComponent<FlashlightHeldVisual>();
            InvokeAwake(visual);
            SetPrivateField(visual, "_aimCamera", camera);
            visual.SetLit(true);
            Assert.That(light.transform.position, Is.EqualTo(camera.transform.position));
            Assert.That(Quaternion.Angle(light.transform.rotation, camera.transform.rotation), Is.LessThan(0.1f));
            var floorFill = light.transform.Find("Flashlight Floor Fill").GetComponent<Light>();
            Assert.That(floorFill.enabled, Is.True);
            Assert.That(floorFill.shadows, Is.EqualTo(LightShadows.None));
            Assert.That(floorFill.transform.forward.y, Is.LessThan(light.transform.forward.y));
            visual.SetLit(false);
            Assert.That(floorFill.enabled, Is.False);
            Assert.That(light.transform.localPosition, Is.EqualTo(lensPosition));
            Assert.That(light.enabled, Is.False);

            Object.DestroyImmediate(heldVisual);
            Object.DestroyImmediate(cameraObject);
        }

        [Test]
        public void WorldFlashlightAddsADimOutlineWithoutChangingPickupColliders()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/AddressableAssetsData/_Project/Prefabs/WorldItems/Useables/Flash Light_World.prefab");
            Assert.That(prefab, Is.Not.Null);
            var dropped = Object.Instantiate(prefab);
            try
            {
                var pickup = dropped.GetComponentInChildren<WorldItemPickup>(true);
                Assert.That(pickup, Is.Not.Null);
                int colliderCount = dropped.GetComponentsInChildren<Collider>(true).Length;
                typeof(WorldItemPickup).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(pickup, null);

                var outline = System.Array.Find(dropped.GetComponentsInChildren<MeshRenderer>(true),
                    renderer => renderer.name == "World Pickup Outline");
                Assert.That(outline, Is.Not.Null);
                var properties = new MaterialPropertyBlock();
                outline.GetPropertyBlock(properties);
                Assert.That(properties.GetColor("_Color").a, Is.InRange(0.01f, 0.5f));
                Assert.That(dropped.GetComponentsInChildren<Collider>(true), Has.Length.EqualTo(colliderCount));
            }
            finally
            {
                Object.DestroyImmediate(dropped);
            }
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
