using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Editor
{
    public sealed class DayOneMissionFoundationTests
    {
        private readonly List<Object> _owned = new();
        private readonly List<MissionSystem> _enabledMissionSystems = new();

        [TearDown]
        public void TearDown()
        {
            foreach (MissionSystem system in _enabledMissionSystems)
            {
                if (system != null) InvokeLifecycle(system, "OnDisable");
            }

            _enabledMissionSystems.Clear();
            foreach (Object item in _owned)
            {
                if (item != null) Object.DestroyImmediate(item);
            }

            _owned.Clear();
        }

        [Test]
        public void OptionalBloodObjectiveNeverBlocksCompletion()
        {
            MissionSystem system = CreateMissionSystem();
            int completedEvents = 0;
            system.AllObjectivesCompleted += () => completedEvents++;
            Assert.That(system.AcceptMission(), Is.True);

            MissionEvents.ReportProgress(ObjectiveId.SweepTrash, 8f);
            MissionEvents.ReportProgress(ObjectiveId.CollectCan, 3f);
            MissionEvents.ReportProgress(ObjectiveId.CleanPuddle, 1f);
            MissionEvents.ReportProgress(ObjectiveId.CleanBlood, 1f);
            Assert.That(system.ObjectiveStates[4].IsActive, Is.False);
            Assert.That(system.ObjectiveStates[4].CurrentProgress, Is.Zero, "A hidden objective cannot receive progress before activation.");
            Assert.That(system.AreAllObjectivesCompleted, Is.False, "The lights are still required.");

            MissionEvents.ActivateObjective(ObjectiveId.CleanBlood);
            Assert.That(system.ObjectiveStates[4].IsActive, Is.True);
            MissionEvents.ReportProgress(ObjectiveId.TurnOffLights, 8f);

            Assert.That(system.AreAllObjectivesCompleted, Is.True, "Uncleaned blood is a side task and does not hold the shift.");
            Assert.That(completedEvents, Is.EqualTo(1));
            MissionEvents.ReportProgress(ObjectiveId.TurnOffLights, -1f);
            MissionEvents.ReportProgress(ObjectiveId.CleanBlood, 1f);
            Assert.That(completedEvents, Is.EqualTo(1), "Completion is terminal and reported once.");
            Assert.That(system.ObjectiveStates[3].CurrentProgress, Is.EqualTo(8f));
        }

        [Test]
        public void PowerOutageTemporarilyReplacesLightAndBloodObjectivesWithoutChangingProgress()
        {
            var system = CreateMissionSystem();
            system.AcceptMission();
            typeof(MissionSystem).GetMethod("ConfigureLightSweep", BindingFlags.Instance|BindingFlags.NonPublic).Invoke(system,new object[]{7,5});
            MissionEvents.ReportProgress(ObjectiveId.SweepTrash, 8f);
            MissionEvents.ReportProgress(ObjectiveId.CollectCan, 3f);
            MissionEvents.ReportProgress(ObjectiveId.CleanPuddle, 1f);
            MissionEvents.ActivateObjective(ObjectiveId.CleanBlood);
            typeof(MissionSystem).GetMethod("SyncLightsOffProgress", BindingFlags.Instance|BindingFlags.NonPublic).Invoke(system,new object[]{2,1});
            var lights = system.ObjectiveStates.Single(item => item.Defintion.ObjectiveId == ObjectiveId.TurnOffLights);
            var blood = system.ObjectiveStates.Single(item => item.Defintion.ObjectiveId == ObjectiveId.CleanBlood);
            Assert.That(system.IsObjectiveVisible(lights), Is.True);
            Assert.That(system.IsObjectiveVisible(blood), Is.True);
            system.SetPowerOutageActive(true);
            typeof(MissionSystem).GetMethod("SyncLightsOffProgress", BindingFlags.Instance|BindingFlags.NonPublic).Invoke(system,new object[]{7,5});
            Assert.That(system.IsObjectiveVisible(lights), Is.False);
            Assert.That(system.IsObjectiveVisible(blood), Is.False);
            Assert.That(lights.CurrentProgress, Is.EqualTo(2f), "A blackout must not count as switching lights off.");
            Assert.That(system.AreAllObjectivesCompleted, Is.False);
            system.SetPowerOutageActive(false);
            Assert.That(system.IsObjectiveVisible(lights), Is.True);
            Assert.That(system.IsObjectiveVisible(blood), Is.True);
            Assert.That(lights.CurrentProgress, Is.EqualTo(2f));
            Assert.That(lights.Defintion.displayMode, Is.EqualTo(ObjectiveDisplayMode.Count));
        }

        [Test]
        public void SwitchObjectiveCanBeReducedBeforeMissionCompletesAndClampsAtZero()
        {
            MissionSystem system = CreateMissionSystem();
            system.AcceptMission();

            MissionEvents.ReportProgress(ObjectiveId.TurnOffLights, 8f);
            MissionEvents.ReportProgress(ObjectiveId.TurnOffLights, -1f);
            Assert.That(system.ObjectiveStates[3].CurrentProgress, Is.EqualTo(7f));

            MissionEvents.ReportProgress(ObjectiveId.TurnOffLights, -20f);
            Assert.That(system.ObjectiveStates[3].CurrentProgress, Is.Zero);
        }

        [Test]
        public void NormalizedProgressCountsRequiredObjectivesOnlyAndWaitsForAcceptance()
        {
            MissionSystem system = CreateMissionSystem();

            Assert.That(system.NormalizedProgress, Is.Zero);
            Assert.That(system.AcceptMission(), Is.True);
            MissionEvents.ReportProgress(ObjectiveId.CollectCan, 1f);

            Assert.That(system.NormalizedProgress, Is.EqualTo(1f / 20f).Within(0.0001f));
            MissionEvents.ActivateObjective(ObjectiveId.CleanBlood);
            MissionEvents.ReportProgress(ObjectiveId.CleanBlood, 1f);
            Assert.That(system.NormalizedProgress, Is.EqualTo(1f / 20f).Within(0.0001f),
                "The optional blood task neither adds to nor dilutes shift progress.");
        }

        [Test]
        public void SampleSceneWiresDayOneMissionTasksAndSwitches()
        {
            const string scenePath = "Assets/Scenes/MainScene.unity";
            AssetDatabase.ImportAsset(
                scenePath,
                ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            Scene scene = EditorSceneManager.OpenPreviewScene(scenePath);
            try
            {
                MissionDefinitionSO definition = AssetDatabase.LoadAssetAtPath<MissionDefinitionSO>(
                    "Assets/_Project/Settings/Missions/MissionsDayOne.asset");
                Assert.That(definition, Is.Not.Null);
                Assert.That(definition.objectives.Count, Is.EqualTo(5));
                Assert.That(definition.objectives.Find(item => item.ObjectiveId == ObjectiveId.CleanBlood).HiddenUntilActivated, Is.True);
                Assert.That(definition.objectives.Find(item => item.ObjectiveId == ObjectiveId.CleanBlood).Optional, Is.True);
                Assert.That(definition.objectives.Find(item => item.ObjectiveId == ObjectiveId.CleanPuddle).TargetAmount, Is.EqualTo(1));
                Assert.That(definition.objectives.Find(item => item.ObjectiveId == ObjectiveId.SweepTrash).TargetAmount, Is.EqualTo(3));
                Assert.That(definition.objectives.Find(item => item.ObjectiveId == ObjectiveId.TurnOffLights).TargetAmount, Is.EqualTo(7));

                GameObject trashItems = FindObject(scene, "TrashItems");
                Assert.That(trashItems, Is.Not.Null);
                TaskInteractable[] sweepTasks = trashItems.GetComponentsInChildren<TaskInteractable>(true)
                    .Where(task => task.Objective == ObjectiveId.SweepTrash).ToArray();
                Assert.That(sweepTasks.Length, Is.GreaterThanOrEqualTo(3));
                foreach (TaskInteractable task in sweepTasks)
                {
                    Assert.That(task.GetComponent<WorldItemPickup>(), Is.Null, task.name);
                    Assert.That(new SerializedObject(task).FindProperty("requiredItem").objectReferenceValue,
                        Is.Not.Null, task.name);
                }

                SmillyChaseEncounter chase = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<SmillyChaseEncounter>(true))
                    .Single(item => item.UsesNightHunter);
                SerializedProperty switches = new SerializedObject(chase).FindProperty("requiredLights");
                // 5 corridor switches by the elevator, the North B classroom and the restroom.
                Assert.That(switches.arraySize, Is.EqualTo(7));
                int groups = 0;
                for (int i = 0; i < switches.arraySize; i++)
                {
                    var light = switches.GetArrayElementAtIndex(i).objectReferenceValue as LightSwitchInteract;
                    Assert.That(light, Is.Not.Null);
                    groups += light.ControlledGroupCount;
                }
                Assert.That(groups, Is.EqualTo(definition.objectives
                    .Find(item => item.ObjectiveId == ObjectiveId.TurnOffLights).TargetAmount));

                BleedingFloorStain stain = FindObject(scene, "FloorBloodStain").GetComponent<BleedingFloorStain>();
                Assert.That(stain, Is.Not.Null);
                Assert.That(stain.GetComponent<BoxCollider>().enabled, Is.False);
                TaskInteractable bloodTask = stain.GetComponent<TaskInteractable>();
                Assert.That(bloodTask, Is.Not.Null);
                SerializedObject serializedBlood = new(bloodTask);
                Assert.That(serializedBlood.FindProperty("objectiveId").intValue, Is.EqualTo((int)ObjectiveId.CleanBlood));
                Assert.That(serializedBlood.FindProperty("destroyOnComplete").boolValue, Is.False);
                Assert.That(serializedBlood.FindProperty("requiredItem").objectReferenceValue, Is.Not.Null);
                SerializedProperty completionCalls = serializedBlood.FindProperty("onCompleted")
                    .FindPropertyRelative("m_PersistentCalls")
                    .FindPropertyRelative("m_Calls");
                Assert.That(completionCalls.arraySize, Is.EqualTo(1));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [Test]
        public void SampleSceneArmsBleedingFromTheCompletedPuddleAndUsesItsX1007Surface()
        {
            const string scenePath = "Assets/Scenes/MainScene.unity";
            AssetDatabase.ImportAsset(
                scenePath,
                ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            Scene scene = EditorSceneManager.OpenPreviewScene(scenePath);
            try
            {
                AbnormalEventDirector director = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<AbnormalEventDirector>(true)).Single();
                Assert.That(director, Is.Not.Null);

                TaskInteractable puddle = FindObject(scene, "PuddleColor").GetComponent<TaskInteractable>();
                Assert.That(puddle, Is.Not.Null);
                SerializedProperty calls = new SerializedObject(puddle)
                    .FindProperty("onCompleted")
                    .FindPropertyRelative("m_PersistentCalls")
                    .FindPropertyRelative("m_Calls");
                Assert.That(calls.arraySize, Is.EqualTo(1));
                SerializedProperty listener = calls.GetArrayElementAtIndex(0);
                Assert.That(listener.FindPropertyRelative("m_Target").objectReferenceValue, Is.EqualTo(director));
                Assert.That(listener.FindPropertyRelative("m_MethodName").stringValue, Is.EqualTo("ArmObjectiveEncounter"));
                Assert.That(listener.FindPropertyRelative("m_Mode").intValue, Is.EqualTo(2), "The persistent callback must pass a UnityEngine.Object argument.");
                Assert.That(listener.FindPropertyRelative("m_Arguments").FindPropertyRelative("m_ObjectArgument").objectReferenceValue,
                    Is.EqualTo(puddle));

                SerializedObject serializedDirector = new(director);
                SerializedProperty profiles = serializedDirector.FindProperty("dayProfiles");
                SerializedProperty dayOne = profiles.GetArrayElementAtIndex(0);
                SerializedProperty encounters = dayOne.FindPropertyRelative("objectiveEncounters");
                Assert.That(encounters.arraySize, Is.EqualTo(1));
                SerializedProperty encounter = encounters.GetArrayElementAtIndex(0);
                Assert.That(encounter.FindPropertyRelative("objectiveId").intValue, Is.EqualTo((int)ObjectiveId.CleanPuddle));
                Assert.That(encounter.FindPropertyRelative("suppressIfObjectiveActivated").intValue, Is.EqualTo((int)ObjectiveId.CleanBlood));
                Assert.That(encounter.FindPropertyRelative("completedTask").objectReferenceValue, Is.EqualTo(puddle));
                AbnormalEvent bleedingEvent = FindObject(scene, "Bleeding-Event").GetComponent<AbnormalEvent>();
                Assert.That(encounter.FindPropertyRelative("abnormalEvent").objectReferenceValue, Is.EqualTo(bleedingEvent));
                Assert.That(encounter.FindPropertyRelative("placementRadius").floatValue, Is.Zero);
                Assert.That(encounter.FindPropertyRelative("retryInterval").floatValue, Is.EqualTo(1f));
                Assert.That(encounter.FindPropertyRelative("ignoreTimeAndStress").boolValue, Is.True);

                BleedingEventController controller = bleedingEvent.GetComponent<BleedingEventController>();
                SerializedObject serializedController = new(controller);
                SerializedProperty regions = serializedController.FindProperty("surfaceRegions");
                Assert.That(regions.arraySize, Is.EqualTo(1));
                SerializedProperty region = regions.GetArrayElementAtIndex(0);
                AbnormalArea area = FindObject(scene, "Area-X10.07").GetComponent<AbnormalArea>();
                Assert.That(region.FindPropertyRelative("area").objectReferenceValue, Is.EqualTo(area));
                Collider ceiling = region.FindPropertyRelative("ceilingCollider").objectReferenceValue as Collider;
                Collider floor = region.FindPropertyRelative("floorCollider").objectReferenceValue as Collider;
                Assert.That(ceiling, Is.Not.Null);
                Assert.That(floor, Is.Not.Null);

                Physics.SyncTransforms();
                Vector3 taskPosition = puddle.transform.position;
                Assert.That(area.Contains(taskPosition), Is.True, "The authored X10.07 area must contain the task before it is destroyed.");
                Assert.That(floor.Raycast(new Ray(taskPosition + Vector3.up * 50f, Vector3.down), out RaycastHit floorHit, 100f), Is.True);
                Assert.That(ceiling.Raycast(new Ray(taskPosition + Vector3.up * 100f, Vector3.down), out RaycastHit ceilingHit, 200f), Is.True,
                    "Raycasting down onto the authored downward-facing roof must work without enabling backface queries globally.");
                Assert.That(ceilingHit.point.y, Is.GreaterThan(floorHit.point.y));
                Assert.That(region.FindPropertyRelative("allowedBounds").boundsValue.Contains(floorHit.point), Is.True);
                Assert.That(area.Contains(floorHit.point), Is.True);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [UnityTest]
        public IEnumerator ClassroomStainsIncreaseAndLeaveStandingRoomOnEveryDay()
        {
            yield return new EnterPlayMode();
            SceneManager.LoadScene("Assets/Scenes/MainScene.unity", LoadSceneMode.Single);
            for (int frame = 0; frame < 3; frame++) yield return null;

            for (int day = 1; day <= 3; day++)
            {
                if (day > 1)
                {
                    PlayerDataManager.Instance.Data.run.currentDay = day;
                    SceneManager.LoadScene("Assets/Scenes/MainScene.unity", LoadSceneMode.Single);
                    for (int frame = 0; frame < 3; frame++) yield return null;
                }

                var area = FindObject(SceneManager.GetActiveScene(), "Area-X10.07").GetComponent<AbnormalArea>();
                var mission = Object.FindFirstObjectByType<MissionSystem>();
                TaskInteractable[] stains = FindWaterStains();
                Assert.That(stains.Length, Is.EqualTo(day + 2), $"Day {day}");
                Assert.That(PuddleTarget(mission), Is.EqualTo(stains.Length));
                foreach (TaskInteractable stain in stains)
                {
                    Vector3 point = stain.transform.position;
                    Assert.That(area.Contains(point + Vector3.up * 0.3f), Is.True);
                    Assert.That(Physics.Raycast(point + Vector3.up * 0.3f, Vector3.down, out RaycastHit floor,
                        0.4f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore), Is.True);
                    Assert.That(Physics.OverlapBox(point + Vector3.up * 0.92f, new Vector3(0.55f, 0.88f, 0.55f),
                        Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                        .All(collider => collider == floor.collider || collider is CharacterController ||
                                         collider.attachedRigidbody != null), Is.True, $"Obstructed stain at {point}");
                }
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator ExistingGameplayBleedingActivationPreventsDuplicatePuddleEncounter()
        {
            yield return new EnterPlayMode();
            SceneManager.LoadScene("Assets/Scenes/MainScene.unity", LoadSceneMode.Single);
            for (int frame = 0; frame < 3; frame++) yield return null;

            MissionSystem mission = Object.FindFirstObjectByType<MissionSystem>();
            AbnormalEventDirector director = Object.FindFirstObjectByType<AbnormalEventDirector>();
            TaskInteractable puddle = FindObject(SceneManager.GetActiveScene(), "PuddleColor").GetComponent<TaskInteractable>();
            AbnormalEvent bleeding = FindObject(SceneManager.GetActiveScene(), "Bleeding-Event").GetComponent<AbnormalEvent>();
            Assert.That(mission, Is.Not.Null);
            Assert.That(director, Is.Not.Null);
            Assert.That(puddle, Is.Not.Null);
            Assert.That(bleeding, Is.Not.Null);

            Assert.That(mission.AcceptMission(), Is.True);
            MissionEvents.ReportProgress(ObjectiveId.CleanPuddle, PuddleTarget(mission));
            FieldInfo activationCount = typeof(AbnormalEvent).GetField("_activationCount", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(activationCount, Is.Not.Null);
            activationCount.SetValue(bleeding, 1);

            director.ArmObjectiveEncounter(puddle);

            object rule = GetDayOneEncounterRule(director);
            Assert.That((bool)rule.GetType().GetField("armed", BindingFlags.Instance | BindingFlags.Public).GetValue(rule), Is.False);
            Assert.That((bool)rule.GetType().GetField("consumed", BindingFlags.Instance | BindingFlags.Public).GetValue(rule), Is.True);

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator AlreadyActivatedCleanBloodObjectivePreventsDuplicatePuddleEncounter()
        {
            yield return new EnterPlayMode();
            SceneManager.LoadScene("Assets/Scenes/MainScene.unity", LoadSceneMode.Single);
            for (int frame = 0; frame < 3; frame++) yield return null;

            MissionSystem mission = Object.FindFirstObjectByType<MissionSystem>();
            AbnormalEventDirector director = Object.FindFirstObjectByType<AbnormalEventDirector>();
            TaskInteractable puddle = FindObject(SceneManager.GetActiveScene(), "PuddleColor").GetComponent<TaskInteractable>();
            Assert.That(mission, Is.Not.Null);
            Assert.That(director, Is.Not.Null);
            Assert.That(puddle, Is.Not.Null);
            Assert.That(mission.AcceptMission(), Is.True);
            MissionEvents.ReportProgress(ObjectiveId.CleanPuddle, PuddleTarget(mission));
            MissionEvents.ActivateObjective(ObjectiveId.CleanBlood);

            director.ArmObjectiveEncounter(puddle);

            object rule = GetDayOneEncounterRule(director);
            Assert.That((bool)rule.GetType().GetField("armed", BindingFlags.Instance | BindingFlags.Public).GetValue(rule), Is.False);
            Assert.That((bool)rule.GetType().GetField("consumed", BindingFlags.Instance | BindingFlags.Public).GetValue(rule), Is.True);

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator PuddleBleedingStartsWhileClockStillOwnsTheRandomEventSlot()
        {
            yield return new EnterPlayMode();
            SceneManager.LoadScene("Assets/Scenes/MainScene.unity", LoadSceneMode.Single);
            for (int frame = 0; frame < 3; frame++) yield return null;

            MissionSystem mission = Object.FindFirstObjectByType<MissionSystem>();
            ShiftTimeManager time = Object.FindFirstObjectByType<ShiftTimeManager>();
            AbnormalEventDirector director = Object.FindFirstObjectByType<AbnormalEventDirector>();
            TaskInteractable[] stains = FindWaterStains();
            Assert.That(stains.Length, Is.EqualTo(3));
            TaskInteractable puddle = stains[0];
            AbnormalEvent clock = FindObject(SceneManager.GetActiveScene(), "ClockFalling-Event").GetComponent<AbnormalEvent>();
            AbnormalEvent bleeding = FindObject(SceneManager.GetActiveScene(), "Bleeding-Event").GetComponent<AbnormalEvent>();
            Assert.That(mission, Is.Not.Null);
            Assert.That(time, Is.Not.Null);
            Assert.That(director, Is.Not.Null);
            Assert.That(puddle, Is.Not.Null);
            Assert.That(clock, Is.Not.Null);
            Assert.That(bleeding, Is.Not.Null);

            var trash = FindObject(SceneManager.GetActiveScene(), "TrashItems");
            Assert.That(trash.activeInHierarchy, Is.False);
            Assert.That(puddle.gameObject.activeInHierarchy, Is.False);
            typeof(DayBootstrapper).GetMethod("EnterGameplay", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(Object.FindFirstObjectByType<DayBootstrapper>(), new object[] { false });
            Assert.That(mission.AcceptMission(), Is.True);
            time.TryStartShift();
            yield return null;
            Assert.That(trash.activeInHierarchy, Is.True);
            Assert.That(stains.All(stain => stain.gameObject.activeInHierarchy && stain.GetComponent<Collider>().isTrigger), Is.True);
            Assert.That(stains.Select(stain => stain.GetComponentInChildren<SpriteRenderer>().sprite).Distinct().Count(),
                Is.EqualTo(3));
            Assert.That(trash.GetComponentsInChildren<WorldItemPickup>().All(can =>
                !can.GetComponentsInChildren<MeshRenderer>().Any(renderer => renderer.name.Contains("Outline"))),
                Is.True, "Cleaning targets must not have a highlight.");
            Assert.That(PuddleTarget(mission), Is.EqualTo(stains.Length));
            MissionEvents.ReportProgress(ObjectiveId.CleanPuddle, PuddleTarget(mission));

            typeof(AbnormalEvent).GetField("_isActive", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.SetValue(clock, true);
            typeof(AbnormalEvent).GetField("_activeUntil", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.SetValue(clock, Time.time + 60f);
            typeof(AbnormalEventDirector).GetField("_activeEvent", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.SetValue(director, clock);

            AbnormalContext placementContext = director.CurrentContext.WithPlacement(
                puddle.transform.position,
                0f,
                0f,
                false,
                true);
            IAbnormalPreparedPresentation prepared = bleeding.GetComponent<IAbnormalPreparedPresentation>();
            Assert.That(prepared, Is.Not.Null);
            Assert.That(prepared.HasCandidates(placementContext), Is.True,
                $"Bleeding must find a surface region for the puddle at {puddle.transform.position}.");
            Assert.That(prepared.TryPrepare(placementContext, new System.Random(1234)), Is.True,
                "Bleeding must resolve floor and ceiling surfaces at the puddle point.");
            prepared.ClearPreparedState();
            var completion = (System.Action<TaskInteractable>)typeof(TaskInteractable)
                .GetField("_completion", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(puddle);
            Assert.That(completion, Is.Not.Null);
            completion(puddle);
            object rule = GetDayOneEncounterRule(director);
            Assert.That((bool)rule.GetType().GetField("armed").GetValue(rule), Is.True);
            rule.GetType().GetField("retryAt").SetValue(rule, Time.time);

            for (int frame = 0; frame < 10 && !bleeding.IsActive; frame++) yield return null;

            Assert.That(clock.IsActive, Is.True, "The existing Clock event should keep its own lifecycle slot.");
            Assert.That(bleeding.IsActive, Is.True, "Puddle Bleeding must not wait for Clock to reset.");
            FieldInfo objectiveSlot = typeof(AbnormalEventDirector).GetField(
                "_activeObjectiveEncounterEvent",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(objectiveSlot?.GetValue(director), Is.EqualTo(bleeding));

            yield return new ExitPlayMode();
        }

        private static float PuddleTarget(MissionSystem mission) => mission.ObjectiveStates
            .Single(state => state.Defintion.ObjectiveId == ObjectiveId.CleanPuddle).Defintion.TargetAmount;

        private static TaskInteractable[] FindWaterStains() => Object.FindObjectsByType<TaskInteractable>(
            FindObjectsInactive.Include, FindObjectsSortMode.None).Where(task =>
            task.Objective == ObjectiveId.CleanPuddle && task.GetComponentInChildren<SpriteRenderer>(true) != null).ToArray();

        [Test]
        public void DayOneLightsDefinitionRequiresMainCleanupOnly()
        {
            MissionDefinitionSO definition = AssetDatabase.LoadAssetAtPath<MissionDefinitionSO>(
                "Assets/_Project/Settings/Missions/MissionsDayOne.asset");
            Assert.That(definition, Is.Not.Null);
            Assert.That(definition.objectives.Find(item => item.ObjectiveId == ObjectiveId.TurnOffLights).ShowAfterObjectivesCompleted,
                Is.EquivalentTo(new[] { ObjectiveId.CollectCan, ObjectiveId.CleanPuddle, ObjectiveId.SweepTrash }));
            Assert.That(definition.objectives.Find(item => item.ObjectiveId == ObjectiveId.CleanBlood).Optional, Is.True);
        }

        [Test]
        public void LightsAppearAfterMainCleanupWithoutWaitingForOptionalBlood()
        {
            MissionSystem system = CreateMissionSystem();
            MissionObjectiveState lights = system.ObjectiveStates[3];
            // Even an authored dependency on the optional blood task must not lock the lights away.
            lights.Defintion.ShowAfterObjectivesCompleted = new[]
                { ObjectiveId.CollectCan, ObjectiveId.CleanPuddle, ObjectiveId.SweepTrash, ObjectiveId.CleanBlood };
            system.AcceptMission();
            MissionEvents.ReportProgress(ObjectiveId.TurnOffLights, 2f);
            Assert.That(system.IsObjectiveVisible(lights), Is.False);
            MissionEvents.ReportProgress(ObjectiveId.CollectCan, 3f);
            MissionEvents.ReportProgress(ObjectiveId.CleanPuddle, 1f);
            Assert.That(system.IsObjectiveVisible(lights), Is.False);
            bool refreshedAfterCleanup = false;
            system.OnObjectiveUpdated += state =>
            {
                if (state == lights && system.IsObjectiveVisible(lights)) refreshedAfterCleanup = true;
            };
            MissionEvents.ReportProgress(ObjectiveId.SweepTrash, 8f);
            Assert.That(system.IsObjectiveVisible(lights), Is.True, "No blood event happened, the lights still appear.");
            Assert.That(refreshedAfterCleanup, Is.True);
            Assert.That(lights.CurrentProgress, Is.EqualTo(2f));

            MissionEvents.ActivateObjective(ObjectiveId.CleanBlood);
            Assert.That(system.IsObjectiveVisible(lights), Is.True, "A blood event mid-sweep does not hide the lights.");

            GameplayMissionSaveData snapshot = new GameplayMissionSaveData();
            system.CaptureSaveData(snapshot);
            MissionEvents.ReportProgress(ObjectiveId.TurnOffLights, 1f);
            Assert.That(system.RestoreSaveData(snapshot), Is.True);
            Assert.That(system.IsObjectiveVisible(lights), Is.True);
            Assert.That(lights.CurrentProgress, Is.EqualTo(2f));
            snapshot.objectives.Find(item => item.objectiveId == (int)ObjectiveId.SweepTrash).progress = 0f;
            Assert.That(system.RestoreSaveData(snapshot), Is.True);
            Assert.That(system.IsObjectiveVisible(lights), Is.False);
        }

        [TestCase("Assets/Scenes/MainScene.unity", 18)]
        [TestCase("Assets/Scenes/Prototypes/SampleScene.unity", 11)]
        public void DailyCanSelectionUsesSceneTrashPickups(string scenePath, int expectedCans)
        {
            Scene scene = EditorSceneManager.OpenPreviewScene(scenePath);
            try
            {
                MissionSystem system = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<MissionSystem>(true)).Single();
                InvokeLifecycle(system, "Awake");
                GameObject trashItems = FindObject(scene, "TrashItems");
                Assert.That(trashItems, Is.Not.Null);
                WorldItemPickup[] cans = trashItems.GetComponentsInChildren<WorldItemPickup>(true);
                Assert.That(cans.Length, Is.EqualTo(expectedCans));
                Assert.That(cans.All(pickup => pickup.IsSodaCan), Is.True);
                Assert.That(cans.All(pickup => pickup.GetComponent<Collider>()?.enabled == true &&
                    !string.IsNullOrEmpty(pickup.InteractionPrompt)), Is.True);
                if (scenePath == "Assets/Scenes/MainScene.unity")
                    Assert.That(trashItems.GetComponentsInChildren<TaskInteractable>(true)
                        .Count(task => task.Objective == ObjectiveId.SweepTrash), Is.EqualTo(3));
                WorldItemPickup[] otherPickups = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<WorldItemPickup>(true))
                    .Where(pickup => !pickup.transform.IsChildOf(trashItems.transform)).ToArray();
                Assert.That(otherPickups.Any(pickup => pickup.ItemData != null &&
                    pickup.ItemData.ItemId == "colacan" && !pickup.IsSodaCan), Is.True);

                MissionObjectiveState objective = system.ObjectiveStates.Single(
                    state => state.Defintion.ObjectiveId == ObjectiveId.CollectCan);
                DailyCanTaskSetup.Configure(1, system);
                bool[] dayOneSelection = cans.Select(pickup => pickup.PersistenceRoot.activeSelf).ToArray();
                Assert.That(objective.Defintion.TargetAmount, Is.EqualTo(dayOneSelection.Count(active => active)));

                Assert.That(dayOneSelection.Count(active => active), Is.EqualTo(3));
                int fullPoolDay = expectedCans - 1;
                for (int day = 2; day <= fullPoolDay + 2; day++)
                {
                    DailyCanTaskSetup.Configure(day, system);
                    int activeCount = cans.Count(pickup => pickup.PersistenceRoot.activeSelf);
                    Assert.That(objective.Defintion.TargetAmount, Is.EqualTo(activeCount));
                    Assert.That(activeCount, Is.InRange(Mathf.Min(day + 1, expectedCans),
                        Mathf.Min(day + 5, expectedCans)));
                    StringAssert.Contains(activeCount.ToString(), objective.Defintion.LocalizedDescription);
                }

                DailyCanTaskSetup.Configure(1, system, DailyCanTaskSetup.CanSchedule.PreviousExpanded);
                Assert.That(objective.Defintion.TargetAmount,
                    Is.EqualTo(new System.Random(expectedCans * 104729).Next(3, expectedCans + 1)));

                DailyCanTaskSetup.Configure(1, system);
                Assert.That(cans.Select(pickup => pickup.PersistenceRoot.activeSelf), Is.EqualTo(dayOneSelection));

                DailyCanTaskSetup.Configure(1, system, DailyCanTaskSetup.CanSchedule.Legacy);
                Assert.That(cans.Count(pickup => !pickup.IsExpandedCanPoolPosition), Is.EqualTo(11));
                Assert.That(cans.Any(pickup => pickup.IsExpandedCanPoolPosition && pickup.PersistenceRoot.activeSelf), Is.False);
                Assert.That(objective.Defintion.TargetAmount, Is.EqualTo(new System.Random(7919 + 11 * 104729).Next(3, 12)));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [Test]
        public void DailyCanDeskPositionsAreSupportedAndRepeatForTheSameDayAndSeed()
        {
            Scene scene = EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
            MissionSystem system = CreateMissionSystem();
            var trash = FindObject(scene, "TrashItems");
            var cans = trash.GetComponentsInChildren<WorldItemPickup>(true).Where(item => item.IsSodaCan).ToArray();
            var original = cans.ToDictionary(item => item.PersistentId, item => item.PersistenceRoot.transform.position);
            DailyCanTaskSetup.Configure(40, system, runSeed: 12345);
            var placed = cans.ToDictionary(item => item.PersistentId, item => item.PersistenceRoot.transform.position);
            var elevated = cans.Where(item => placed[item.PersistentId].y > original[item.PersistentId].y + .5f).ToArray();
            Assert.That(elevated.Length, Is.GreaterThan(0), "Some selected cans should use the desks.");
            Assert.That(elevated.Length, Is.LessThan(cans.Length), "Keep floor litter as well as desk litter.");
            foreach (var pickup in elevated)
            {
                Bounds bounds = pickup.GetComponentInChildren<Renderer>().bounds;
                Vector3 bottom = new(bounds.center.x, bounds.min.y, bounds.center.z);
                var supports = Physics.RaycastAll(bottom + Vector3.up * .03f, Vector3.down, .09f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    .Where(hit => hit.collider.name.Contains("Desk", System.StringComparison.OrdinalIgnoreCase) ||
                                  hit.collider.name.Contains("Table", System.StringComparison.OrdinalIgnoreCase)).ToArray();
                Assert.That(supports.Length, Is.GreaterThan(0), pickup.name + " must rest directly on furniture.");
                Assert.That(supports.Any(hit => hit.point.y >= hit.collider.bounds.max.y - .2f), Is.True,
                    pickup.name + " must be on the desktop, not the lower bench underneath it.");
            }
            DailyCanTaskSetup.Configure(1, system, runSeed: 98765);
            DailyCanTaskSetup.Configure(40, system, runSeed: 12345);
            foreach (var pickup in cans)
                Assert.That(Vector3.Distance(pickup.PersistenceRoot.transform.position, placed[pickup.PersistentId]), Is.LessThan(.001f),
                    "Reconfiguring or resuming must reproduce both the can selection and its surface position.");
            DailyCanTaskSetup.Configure(1, system, DailyCanTaskSetup.CanSchedule.Legacy);
            foreach (var pickup in cans)
                Assert.That(Vector3.Distance(pickup.PersistenceRoot.transform.position, original[pickup.PersistentId]), Is.LessThan(.001f),
                    "Legacy layouts keep their authored floor positions.");
        }

        private MissionSystem CreateMissionSystem()
        {
            MissionDefinitionSO definition = ScriptableObject.CreateInstance<MissionDefinitionSO>();
            _owned.Add(definition);
            definition.objectives = new List<MissionObjectiveDefinition>
            {
                Objective(ObjectiveId.CollectCan, 3),
                Objective(ObjectiveId.CleanPuddle, 1),
                Objective(ObjectiveId.SweepTrash, 8),
                Objective(ObjectiveId.TurnOffLights, 8),
                Objective(ObjectiveId.CleanBlood, 1, hidden: true, optional: true)
            };

            GameObject host = new("MissionSystemTest");
            host.SetActive(false);
            _owned.Add(host);
            MissionSystem system = host.AddComponent<MissionSystem>();
            FieldInfo field = typeof(MissionSystem).GetField("missionOnDayOne", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null);
            field.SetValue(system, definition);
            InvokeLifecycle(system, "Awake");
            InvokeLifecycle(system, "OnEnable");
            _enabledMissionSystems.Add(system);
            return system;
        }

        private static object GetDayOneEncounterRule(AbnormalEventDirector director)
        {
            FieldInfo profilesField = typeof(AbnormalEventDirector).GetField("dayProfiles", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(profilesField, Is.Not.Null);
            IList profiles = (IList)profilesField.GetValue(director);
            object profile = profiles[0];
            FieldInfo encountersField = profile.GetType().GetField("objectiveEncounters", BindingFlags.Instance | BindingFlags.Public);
            Assert.That(encountersField, Is.Not.Null);
            IList encounters = (IList)encountersField.GetValue(profile);
            return encounters[0];
        }

        private static void InvokeLifecycle(MissionSystem system, string methodName)
        {
            MethodInfo method = typeof(MissionSystem).GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, $"Missing MissionSystem lifecycle method {methodName}");
            method.Invoke(system, null);
        }

        private static MissionObjectiveDefinition Objective(ObjectiveId id, int amount, bool hidden = false, bool optional = false)
        {
            return new MissionObjectiveDefinition
            {
                ObjectiveId = id,
                Description = id.ToString(),
                TargetAmount = amount,
                HiddenUntilActivated = hidden,
                Optional = optional
            };
        }

        private static GameObject FindObject(Scene scene, string objectName)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
                {
                    if (transform.name == objectName) return transform.gameObject;
                }
            }

            return null;
        }
    }
}
