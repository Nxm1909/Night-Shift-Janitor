using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using NightShiftJanitor.Gameplay.TimeShift;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class AbnormalPlacementTests
    {
        private readonly List<GameObject> _objects = new();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject gameObject in _objects)
            {
                if (gameObject != null)
                {
                    Object.DestroyImmediate(gameObject);
                }
            }

            _objects.Clear();
        }

        [Test]
        public void PlacementRejectsDestinationTooCloseToPlayer()
        {
            GameObject targetObject = CreateObject("Target");
            targetObject.AddComponent<MeshRenderer>();
            targetObject.AddComponent<MeshFilter>().mesh = CreateMesh();
            Transform target = targetObject.transform;
            target.position = Vector3.zero;

            AbnormalContext context = CreateContext(Vector3.zero);
            Assert.That(
                AbnormalPlacementValidation.IsSafeDestination(target, context, Vector3.zero),
                Is.False);
        }

        [Test]
        public void FallingClockControlledDropOnlyPreparesWithoutSlide()
        {
            GameObject floor = CreateObject("Floor");
            BoxCollider floorCollider = floor.AddComponent<BoxCollider>();
            floorCollider.size = new Vector3(10f, 0.1f, 10f);
            floorCollider.center = new Vector3(0f, -0.05f, 0f);

            GameObject root = CreateObject("ClockEvent");
            root.transform.position = new Vector3(0f, 3f, 0f);
            root.SetActive(false);
            GameObject clock = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _objects.Add(clock);
            clock.name = "Clock";
            clock.transform.SetParent(root.transform, false);
            Object.DestroyImmediate(clock.GetComponent<Collider>());

            FallingClockAnimation animation = root.AddComponent<FallingClockAnimation>();
            Set(animation, "visualTarget", clock.transform);
            Set(animation, "landingSurface", floorCollider);
            Set(animation, "useControlledLandingVariation", true);
            Set(animation, "allowDropOnly", true);
            Set(animation, "allowDropAndSlide", false);
            Set(animation, "minimumPlayerClearance", 0.5f);
            root.SetActive(true);
            // EditMode does not run MonoBehaviour.Awake when the fixture is activated.
            typeof(FallingClockAnimation).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(animation, null);
            Physics.SyncTransforms();

            Assert.That(animation.TryPrepare(CreateContext(new Vector3(5f, 0f, 5f)), new System.Random(1)), Is.True);
            Assert.That(animation.PreparedLandingVariant, Is.EqualTo(FallingClockAnimation.LandingVariant.DropOnly));
            Assert.That(animation.PreparedSlideOffset, Is.EqualTo(Vector3.zero));
            animation.ClearPreparedState();
        }

        private GameObject CreateObject(string name)
        {
            var gameObject = new GameObject(name);
            _objects.Add(gameObject);
            return gameObject;
        }

        private Mesh CreateMesh()
        {
            var mesh = new Mesh();
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, -0.5f),
                new Vector3(0.5f, -0.5f, -0.5f),
                new Vector3(0f, 0.5f, 0f)
            };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static AbnormalContext CreateContext(Vector3 playerPosition)
        {
            return new AbnormalContext(
                1,
                ShiftPhase.IN_PROGRESS,
                20f,
                0.5f,
                playerPosition,
                Vector3.zero,
                Vector3.forward,
                null,
                true,
                null,
                50,
                null);
        }

        private static void Set(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"Missing field {fieldName}");
            field.SetValue(target, value);
        }
    }
}
