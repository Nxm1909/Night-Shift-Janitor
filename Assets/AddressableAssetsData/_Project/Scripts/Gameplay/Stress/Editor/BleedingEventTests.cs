using System.Collections;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class BleedingEventTests
    {
        private readonly List<Object> _owned = new();
        private BleedingEventController _controller;
        private StressSystem _stressSystem;
        private PlayerController _player;
        private BleedingFloorStain _floorStain;
        private CanvasGroup _overlay;
        private Collider _floorCollider;
        private Collider _ceilingCollider;
        private SpriteRenderer _ceilingBlood;
        private bool _previousQueriesHitBackfaces;

        [Test]
        public void BloodStainActivatesMissionOnlyForGameplayAndCannotReturnAfterCleaning()
        {
            GameObject stainObject = new("MissionBloodStain");
            _owned.Add(stainObject);
            stainObject.AddComponent<SpriteRenderer>();
            BoxCollider interactionCollider = stainObject.AddComponent<BoxCollider>();
            interactionCollider.enabled = false;
            BleedingFloorStain stain = stainObject.AddComponent<BleedingFloorStain>();
            int activations = 0;
            System.Action<ObjectiveId> listener = id =>
            {
                if (id == ObjectiveId.CleanBlood) activations++;
            };
            MissionEvents.ObjectiveActivationRequested += listener;
            try
            {
                stain.BeginActivation(false);
                stain.ShowAt(Vector3.zero, Quaternion.identity);
                Assert.That(activations, Is.Zero, "Inspector visual preview must not activate the mission objective.");

                stain.BeginActivation(true);
                stain.ShowAt(Vector3.one, Quaternion.identity);
                Assert.That(activations, Is.EqualTo(1));
                Assert.That(stain.IsVisible, Is.True);
                Assert.That(interactionCollider.enabled, Is.True);

                stain.CleanByPlayer();
                stain.ShowAt(Vector3.right, Quaternion.identity);
                Assert.That(stain.IsVisible, Is.False);
                Assert.That(interactionCollider.enabled, Is.False);
                Assert.That(activations, Is.EqualTo(1));

                stain.BeginActivation(true);
                stain.ShowAt(Vector3.zero, Quaternion.identity);
                Assert.That(stain.IsVisible, Is.True, "A new activation permits a fresh stain.");
                Assert.That(activations, Is.EqualTo(2));
            }
            finally
            {
                MissionEvents.ObjectiveActivationRequested -= listener;
            }
        }

        [Test]
        public void BloodStainHoldProgressUsesBloodArtworkAndRestoresOnCancel()
        {
            GameObject stainObject = new("BloodArtworkHoldTest");
            _owned.Add(stainObject);
            SpriteRenderer sourceRenderer = stainObject.AddComponent<SpriteRenderer>();
            sourceRenderer.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(
                "Assets/AddressableAssetsData/_Project/Textures/UI/blood_splat.png");
            Assert.That(sourceRenderer.sprite, Is.Not.Null, "The existing blood splat art should be available.");

            BoxCollider collider = stainObject.AddComponent<BoxCollider>();
            GameObject poolObject = new("BloodPoolVisual");
            poolObject.transform.SetParent(stainObject.transform, false);
            MeshRenderer poolRenderer = poolObject.AddComponent<MeshRenderer>();
            BleedingFloorStain stain = stainObject.AddComponent<BleedingFloorStain>();

            stain.BeginActivation(false);
            stain.ShowAt(Vector3.zero, Quaternion.identity);
            Transform artwork = stainObject.transform.Find("BloodArtworkVisual");
            NightShiftJanitor.Core.Interfaces.IHoldInteractionProgress progress =
                stainObject.GetComponent<NightShiftJanitor.Core.Interfaces.IHoldInteractionProgress>();
            Assert.That(artwork, Is.Not.Null, "The blood image should render on its own cleanable transform.");
            Assert.That(progress, Is.SameAs(stain), "The normal hold target lookup should find the stain progress handler.");
            Assert.That(poolRenderer.enabled, Is.False, "The red tinted water mesh should stay hidden.");

            Vector3 originalScale = artwork.localScale;
            Vector3 originalColliderSize = collider.bounds.size;
            progress.SetHoldProgress(0.25f);
            float earlyScale = artwork.localScale.x;
            progress.SetHoldProgress(0.6f);
            Assert.That(artwork.localScale.x, Is.LessThan(earlyScale), "The image should shrink continuously during the hold.");
            Assert.That(collider.bounds.size, Is.EqualTo(originalColliderSize), "Visual progress must not shrink the interaction collider.");

            progress.SetHoldProgress(0f);
            Assert.That(artwork.localScale, Is.EqualTo(originalScale), "Releasing E should restore the stain for a later attempt.");
            progress.SetHoldProgress(0.5f);
            progress.SetHoldProgress(1f);
            stain.CleanByPlayer();
            Assert.That(stain.IsVisible, Is.False, "Completion should hide the already-shrunk blood image without popping it back in.");
            Assert.That(collider.enabled, Is.False);
        }

        [UnityTest]
        public IEnumerator BleedingTimelineStartsAtImpactEscalatesAndHonorsCooldown()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            Time.captureFramerate = 60;
            CreateFixture(
                entryDelay: 0.02f,
                fallDuration: 0.05f,
                escalationTime: 0.25f,
                fullOverlayTime: 0.45f,
                exitFadeDuration: 0.05f,
                cooldownDuration: 0.3f);
            yield return null;

            _controller.Enter(_player);
            yield return null;
            Assert.That(_stressSystem.CurrentStress, Is.Zero, "Stress must wait for the floor impact.");

            float impactDeadline = Time.realtimeSinceStartup + 1f;
            while (!_floorStain.IsVisible && Time.realtimeSinceStartup < impactDeadline)
            {
                yield return null;
            }

            Assert.That(_floorStain.IsVisible, Is.True, "The drop should reach the assigned floor before its first stress tick.");
            Assert.That(_stressSystem.CurrentStress, Is.EqualTo(2));
            Assert.That(_floorStain.transform.position.y, Is.EqualTo(_floorCollider.bounds.max.y + 0.01f).Within(0.01f));

            yield return WaitForFrames(20);
            Assert.That(_stressSystem.CurrentStress, Is.GreaterThanOrEqualTo(6), "The +4 escalation must begin at the configured threshold.");

            yield return WaitForFrames(25);
            Assert.That(_overlay.alpha, Is.EqualTo(0.75f).Within(0.05f));

            int stressAtExit = _stressSystem.CurrentStress;
            _controller.Exit();
            Assert.That(_controller.IsSessionActive, Is.True, "Leaving cannot clean the blood source.");
            _floorStain.SetHoldProgress(1f);
            _floorStain.CleanByPlayer();
            yield return WaitForFrames(8);
            Assert.That(_stressSystem.CurrentStress, Is.EqualTo(stressAtExit));
            Assert.That(_overlay.alpha, Is.EqualTo(0f).Within(0.05f));
            Assert.That(_ceilingBlood.enabled, Is.False, "Cleaning also removes the ceiling blood.");

            _controller.Enter(_player);
            yield return WaitForFrames(8);
            Assert.That(_stressSystem.CurrentStress, Is.EqualTo(stressAtExit), "Cooldown must block a new activation.");

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator CleaningBloodCancelsDripsStressOverlayAndCeilingImmediately()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            Time.captureFramerate = 60;
            CreateFixture(0f, 0.04f, 0.08f, 0.12f);
            SerializedObject settings = new(_controller);
            settings.FindProperty("dropInterval").floatValue = 0.05f;
            settings.ApplyModifiedPropertiesWithoutUndo();
            _controller.Enter(_player);
            yield return WaitForFrames(20);
            Assert.That(_floorStain.IsVisible, Is.True);
            Assert.That(_controller.CanResetNow(), Is.False, "The event must not time out before cleaning.");
            Assert.That(_overlay.alpha, Is.GreaterThan(0f));
            SpriteRenderer falling = (SpriteRenderer)settings.FindProperty("fallingBlood").objectReferenceValue;
            int beforeCleaning = _stressSystem.CurrentStress;

            _floorStain.SetHoldProgress(1f);
            _floorStain.CleanByPlayer();
            Assert.That(_controller.IsSessionActive, Is.False);
            Assert.That(_controller.IsResetComplete, Is.True);
            Assert.That(_overlay.alpha, Is.Zero);
            Assert.That(_ceilingBlood.enabled, Is.False);
            Assert.That(falling.enabled, Is.False);
            yield return WaitForFrames(150);
            Assert.That(_stressSystem.CurrentStress, Is.EqualTo(beforeCleaning));
            Assert.That(_overlay.alpha, Is.Zero);
            Assert.That(_floorStain.IsVisible, Is.False);
            Assert.That(falling.enabled, Is.False, "A queued repeat drop must not restart after cleaning.");
            Assert.That(_ceilingBlood.enabled, Is.False);
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator BleedingGeometryUsesOneVerticalPathAndResetClearsSingleStain()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            Time.captureFramerate = 60;
            CreateFixture(entryDelay: 0f, fallDuration: 0.04f, escalationTime: 5f, fullOverlayTime: 6f);
            yield return null;

            _controller.PlayVisualOnly(_player);
            float impactDeadline = Time.realtimeSinceStartup + 1f;
            while (!_floorStain.IsVisible && Time.realtimeSinceStartup < impactDeadline)
            {
                yield return null;
            }

            Assert.That(_floorStain.IsVisible, Is.True);
            Assert.That(_floorStain.transform.position.x, Is.EqualTo(0f).Within(0.02f));
            Assert.That(_floorStain.transform.position.z, Is.EqualTo(0.5f).Within(0.02f));
            Assert.That(_stressSystem.CurrentStress, Is.Zero, "Visual preview must preserve authored geometry without applying stress.");

            _controller.ResetEventForDebug();
            Assert.That(_floorStain.IsVisible, Is.False);
            Assert.That(_overlay.alpha, Is.Zero);

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator RepeatedDropsKeepFirstPoseAndFloorClearanceMovesWorldUp()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            Time.captureFramerate = 60;
            _previousQueriesHitBackfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            CreateFixture(
                entryDelay: 0f,
                fallDuration: 0.04f,
                escalationTime: 5f,
                fullOverlayTime: 6f,
                useDownwardFloorNormal: true);

            var controllerSettings = new SerializedObject(_controller);
            controllerSettings.FindProperty("repeatDrops").boolValue = true;
            controllerSettings.FindProperty("dropInterval").floatValue = 0.05f;
            controllerSettings.ApplyModifiedPropertiesWithoutUndo();
            yield return null;

            _controller.PlayVisualOnly();
            yield return WaitForFrames(5);
            Assert.That(_floorStain.IsVisible, Is.True);
            Vector3 firstImpact = _floorStain.transform.position;
            Assert.That(firstImpact.y, Is.EqualTo(0.01f).Within(0.005f));

            Camera playerCamera = _player.GetComponentInChildren<Camera>();
            playerCamera.transform.forward = Vector3.right;
            yield return WaitForFrames(12);

            Assert.That(_floorStain.transform.position.x, Is.EqualTo(firstImpact.x).Within(0.005f));
            Assert.That(_floorStain.transform.position.z, Is.EqualTo(firstImpact.z).Within(0.005f));
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator SignedPlacementOffsetsRemainNegativeAndMoveBloodInTheOppositeDirection()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            Time.captureFramerate = 60;
            CreateFixture(entryDelay: 0f, fallDuration: 0.04f, escalationTime: 5f, fullOverlayTime: 6f);

            var settings = new SerializedObject(_controller);
            settings.FindProperty("frontOffset").floatValue = -0.5f;
            settings.FindProperty("ceilingClearance").floatValue = -0.1f;
            settings.FindProperty("floorClearance").floatValue = -0.02f;
            settings.ApplyModifiedPropertiesWithoutUndo();
            yield return null;

            settings.Update();
            Assert.That(settings.FindProperty("frontOffset").floatValue, Is.EqualTo(-0.5f).Within(0.001f));
            Assert.That(settings.FindProperty("ceilingClearance").floatValue, Is.EqualTo(-0.1f).Within(0.001f));
            Assert.That(settings.FindProperty("floorClearance").floatValue, Is.EqualTo(-0.02f).Within(0.001f));

            _controller.PlayVisualOnly();
            yield return WaitForFrames(20);

            Assert.That(_floorStain.IsVisible, Is.True);
            Assert.That(_floorStain.transform.position.z, Is.EqualTo(-0.5f).Within(0.02f));
            Assert.That(
                _floorStain.transform.position.y,
                Is.EqualTo(_floorCollider.bounds.max.y - 0.02f).Within(0.01f));
            Assert.That(
                _ceilingBlood.transform.position.y,
                Is.EqualTo(_ceilingCollider.bounds.min.y + 0.1f).Within(0.01f));

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator SampleSceneBleedingVisualsUseCurrentWiring()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            Time.captureFramerate = 60;
            SceneManager.LoadScene("Assets/Scenes/MainScene.unity");
            yield return WaitForFrames(2);

            BleedingEventController controller = Object.FindFirstObjectByType<BleedingEventController>();
            Assert.That(controller, Is.Not.Null);
            BleedingFloorStain stain = controller.GetComponentInChildren<BleedingFloorStain>(true);
            Assert.That(stain, Is.Not.Null);
            Assert.That(stain.IsVisible, Is.False);

            var settings = new SerializedObject(controller);
            PlayerController scenePlayer = Object.FindFirstObjectByType<PlayerController>();
            SerializedProperty ceilingProperty = new SerializedObject(controller).FindProperty("ceilingSurface");
            Collider sceneCeiling = ceilingProperty.objectReferenceValue as Collider;
            if (scenePlayer != null && sceneCeiling != null)
            {
                Vector3 ceilingCenter = sceneCeiling.bounds.center;
                scenePlayer.transform.SetPositionAndRotation(
                    new Vector3(ceilingCenter.x, scenePlayer.transform.position.y, ceilingCenter.z - 1.5f),
                    Quaternion.identity);
                Physics.SyncTransforms();
            }
            settings.FindProperty("entryDelay").floatValue = 0f;
            settings.FindProperty("fallDuration").floatValue = 0.05f;
            settings.FindProperty("escalationTime").floatValue = 1f;
            settings.FindProperty("fullOverlayTime").floatValue = 2f;
            settings.ApplyModifiedPropertiesWithoutUndo();

            controller.PlayVisualOnly();
            yield return WaitForFrames(30);
            Assert.That(stain.IsVisible, Is.True);

            controller.ResetEventForDebug();
            Assert.That(stain.IsVisible, Is.False);
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator PreparedBleedingRequiresAnAuthoredValidSurfaceRegion()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            CreateFixture(entryDelay: 0f, fallDuration: 0.04f, escalationTime: 5f, fullOverlayTime: 6f);

            SerializedObject settings = new(_controller);
            SerializedProperty regions = settings.FindProperty("surfaceRegions");
            regions.arraySize = 1;
            SerializedProperty region = regions.GetArrayElementAtIndex(0);
            region.FindPropertyRelative("stableId").stringValue = "FixtureSurface";
            region.FindPropertyRelative("ceilingCollider").objectReferenceValue = _ceilingCollider;
            region.FindPropertyRelative("floorCollider").objectReferenceValue = _floorCollider;
            region.FindPropertyRelative("allowedBounds").FindPropertyRelative("m_Center").vector3Value = new Vector3(0f, 0f, 0.5f);
            region.FindPropertyRelative("allowedBounds").FindPropertyRelative("m_Extent").vector3Value = new Vector3(5f, 5f, 5f);
            region.FindPropertyRelative("selectionWeight").floatValue = 1f;
            settings.ApplyModifiedPropertiesWithoutUndo();
            yield return null;

            Assert.That(_controller.HasCandidates(default), Is.True);
            Assert.That(_controller.TryPrepare(default, new System.Random(7)), Is.True);
            Assert.That(_controller.IsPrepared, Is.True);
            Assert.That(_controller.PreparedRegionId, Is.EqualTo("FixtureSurface"));
            Assert.That(_controller.TryPlayPrepared(), Is.True);
            Assert.That(_controller.IsSessionActive, Is.True);

            _controller.ResetToInitialState();
            yield return WaitForFrames(5);
            Assert.That(_controller.IsResetComplete, Is.True);
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator PreparedBleedingAbortsWhenSurfaceBoundsCannotResolveDrop()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            CreateFixture(entryDelay: 0f, fallDuration: 0.04f, escalationTime: 5f, fullOverlayTime: 6f);

            SerializedObject settings = new(_controller);
            SerializedProperty regions = settings.FindProperty("surfaceRegions");
            regions.arraySize = 1;
            SerializedProperty region = regions.GetArrayElementAtIndex(0);
            region.FindPropertyRelative("ceilingCollider").objectReferenceValue = _ceilingCollider;
            region.FindPropertyRelative("floorCollider").objectReferenceValue = _floorCollider;
            region.FindPropertyRelative("allowedBounds").FindPropertyRelative("m_Center").vector3Value = new Vector3(100f, 100f, 100f);
            region.FindPropertyRelative("allowedBounds").FindPropertyRelative("m_Extent").vector3Value = Vector3.one;
            region.FindPropertyRelative("selectionWeight").floatValue = 1f;
            settings.ApplyModifiedPropertiesWithoutUndo();
            yield return null;

            Assert.That(_controller.TryPrepare(default, new System.Random(1)), Is.False);
            Assert.That(_controller.IsPrepared, Is.False);
            Assert.That(_controller.IsSessionActive, Is.False);
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator TaskPlacementUsesTheExactPuddlePointAndStartsWhileVisible()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            _previousQueriesHitBackfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = false;
            CreateFixture(
                entryDelay: 10f,
                fallDuration: 0.04f,
                escalationTime: 5f,
                fullOverlayTime: 6f,
                useDownwardCeilingNormal: true);

            GameObject areaObject = new("TaskBleedingArea");
            _owned.Add(areaObject);
            AbnormalArea area = areaObject.AddComponent<AbnormalArea>();
            SerializedObject serializedArea = new(area);
            SerializedProperty areaBounds = serializedArea.FindProperty("bounds");
            areaBounds.arraySize = 1;
            areaBounds.GetArrayElementAtIndex(0).FindPropertyRelative("m_Center").vector3Value = Vector3.zero;
            areaBounds.GetArrayElementAtIndex(0).FindPropertyRelative("m_Extent").vector3Value = new Vector3(5f, 3f, 5f);
            serializedArea.ApplyModifiedPropertiesWithoutUndo();

            SerializedObject settings = new(_controller);
            SerializedProperty regions = settings.FindProperty("surfaceRegions");
            regions.arraySize = 1;
            SerializedProperty region = regions.GetArrayElementAtIndex(0);
            region.FindPropertyRelative("stableId").stringValue = "TaskAreaSurface";
            region.FindPropertyRelative("area").objectReferenceValue = area;
            region.FindPropertyRelative("ceilingCollider").objectReferenceValue = _ceilingCollider;
            region.FindPropertyRelative("floorCollider").objectReferenceValue = _floorCollider;
            region.FindPropertyRelative("allowedBounds").FindPropertyRelative("m_Center").vector3Value = new Vector3(0f, 1f, 0f);
            region.FindPropertyRelative("allowedBounds").FindPropertyRelative("m_Extent").vector3Value = new Vector3(5f, 3f, 5f);
            region.FindPropertyRelative("selectionWeight").floatValue = 1f;
            settings.ApplyModifiedPropertiesWithoutUndo();

            Transform camera = _player.GetComponentInChildren<Camera>().transform;
            camera.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);
            Vector3 taskPosition = new(0f, 0f, 1.5f);
            _player.transform.position = taskPosition;
            AbnormalContext context = new(
                1,
                NightShiftJanitor.Gameplay.TimeShift.ShiftPhase.IN_PROGRESS,
                21f,
                0.5f,
                _player.transform.position,
                camera.position,
                camera.forward,
                null,
                true,
                null,
                70,
                area,
                taskPosition,
                0f,
                0f,
                false,
                true);

            yield return null;
            Assert.That(_controller.TryPrepare(context, new System.Random(1)), Is.True,
                "The authored puddle point should resolve directly against its floor and ceiling.");
            Vector3 selected = _controller.PreparedFloorPosition;
            Assert.That(selected.x, Is.EqualTo(taskPosition.x).Within(0.001f));
            Assert.That(selected.z, Is.EqualTo(taskPosition.z).Within(0.001f));
            Assert.That(area.Contains(selected), Is.True);
            Assert.That(Vector2.Distance(new Vector2(selected.x, selected.z),
                new Vector2(_player.transform.position.x, _player.transform.position.z)), Is.LessThan(0.001f));
            Assert.That(_controller.TryPlayPrepared(), Is.True);
            Assert.That(_ceilingBlood.enabled, Is.True,
                "The objective encounter skips entryDelay and begins its validated visual immediately.");

            _controller.ResetToInitialState();
            yield return WaitForFrames(5);
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator ControlledDripVariationStaysBoundedAndSelectsBothVariants()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            CreateFixture(entryDelay: 0f, fallDuration: 0.04f, escalationTime: 5f, fullOverlayTime: 6f);

            SerializedObject settings = new(_controller);
            SerializedProperty regions = settings.FindProperty("surfaceRegions");
            regions.arraySize = 1;
            SerializedProperty region = regions.GetArrayElementAtIndex(0);
            region.FindPropertyRelative("stableId").stringValue = "VariationSurface";
            region.FindPropertyRelative("ceilingCollider").objectReferenceValue = _ceilingCollider;
            region.FindPropertyRelative("floorCollider").objectReferenceValue = _floorCollider;
            region.FindPropertyRelative("allowedBounds").FindPropertyRelative("m_Center").vector3Value = new Vector3(0f, 0f, 0.5f);
            region.FindPropertyRelative("allowedBounds").FindPropertyRelative("m_Extent").vector3Value = new Vector3(5f, 5f, 5f);
            region.FindPropertyRelative("selectionWeight").floatValue = 1f;
            settings.FindProperty("useControlledVariation").boolValue = true;
            settings.FindProperty("singleDripWeight").floatValue = 1f;
            settings.FindProperty("repeatingDripWeight").floatValue = 1f;
            settings.FindProperty("forwardOffsetMinimum").floatValue = 1f;
            settings.FindProperty("forwardOffsetMaximum").floatValue = 1.8f;
            settings.FindProperty("lateralOffsetMinimum").floatValue = -0.4f;
            settings.FindProperty("lateralOffsetMaximum").floatValue = 0.4f;
            settings.FindProperty("dropIntervalMinimum").floatValue = 1.8f;
            settings.FindProperty("dropIntervalMaximum").floatValue = 2.8f;
            settings.ApplyModifiedPropertiesWithoutUndo();
            yield return null;

            bool sawSingle = false;
            bool sawRepeating = false;
            for (int seed = 1; seed <= 64; seed++)
            {
                _controller.ResetEventForDebug();
                Assert.That(_controller.TryPrepare(default, new System.Random(seed)), Is.True);
                Assert.That(_controller.PreparedForwardOffset, Is.InRange(1f, 1.8f));
                Assert.That(_controller.PreparedLateralOffset, Is.InRange(-0.4f, 0.4f));
                Assert.That(_controller.PreparedDropInterval, Is.InRange(1.8f, 2.8f));
                sawSingle |= _controller.PreparedVariant == BleedingDripVariant.SingleDrip;
                sawRepeating |= _controller.PreparedVariant == BleedingDripVariant.RepeatingDrip;
                _controller.ClearPreparedState();
            }

            Assert.That(sawSingle, Is.True, "The bounded weighted sampler should select SingleDrip.");
            Assert.That(sawRepeating, Is.True, "The bounded weighted sampler should select RepeatingDrip.");
            yield return new ExitPlayMode();
        }

        private void CreateFixture(
            float entryDelay,
            float fallDuration,
            float escalationTime,
            float fullOverlayTime,
            float exitFadeDuration = 0.05f,
            float cooldownDuration = 0.2f,
            bool useDownwardFloorNormal = false,
            bool useDownwardCeilingNormal = false)
        {
            StressSettings settings = ScriptableObject.CreateInstance<StressSettings>();
            _owned.Add(settings);

            GameObject stressObject = new("BleedingStressSystemTest");
            _owned.Add(stressObject);
            stressObject.SetActive(false);
            _stressSystem = stressObject.AddComponent<StressSystem>();
            var stressSettings = new SerializedObject(_stressSystem);
            stressSettings.FindProperty("settings").objectReferenceValue = settings;
            stressSettings.ApplyModifiedPropertiesWithoutUndo();
            stressObject.SetActive(true);

            StressEventDefinition initial = CreateDefinition("InitialBleeding", 2);
            StressEventDefinition escalated = CreateDefinition("EscalatedBleeding", 4);

            GameObject floorObject = new("BleedingFloor");
            _owned.Add(floorObject);
            if (useDownwardFloorNormal)
            {
                Mesh floorMesh = new()
                {
                    vertices = new[]
                    {
                        new Vector3(-5f, 0f, -5f),
                        new Vector3(5f, 0f, -5f),
                        new Vector3(-5f, 0f, 5f),
                        new Vector3(5f, 0f, 5f)
                    },
                    triangles = new[] { 0, 1, 2, 2, 1, 3 }
                };
                floorMesh.RecalculateBounds();
                _owned.Add(floorMesh);
                MeshCollider meshCollider = floorObject.AddComponent<MeshCollider>();
                meshCollider.sharedMesh = floorMesh;
                _floorCollider = meshCollider;
            }
            else
            {
                BoxCollider boxCollider = floorObject.AddComponent<BoxCollider>();
                boxCollider.size = new Vector3(10f, 0.1f, 10f);
                _floorCollider = boxCollider;
            }

            GameObject ceilingObject = new("BleedingCeiling");
            _owned.Add(ceilingObject);
            ceilingObject.transform.position = new Vector3(0f, 2.5f, 0f);
            if (useDownwardCeilingNormal)
            {
                Mesh ceilingMesh = new()
                {
                    vertices = new[]
                    {
                        new Vector3(-5f, 0f, -5f),
                        new Vector3(5f, 0f, -5f),
                        new Vector3(-5f, 0f, 5f),
                        new Vector3(5f, 0f, 5f)
                    },
                    triangles = new[] { 0, 1, 2, 2, 1, 3 }
                };
                ceilingMesh.RecalculateBounds();
                _owned.Add(ceilingMesh);
                MeshCollider meshCollider = ceilingObject.AddComponent<MeshCollider>();
                meshCollider.sharedMesh = ceilingMesh;
                _ceilingCollider = meshCollider;
            }
            else
            {
                BoxCollider ceilingCollider = ceilingObject.AddComponent<BoxCollider>();
                ceilingCollider.size = new Vector3(10f, 0.1f, 10f);
                _ceilingCollider = ceilingCollider;
            }

            GameObject root = new("BleedingEventTest");
            _owned.Add(root);
            root.SetActive(false);
            _controller = root.AddComponent<BleedingEventController>();

            GameObject ceilingBloodObject = new("CeilingBlood");
            ceilingBloodObject.transform.SetParent(root.transform, false);
            _ceilingBlood = ceilingBloodObject.AddComponent<SpriteRenderer>();

            GameObject fallingBloodObject = new("FallingBlood");
            fallingBloodObject.transform.SetParent(root.transform, false);
            SpriteRenderer fallingBlood = fallingBloodObject.AddComponent<SpriteRenderer>();

            GameObject floorStainObject = new("FloorStain");
            floorStainObject.transform.SetParent(root.transform, false);
            SpriteRenderer floorRenderer = floorStainObject.AddComponent<SpriteRenderer>();
            _floorStain = floorStainObject.AddComponent<BleedingFloorStain>();

            GameObject overlayObject = new("BloodOverlay");
            overlayObject.transform.SetParent(root.transform, false);
            _overlay = overlayObject.AddComponent<CanvasGroup>();

            GameObject playerObject = new("BleedingPlayer");
            _owned.Add(playerObject);
            playerObject.SetActive(false);
            _player = playerObject.AddComponent<PlayerController>();
            GameObject cameraObject = new("BleedingCamera");
            cameraObject.transform.SetParent(playerObject.transform, false);
            cameraObject.transform.localPosition = new Vector3(0f, 1f, 0f);
            cameraObject.transform.forward = Vector3.forward;
            cameraObject.AddComponent<Camera>();
            playerObject.SetActive(true);
            playerObject.GetComponent<PlayerController>().enabled = false;

            var serialized = new SerializedObject(_controller);
            serialized.FindProperty("stressSystem").objectReferenceValue = _stressSystem;
            serialized.FindProperty("initialStressDefinition").objectReferenceValue = initial;
            serialized.FindProperty("escalatedStressDefinition").objectReferenceValue = escalated;
            serialized.FindProperty("ceilingSurface").objectReferenceValue = _ceilingCollider;
            serialized.FindProperty("landingSurface").objectReferenceValue = _floorCollider;
            serialized.FindProperty("ceilingBlood").objectReferenceValue = _ceilingBlood;
            serialized.FindProperty("fallingBlood").objectReferenceValue = fallingBlood;
            serialized.FindProperty("floorStain").objectReferenceValue = _floorStain;
            serialized.FindProperty("screenOverlay").objectReferenceValue = _overlay;
            serialized.FindProperty("entryDelay").floatValue = entryDelay;
            serialized.FindProperty("fallDuration").floatValue = fallDuration;
            serialized.FindProperty("frontOffset").floatValue = 0.5f;
            serialized.FindProperty("ceilingClearance").floatValue = 0.01f;
            serialized.FindProperty("floorClearance").floatValue = 0.01f;
            serialized.FindProperty("escalationTime").floatValue = escalationTime;
            serialized.FindProperty("fullOverlayTime").floatValue = fullOverlayTime;
            serialized.FindProperty("exitFadeDuration").floatValue = exitFadeDuration;
            serialized.FindProperty("cooldownDuration").floatValue = cooldownDuration;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            root.SetActive(true);
        }

        private StressEventDefinition CreateDefinition(string name, int delta)
        {
            StressEventDefinition definition = ScriptableObject.CreateInstance<StressEventDefinition>();
            definition.name = name;
            _owned.Add(definition);
            var serialized = new SerializedObject(definition);
            serialized.FindProperty("stressDelta").intValue = delta;
            serialized.FindProperty("mode").enumValueIndex = (int)StressEventMode.Continuous;
            serialized.FindProperty("tickInterval").floatValue = 1f;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return definition;
        }

        private static IEnumerator WaitForFrames(int frameCount)
        {
            for (int index = 0; index < frameCount; index++)
            {
                yield return null;
            }
        }

        [TearDown]
        public void TearDown()
        {
            for (int index = _owned.Count - 1; index >= 0; index--)
            {
                if (_owned[index] != null)
                {
                    Object.DestroyImmediate(_owned[index]);
                }
            }

            _owned.Clear();
            _controller = null;
            _stressSystem = null;
            _player = null;
            _floorStain = null;
            _overlay = null;
            _floorCollider = null;
            _ceilingCollider = null;
            _ceilingBlood = null;
            Physics.queriesHitBackfaces = _previousQueriesHitBackfaces;
            Time.captureFramerate = 0;
        }
    }
}
