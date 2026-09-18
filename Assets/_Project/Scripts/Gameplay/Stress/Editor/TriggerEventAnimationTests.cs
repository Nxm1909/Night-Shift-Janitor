using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class TriggerEventAnimationTests
    {
        private GameObject _tableRoot;
        private GameObject _clockRoot;
        private GameObject _landingSurface;

        [UnityTest]
        public IEnumerator MovingTableUsesWorldDistanceUnderScaledParent()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;

            _tableRoot = new GameObject("MovingTableAnimationTest");
            _tableRoot.transform.localScale = Vector3.one * 0.01f;
            _tableRoot.SetActive(false);

            GameObject desk = CreateVisualPart(_tableRoot.transform, "DeskWood_L", Vector3.forward * 100f);
            GameObject chair = CreateVisualPart(_tableRoot.transform, "ChairWood_L", Vector3.forward * -100f);

            MovingTableAnimation animation = _tableRoot.AddComponent<MovingTableAnimation>();
            var serializedAnimation = new SerializedObject(animation);
            serializedAnimation.FindProperty("duration").floatValue = 0.05f;
            serializedAnimation.FindProperty("deskYawDegrees").floatValue = 0f;
            serializedAnimation.FindProperty("chairYawDegrees").floatValue = 0f;
            serializedAnimation.ApplyModifiedPropertiesWithoutUndo();
            _tableRoot.SetActive(true);
            yield return null;

            Vector3 initialDeskPosition = desk.transform.position;
            Vector3 initialChairPosition = chair.transform.position;
            Renderer deskRenderer = desk.GetComponentInChildren<Renderer>(true);
            Renderer chairRenderer = chair.GetComponentInChildren<Renderer>(true);
            Vector3 initialDeskCenter = deskRenderer.bounds.center;
            Vector3 initialChairCenter = chairRenderer.bounds.center;

            Random.InitState(20260911);
            animation.Play();
            yield return WaitForFrames(240);

            Assert.That(Vector3.Distance(desk.transform.position, initialDeskPosition), Is.EqualTo(1.2f).Within(0.05f));
            Assert.That(Vector3.Distance(chair.transform.position, initialChairPosition), Is.EqualTo(0.9f).Within(0.05f));

            Vector3 deskDisplacement = desk.transform.position - initialDeskPosition;
            Vector3 chairDisplacement = chair.transform.position - initialChairPosition;
            Assert.That(
                Vector3.Dot(deskDisplacement.normalized, chairDisplacement.normalized),
                Is.EqualTo(-1f).Within(0.01f));

            float initialVisualSeparation = Vector3.Distance(initialDeskCenter, initialChairCenter);
            float finalVisualSeparation = Vector3.Distance(
                deskRenderer.bounds.center,
                chairRenderer.bounds.center);
            Assert.That(finalVisualSeparation - initialVisualSeparation, Is.EqualTo(2.1f).Within(0.05f));

            animation.ResetToInitialState();
            Assert.That(desk.transform.position, Is.EqualTo(initialDeskPosition));
            Assert.That(chair.transform.position, Is.EqualTo(initialChairPosition));

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator MovingTableUsesAuthoredDirectionAndRestoresWorldRotation()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;

            _tableRoot = new GameObject("MovingTableRotationTest");
            _tableRoot.transform.localScale = Vector3.one * 0.01f;
            _tableRoot.SetActive(false);

            GameObject desk = CreateVisualPart(_tableRoot.transform, "DeskWood_L", Vector3.forward * 100f);
            GameObject chair = CreateVisualPart(_tableRoot.transform, "ChairWood_L", Vector3.back * 100f);
            MovingTableAnimation animation = _tableRoot.AddComponent<MovingTableAnimation>();
            var settings = new SerializedObject(animation);
            settings.FindProperty("duration").floatValue = 0.05f;
            settings.FindProperty("deskDistance").floatValue = -1.2f;
            settings.FindProperty("chairDistance").floatValue = -0.9f;
            settings.FindProperty("useAuthoredMoveDirection").boolValue = true;
            settings.FindProperty("deskMoveDirectionDegrees").floatValue = 90f;
            settings.FindProperty("deskYawDegrees").floatValue = 30f;
            settings.FindProperty("chairYawDegrees").floatValue = -45f;
            settings.ApplyModifiedPropertiesWithoutUndo();

            _tableRoot.SetActive(true);
            yield return null;

            Vector3 initialDeskPosition = desk.transform.position;
            Vector3 initialChairPosition = chair.transform.position;
            Quaternion initialDeskRotation = desk.transform.rotation;
            Quaternion initialChairRotation = chair.transform.rotation;

            animation.Play();
            yield return WaitForFrames(240);

            Assert.That(Vector3.Distance(desk.transform.position - initialDeskPosition, Vector3.back * 1.2f), Is.LessThan(0.05f));
            Assert.That(Vector3.Distance(chair.transform.position - initialChairPosition, Vector3.forward * 0.9f), Is.LessThan(0.05f));
            Assert.That(
                Quaternion.Angle(desk.transform.rotation, Quaternion.AngleAxis(30f, Vector3.up) * initialDeskRotation),
                Is.LessThan(0.1f));
            Assert.That(
                Quaternion.Angle(chair.transform.rotation, Quaternion.AngleAxis(-45f, Vector3.up) * initialChairRotation),
                Is.LessThan(0.1f));

            animation.ResetToInitialState();
            Assert.That(desk.transform.position, Is.EqualTo(initialDeskPosition));
            Assert.That(chair.transform.position, Is.EqualTo(initialChairPosition));
            Assert.That(Quaternion.Angle(desk.transform.rotation, initialDeskRotation), Is.LessThan(0.01f));
            Assert.That(Quaternion.Angle(chair.transform.rotation, initialChairRotation), Is.LessThan(0.01f));

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator FallingClockLandsOnSurfaceAndSlidesAfterRotatingFaceUp()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;

            _landingSurface = new GameObject("ClockLandingSurface");
            BoxCollider surfaceCollider = _landingSurface.AddComponent<BoxCollider>();
            surfaceCollider.size = new Vector3(10f, 0.1f, 10f);
            surfaceCollider.center = new Vector3(0f, -0.05f, 0f);

            _clockRoot = new GameObject("FallingClockAnimationTest");
            _clockRoot.transform.position = new Vector3(0f, 3f, 0f);
            _clockRoot.SetActive(false);

            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = "clock";
            visual.transform.SetParent(_clockRoot.transform, false);
            visual.transform.localScale = new Vector3(1f, 0.2f, 1f);
            Object.DestroyImmediate(visual.GetComponent<Collider>());

            GameObject clockTrim = GameObject.CreatePrimitive(PrimitiveType.Cube);
            clockTrim.name = "ClockTrim";
            clockTrim.transform.SetParent(visual.transform, false);
            clockTrim.transform.localPosition = Vector3.forward * 0.35f;
            clockTrim.transform.localScale = Vector3.one * 0.3f;
            Object.DestroyImmediate(clockTrim.GetComponent<Collider>());

            FallingClockAnimation animation = _clockRoot.AddComponent<FallingClockAnimation>();
            var serializedAnimation = new SerializedObject(animation);
            serializedAnimation.FindProperty("landingSurface").objectReferenceValue = surfaceCollider;
            serializedAnimation.FindProperty("duration").floatValue = 0.02f;
            serializedAnimation.FindProperty("slideDistance").floatValue = -0.35f;
            serializedAnimation.FindProperty("slideDuration").floatValue = 0.05f;
            serializedAnimation.FindProperty("groundClearance").floatValue = 0.01f;
            serializedAnimation.FindProperty("useRandomSlideDirection").boolValue = false;
            serializedAnimation.FindProperty("slideDirectionDegrees").floatValue = 90f;
            serializedAnimation.ApplyModifiedPropertiesWithoutUndo();

            _clockRoot.SetActive(true);
            yield return null;

            Vector3 initialPosition = visual.transform.position;
            Renderer[] renderers = visual.GetComponentsInChildren<Renderer>(true);
            animation.Play();

            bool observedGroundedBeforeSlide = false;
            for (int frame = 0; frame < 240; frame++)
            {
                yield return null;
                Bounds bounds = GetAggregateBounds(renderers);
                float horizontalTravel = Vector2.Distance(
                    new Vector2(visual.transform.position.x, visual.transform.position.z),
                    new Vector2(initialPosition.x, initialPosition.z));
                if (Mathf.Abs(bounds.min.y - (surfaceCollider.bounds.max.y + 0.01f)) < 0.02f
                    && horizontalTravel < 0.18f)
                {
                    observedGroundedBeforeSlide = true;
                }
            }

            Bounds finalBounds = GetAggregateBounds(renderers);
            Assert.That(observedGroundedBeforeSlide, Is.True);
            Assert.That(finalBounds.min.y, Is.EqualTo(surfaceCollider.bounds.max.y + 0.01f).Within(0.02f));
            Assert.That(Vector3.Dot(visual.transform.forward, Vector3.up), Is.GreaterThan(0.99f));

            Vector2 horizontalDisplacement = new Vector2(
                visual.transform.position.x - initialPosition.x,
                visual.transform.position.z - initialPosition.z);
            Assert.That(horizontalDisplacement.magnitude, Is.EqualTo(0.35f).Within(0.03f));
            Assert.That(horizontalDisplacement.x, Is.EqualTo(0f).Within(0.03f));
            Assert.That(horizontalDisplacement.y, Is.EqualTo(-0.35f).Within(0.03f));

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator FallingClockUsesCustomOffsetAndCanDisableSlide()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;

            _landingSurface = new GameObject("ClockCustomOffsetSurface");
            BoxCollider surfaceCollider = _landingSurface.AddComponent<BoxCollider>();
            surfaceCollider.size = new Vector3(10f, 0.1f, 10f);
            surfaceCollider.center = new Vector3(0f, -0.05f, 0f);

            _clockRoot = new GameObject("FallingClockCustomOffsetTest");
            _clockRoot.transform.position = new Vector3(0f, 3f, 0f);
            _clockRoot.SetActive(false);

            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = "clock";
            visual.transform.SetParent(_clockRoot.transform, false);
            visual.transform.localScale = new Vector3(1f, 0.2f, 1f);
            Object.DestroyImmediate(visual.GetComponent<Collider>());

            FallingClockAnimation animation = _clockRoot.AddComponent<FallingClockAnimation>();
            var settings = new SerializedObject(animation);
            settings.FindProperty("landingSurface").objectReferenceValue = surfaceCollider;
            settings.FindProperty("duration").floatValue = 0.02f;
            settings.FindProperty("slideDuration").floatValue = 0.05f;
            settings.FindProperty("groundClearance").floatValue = 0.01f;
            settings.FindProperty("useCustomSlideOffset").boolValue = true;
            settings.FindProperty("slideOffsetX").floatValue = 0.25f;
            settings.FindProperty("slideOffsetZ").floatValue = -0.15f;
            settings.ApplyModifiedPropertiesWithoutUndo();

            _clockRoot.SetActive(true);
            yield return null;
            Vector3 initialPosition = visual.transform.position;
            animation.Play();
            yield return WaitForFrames(240);

            Vector3 customDisplacement = visual.transform.position - initialPosition;
            Assert.That(customDisplacement.x, Is.EqualTo(0.25f).Within(0.03f));
            Assert.That(customDisplacement.z, Is.EqualTo(-0.15f).Within(0.03f));

            animation.ResetToInitialState();
            settings.Update();
            settings.FindProperty("useCustomSlideOffset").boolValue = false;
            settings.FindProperty("disableSlide").boolValue = true;
            settings.ApplyModifiedPropertiesWithoutUndo();
            animation.Play();
            yield return WaitForFrames(240);

            Vector3 noSlideDisplacement = visual.transform.position - initialPosition;
            Assert.That(new Vector2(noSlideDisplacement.x, noSlideDisplacement.z).magnitude, Is.LessThan(0.03f));

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator SampleSceneAnimationsUseRealPrefabGeometry()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            SceneManager.LoadScene("Assets/Scenes/SampleScene.unity");
            yield return null;

            GameObject clockRoot = GameObject.Find("ClockFalling-Event");
            GameObject tableRoot = GameObject.Find("MovingTable-Event");
            GameObject plane = GameObject.Find("Plane");
            Assert.That(clockRoot, Is.Not.Null);
            Assert.That(tableRoot, Is.Not.Null);
            Assert.That(plane, Is.Not.Null);

            Transform clock = FindChild(clockRoot.transform, "clock");
            Transform desk = FindChild(tableRoot.transform, "DeskWood_L");
            Transform chair = FindChild(tableRoot.transform, "ChairWood_L");
            Assert.That(clock, Is.Not.Null);
            Assert.That(desk, Is.Not.Null);
            Assert.That(chair, Is.Not.Null);

            Renderer[] clockRenderers = clock.GetComponentsInChildren<Renderer>(true);
            Renderer[] deskRenderers = GetGroupRenderers(tableRoot.transform, "DeskWood_L", "DeskMetal_L");
            Renderer[] chairRenderers = GetGroupRenderers(tableRoot.transform, "ChairWood_L", "ChairMetal_L");
            Collider planeCollider = plane.GetComponent<Collider>();
            Assert.That(clockRenderers.Length, Is.GreaterThan(0));
            Assert.That(deskRenderers.Length, Is.GreaterThan(0));
            Assert.That(chairRenderers.Length, Is.GreaterThan(0));
            Assert.That(planeCollider, Is.Not.Null);

            FallingClockAnimation clockAnimation = clockRoot.GetComponent<FallingClockAnimation>();
            MovingTableAnimation tableAnimation = tableRoot.GetComponent<MovingTableAnimation>();
            StressEventAnimationDriver clockDriver = clockRoot.GetComponent<StressEventAnimationDriver>();
            StressEventAnimationDriver tableDriver = tableRoot.GetComponent<StressEventAnimationDriver>();

            var clockSettings = new SerializedObject(clockAnimation);
            clockSettings.FindProperty("duration").floatValue = 0.02f;
            clockSettings.FindProperty("slideDuration").floatValue = 0.05f;
            float groundClearance = clockSettings.FindProperty("groundClearance").floatValue;
            bool slideDisabled = clockSettings.FindProperty("disableSlide").boolValue;
            bool usesCustomSlideOffset = clockSettings.FindProperty("useCustomSlideOffset").boolValue;
            float expectedSlideDistance = slideDisabled
                ? 0f
                : usesCustomSlideOffset
                    ? new Vector2(
                        clockSettings.FindProperty("slideOffsetX").floatValue,
                        clockSettings.FindProperty("slideOffsetZ").floatValue).magnitude
                    : Mathf.Abs(clockSettings.FindProperty("slideDistance").floatValue);
            clockSettings.ApplyModifiedPropertiesWithoutUndo();

            var tableSettings = new SerializedObject(tableAnimation);
            tableSettings.FindProperty("duration").floatValue = 0.02f;
            tableSettings.ApplyModifiedPropertiesWithoutUndo();

            Vector3 initialClockPosition = clock.position;
            Vector3 initialDeskPosition = desk.position;
            Vector3 initialChairPosition = chair.position;
            Quaternion initialDeskRotation = desk.rotation;
            Quaternion initialChairRotation = chair.rotation;
            Bounds initialDeskBounds = GetAggregateBounds(deskRenderers);
            Bounds initialChairBounds = GetAggregateBounds(chairRenderers);

            clockDriver.PlayVisualOnly();
            tableDriver.PlayVisualOnly();

            bool observedClockGroundedBeforeSlide = false;
            for (int frame = 0; frame < 240; frame++)
            {
                yield return null;
                Bounds clockBounds = GetAggregateBounds(clockRenderers);
                float clockHorizontalTravel = Vector2.Distance(
                    new Vector2(clock.position.x, clock.position.z),
                    new Vector2(initialClockPosition.x, initialClockPosition.z));
                if (Mathf.Abs(clockBounds.min.y - (planeCollider.bounds.max.y + groundClearance)) < 0.03f
                    && clockHorizontalTravel < 0.18f)
                {
                    observedClockGroundedBeforeSlide = true;
                }
            }

            Bounds finalClockBounds = GetAggregateBounds(clockRenderers);
            Assert.That(observedClockGroundedBeforeSlide, Is.True);
            Assert.That(finalClockBounds.min.y, Is.EqualTo(planeCollider.bounds.max.y + groundClearance).Within(0.03f));
            Assert.That(Vector3.Dot(clock.forward, Vector3.up), Is.GreaterThan(0.99f));
            Assert.That(
                Vector2.Distance(
                    new Vector2(clock.position.x, clock.position.z),
                    new Vector2(initialClockPosition.x, initialClockPosition.z)),
                Is.EqualTo(expectedSlideDistance).Within(0.04f));

            Vector3 deskDisplacement = desk.position - initialDeskPosition;
            Vector3 chairDisplacement = chair.position - initialChairPosition;
            Assert.That(
                Vector3.Dot(deskDisplacement.normalized, chairDisplacement.normalized),
                Is.EqualTo(-1f).Within(0.01f));
            float initialVisualSeparation = Vector2.Distance(
                new Vector2(initialDeskBounds.center.x, initialDeskBounds.center.z),
                new Vector2(initialChairBounds.center.x, initialChairBounds.center.z));
            Bounds finalDeskBounds = GetAggregateBounds(deskRenderers);
            Bounds finalChairBounds = GetAggregateBounds(chairRenderers);
            float finalVisualSeparation = Vector2.Distance(
                new Vector2(finalDeskBounds.center.x, finalDeskBounds.center.z),
                new Vector2(finalChairBounds.center.x, finalChairBounds.center.z));
            Assert.That(finalVisualSeparation, Is.GreaterThan(initialVisualSeparation));
            Assert.That(Quaternion.Angle(desk.rotation, Quaternion.AngleAxis(20f, Vector3.up) * initialDeskRotation), Is.LessThan(1f));
            Assert.That(Quaternion.Angle(chair.rotation, Quaternion.AngleAxis(-20f, Vector3.up) * initialChairRotation), Is.LessThan(1f));

            yield return new ExitPlayMode();
        }

        private static GameObject CreateVisualPart(Transform parent, string partName, Vector3 visualLocalPosition)
        {
            GameObject part = new GameObject(partName);
            part.transform.SetParent(parent, false);

            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = $"{partName}Visual";
            visual.transform.SetParent(part.transform, false);
            visual.transform.localPosition = visualLocalPosition;
            Object.DestroyImmediate(visual.GetComponent<Collider>());
            return part;
        }

        private static Bounds GetAggregateBounds(Renderer[] renderers)
        {
            Bounds bounds = default;
            bool hasBounds = false;
            foreach (Renderer renderer in renderers)
            {
                if (renderer == null)
                {
                    continue;
                }

                if (!hasBounds)
                {
                    bounds = renderer.bounds;
                    hasBounds = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            return bounds;
        }

        private static Renderer[] GetGroupRenderers(Transform root, params string[] partNames)
        {
            var renderers = new System.Collections.Generic.List<Renderer>();
            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
            {
                if (System.Array.IndexOf(partNames, candidate.name) < 0)
                {
                    continue;
                }

                renderers.AddRange(candidate.GetComponentsInChildren<Renderer>(true));
            }

            return renderers.ToArray();
        }

        private static Transform FindChild(Transform root, string childName)
        {
            foreach (Transform candidate in root.GetComponentsInChildren<Transform>(true))
            {
                if (candidate.name == childName)
                {
                    return candidate;
                }
            }

            return null;
        }

        [TearDown]
        public void TearDown()
        {
            if (_clockRoot != null)
            {
                Object.DestroyImmediate(_clockRoot);
                _clockRoot = null;
            }

            if (_tableRoot != null)
            {
                Object.DestroyImmediate(_tableRoot);
                _tableRoot = null;
            }

            if (_landingSurface != null)
            {
                Object.DestroyImmediate(_landingSurface);
                _landingSurface = null;
            }
        }

        private static IEnumerator WaitForFrames(int frameCount)
        {
            for (int index = 0; index < frameCount; index++)
            {
                yield return null;
            }
        }
    }
}
