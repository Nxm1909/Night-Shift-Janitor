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
            Assert.That(lights[0].shadows, Is.EqualTo(LightShadows.Soft));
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
            Vector3 lensPosition = light.transform.localPosition;
            visual.SetLit(true);
            Physics.SyncTransforms();
            InvokeLateUpdate(visual);

            Assert.That(light.transform.localPosition, Is.EqualTo(lensPosition));
            Assert.That(heldVisual.GetComponentsInChildren<Light>(true), Has.Length.EqualTo(1));

            Ray crosshairRay = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f));
            Assert.That(Physics.Raycast(crosshairRay, out RaycastHit crosshairHit, light.range), Is.True);
            Vector3 expectedDirection = crosshairHit.point - light.transform.position;
            Assert.That(Vector3.Angle(light.transform.forward, expectedDirection), Is.LessThan(0.1f));

            InvokePrivateMethod(visual, "SetBeamSuppressed", true);
            Assert.That(visual.IsOn, Is.True);
            Assert.That(light.enabled, Is.False);
            InvokePrivateMethod(visual, "SetBeamSuppressed", false);
            Assert.That(light.enabled, Is.True);

            Object.DestroyImmediate(heldVisual);
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(cameraObject);
        }

        [Test]
        public void BeamStaysNearTheFlashlightAxisWhenTheViewPitchesFarAway()
        {
            GameObject cameraObject = new GameObject("Test Camera");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(60f, 0f, 0f));

            GameObject heldVisual = new GameObject("FlashLight_Held");
            GameObject beamOrigin = new GameObject("BeamOrigin");
            beamOrigin.transform.SetParent(heldVisual.transform);
            beamOrigin.transform.SetPositionAndRotation(new Vector3(0.3f, -0.2f, 0.4f), Quaternion.identity);
            Light light = beamOrigin.AddComponent<Light>();
            light.type = LightType.Spot;
            light.range = 12f;

            FlashlightHeldVisual visual = heldVisual.AddComponent<FlashlightHeldVisual>();
            InvokeAwake(visual);
            SetPrivateField(visual, "_aimCamera", camera);
            visual.SetLit(true);
            InvokeLateUpdate(visual);

            float fromAxis = Vector3.Angle(light.transform.forward, heldVisual.transform.forward);
            Assert.That(fromAxis, Is.InRange(7.9f, 8.01f), "the beam tracks the crosshair only up to its deviation limit");
            Assert.That(light.transform.forward.y, Is.LessThan(0f), "the beam still leans toward where the player looks");

            Object.DestroyImmediate(heldVisual);
            Object.DestroyImmediate(cameraObject);
        }

        [Test]
        public void WorldFlashlightAddsADimOutlineWithoutChangingPickupColliders()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/_Project/Prefabs/WorldItems/Useables/Flash Light_World.prefab");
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

        private static void InvokePrivateMethod(FlashlightHeldVisual visual, string methodName, params object[] args)
        {
            MethodInfo method = typeof(FlashlightHeldVisual).GetMethod(
                methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            method.Invoke(visual, args);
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
