using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using NightShiftJanitor.Gameplay.Detection;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class FallingClockLookAwayPlayModeTests
    {
        private GameObject _playerRoot;
        private GameObject _clockRoot;
        private GameObject _clockColliderObject;
        private GameObject _hierarchyParent;
        private GameObject _hierarchyChild;
        private GameObject _obstacle;
        private GameObject _eventRoot;

        [Test]
        public void LookAwayGateDefaultsToTimedResetWhenDisabled()
        {
            var clockObject = new GameObject("Default Falling Clock Animation");
            clockObject.SetActive(false);
            FallingClockAnimation animation = clockObject.AddComponent<FallingClockAnimation>();

            Assert.That(animation.CanResetNow(), Is.True);

            Object.DestroyImmediate(clockObject);
        }

        [UnityTest]
        public IEnumerator ResetWaitsUntilClockWasSeenAndThenLeavesUnobstructedViewport()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;

            _playerRoot = new GameObject("Visibility Test Player");
            GameObject cameraObject = new GameObject("Visibility Test Camera");
            cameraObject.transform.SetParent(_playerRoot.transform);
            Camera camera = cameraObject.AddComponent<Camera>();
            VisionDetector detector = _playerRoot.AddComponent<VisionDetector>();
            var detectorSettings = new SerializedObject(detector);
            detectorSettings.FindProperty("viewOrigin").objectReferenceValue = cameraObject.transform;
            detectorSettings.FindProperty("viewDistance").floatValue = 10f;
            detectorSettings.FindProperty("viewAngle").floatValue = 90f;
            detectorSettings.FindProperty("targetMask").intValue = 1 << 3;
            detectorSettings.FindProperty("obstacleMask").intValue = 1;
            detectorSettings.FindProperty("detectionInterval").floatValue = 0.02f;
            detectorSettings.ApplyModifiedPropertiesWithoutUndo();

            _clockRoot = new GameObject("Clock Visual");
            _clockRoot.transform.position = new Vector3(0f, 0f, 5f);
            Rigidbody body = _clockRoot.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            _clockColliderObject = new GameObject("Clock Collider");
            _clockColliderObject.layer = 3;
            _clockColliderObject.transform.SetParent(_clockRoot.transform, false);
            _clockColliderObject.AddComponent<BoxCollider>();

            _hierarchyParent = new GameObject("Clock Hierarchy Parent");
            _hierarchyParent.transform.position = new Vector3(-1f, 0f, 5f);
            _hierarchyChild = new GameObject("Clock Hierarchy Child Target");
            _hierarchyChild.layer = 3;
            _hierarchyChild.transform.SetParent(_hierarchyParent.transform, false);
            Collider hierarchyCollider = _hierarchyChild.AddComponent<BoxCollider>();
            hierarchyCollider.enabled = false;

            _obstacle = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _obstacle.name = "Vision Obstacle";
            _obstacle.transform.position = new Vector3(0f, 0f, 2f);
            _obstacle.transform.localScale = Vector3.one * 0.5f;

            _eventRoot = new GameObject("Falling Clock Event");
            _eventRoot.SetActive(false);
            FallingClockAnimation animation = _eventRoot.AddComponent<FallingClockAnimation>();
            AbnormalEvent abnormalEvent = _eventRoot.AddComponent<AbnormalEvent>();
            var animationSettings = new SerializedObject(animation);
            animationSettings.FindProperty("visualTarget").objectReferenceValue = _clockRoot.transform;
            animationSettings.FindProperty("resetOnlyAfterLookAway").boolValue = true;
            animationSettings.FindProperty("visionDetector").objectReferenceValue = detector;
            animationSettings.FindProperty("playerCamera").objectReferenceValue = camera;
            animationSettings.ApplyModifiedPropertiesWithoutUndo();
            Set(abnormalEvent, "requirePosition", false);
            Set(abnormalEvent, "presentationBehaviour", animation);
            Set(abnormalEvent, "activeDuration", 0.01f);

            _eventRoot.SetActive(true);
            yield return null;
            Assert.That(abnormalEvent.TryActivate(null), Is.True);
            Set(abnormalEvent, "_activeUntil", Time.time - 1f);

            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(detector.IsVisible(_clockRoot.transform), Is.False, "Obstacle should prevent the clock from counting as seen.");
            Assert.That(abnormalEvent.HasExpired, Is.False, "An unseen clock must keep the Director event active.");

            _obstacle.GetComponent<Collider>().enabled = false;
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(detector.IsVisible(_clockRoot.transform), Is.True);
            Assert.That(detector.IsVisible(_clockColliderObject.transform), Is.True, "Visibility queries should match child colliders.");
            hierarchyCollider.enabled = true;
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(detector.IsVisible(_hierarchyParent.transform), Is.True, "Visibility queries should match a visible child to its parent.");

            camera.aspect = 1f;
            camera.fieldOfView = 120f;
            _clockRoot.transform.position = new Vector3(5.5f, 0f, 5f);
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(detector.IsVisible(_clockRoot.transform), Is.False, "A clock outside the detector cone must not be visible.");
            Assert.That(abnormalEvent.HasExpired, Is.False, "A clock outside the detector cone must not count as seen.");

            camera.fieldOfView = 60f;
            _clockRoot.transform.position = new Vector3(3.5f, 0f, 5f);
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(detector.IsVisible(_clockRoot.transform), Is.True, "The vision cone should still contain the clock.");
            Assert.That(abnormalEvent.HasExpired, Is.False, "A clock outside the camera viewport must not count as seen.");

            _clockRoot.transform.position = new Vector3(0f, 0f, 11f);
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(detector.IsVisible(_clockRoot.transform), Is.False, "A clock beyond the detector range must not be visible.");
            Assert.That(abnormalEvent.HasExpired, Is.False, "An unseen clock outside detector range must keep the Director lock.");

            _clockRoot.transform.position = new Vector3(0f, 0f, 5f);
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(detector.IsVisible(_clockRoot.transform), Is.True);
            Assert.That(abnormalEvent.HasExpired, Is.False, "The clock must remain while the player is looking at it.");

            cameraObject.transform.rotation = Quaternion.LookRotation(Vector3.back);
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(detector.IsVisible(_clockRoot.transform), Is.False);
            Assert.That(abnormalEvent.HasExpired, Is.True, "After being seen, looking away should release the Director lock.");

            abnormalEvent.Stop();
            cameraObject.transform.rotation = Quaternion.identity;
            Assert.That(abnormalEvent.TryActivate(null), Is.True);
            // Wait for the detector's observable result, not a batch-mode frame count.
            float visibilityDeadline = Time.realtimeSinceStartup + 1f;
            while (!detector.IsVisible(_clockRoot.transform) && Time.realtimeSinceStartup < visibilityDeadline)
            {
                yield return null;
            }

            Assert.That(detector.IsVisible(_clockRoot.transform), Is.True,
                $"Clock={_clockRoot.transform.position}, collider={_clockColliderObject.GetComponent<Collider>().bounds.center}, camera={cameraObject.transform.position}, forward={cameraObject.transform.forward}");
            float minimumDurationEnd = Time.time + 0.5f;
            Set(abnormalEvent, "_activeUntil", minimumDurationEnd);
            Assert.That(abnormalEvent.HasExpired, Is.False, "Seeing the clock must not end its minimum active duration.");
            cameraObject.transform.rotation = Quaternion.LookRotation(Vector3.back);
            Assert.That(abnormalEvent.HasExpired, Is.False, "Looking away before the minimum duration must not end the event early.");
            while (Time.time < minimumDurationEnd)
            {
                Assert.That(abnormalEvent.HasExpired, Is.False);
                yield return null;
            }

            Assert.That(abnormalEvent.HasExpired, Is.True, "A look-away before the minimum duration must be remembered.");

            yield return new ExitPlayMode();
        }

        private static void Set(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"Missing field {fieldName}");
            field.SetValue(target, value);
        }

        [TearDown]
        public void TearDown()
        {
            Destroy(_eventRoot);
            Destroy(_obstacle);
            Destroy(_hierarchyParent);
            Destroy(_clockRoot);
            Destroy(_clockColliderObject);
            Destroy(_playerRoot);
        }

        private static void Destroy(GameObject target)
        {
            if (target != null)
            {
                Object.DestroyImmediate(target);
            }
        }
    }
}
