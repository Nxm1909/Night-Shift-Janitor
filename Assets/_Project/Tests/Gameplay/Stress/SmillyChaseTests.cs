using System;
using System.Collections.Generic;
using System.Reflection;
using NightShiftJanitor.Gameplay;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class SmillyChaseTests
    {
        private GameObject root;
        private StressSettings settings;
        private StressSystem stress;
        private SmillyChaseEncounter chase;
        [SetUp]
        public void SetUp()
        {
            root = new GameObject("Chase test");
            root.SetActive(false);
            settings = ScriptableObject.CreateInstance<StressSettings>();
            stress = root.AddComponent<StressSystem>();
            Set(stress, "settings", settings);
            Invoke(stress, "Awake");
            chase = root.AddComponent<SmillyChaseEncounter>();
            Set(chase, "stress", stress);
            root.SetActive(true);
        }
        [TearDown]
        public void TearDown() { Object.DestroyImmediate(root); Object.DestroyImmediate(settings); }

        [TestCase(0, 0.099f, true)]
        [TestCase(0, 0.100f, false)]
        [TestCase(2, 0.8f, false)]
        [TestCase(3, 0.8f, true)]
        public void DoorsJamRandomlyOrAfterThreeSuccessfulHides(int successfulHides, float roll, bool expected)
        {
            var method = typeof(SmillyChaseEncounter).GetMethod("ShouldJamHuntEntrance",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.That(method.Invoke(null, new object[] { successfulHides, roll }), Is.EqualTo(expected));
        }

        [Test]
        public void RevealRoutesAvoidTheHuntersApproachButAllowSidewaysEscapes()
        {
            var method = typeof(SmillyChaseEncounter).GetMethod("RevealRouteCrossesApproach",
                BindingFlags.NonPublic | BindingFlags.Static);
            Vector3 start = Vector3.zero;
            var approach = new[] { Vector3.forward * 15f, Vector3.forward * 7f, start };
            Assert.That(Crosses(start, Vector3.forward * 3f), Is.True);
            Assert.That(Crosses(start, Vector3.right * 5f), Is.False);
            Assert.That(Crosses(start, Vector3.back * 5f), Is.False);
            Assert.That(Crosses(start, new Vector3(-4f, 0f, 7f), new Vector3(4f, 0f, 7f)), Is.True);

            bool Crosses(params Vector3[] route) => (bool)method.Invoke(null, new object[] { route, approach, start });
        }

        [Test]
        public void ObjectivesMustBeCompleteExceptLightsAndIgnoreOptionalTask()
        {
            var work = new MissionObjectiveState(new MissionObjectiveDefinition { ObjectiveId = ObjectiveId.CollectCan, TargetAmount = 3 });
            var lights = new MissionObjectiveState(new MissionObjectiveDefinition { ObjectiveId = ObjectiveId.TurnOffLights, TargetAmount = 2 });
            var optional = new MissionObjectiveState(new MissionObjectiveDefinition
                { ObjectiveId = ObjectiveId.CleanBlood, TargetAmount = 1, HiddenUntilActivated = true, Optional = true });
            var objectives = new List<MissionObjectiveState> { work, lights, optional };
            Assert.That(SmillyChaseEncounter.OnlyLightsRemain(objectives), Is.False);
            work.AddProgress(3);
            Assert.That(SmillyChaseEncounter.OnlyLightsRemain(objectives), Is.True);
            optional.Activate();
            Assert.That(SmillyChaseEncounter.OnlyLightsRemain(objectives), Is.True, "Uncleaned blood is a side task.");
            optional.AddProgress(1);
            lights.AddProgress(2);
            Assert.That(SmillyChaseEncounter.OnlyLightsRemain(objectives), Is.False);
        }

        [Test]
        public void StressLockBlocksDirectAndEventIncreasesButAllowsDecreaseAndDeathAfterRelease()
        {
            stress.SetStress(81);
            stress.LockIncreases(chase);
            Assert.That(stress.SetStress(100), Is.False);
            var definition = ScriptableObject.CreateInstance<StressEventDefinition>();
            try
            {
                Set(definition, "stressDelta", 10);
                Assert.That(stress.ApplyEvent(definition).Status, Is.EqualTo(StressApplyStatus.NoChange));
                Assert.That(stress.CurrentStress, Is.EqualTo(81));
                Assert.That(stress.SetStress(76), Is.True);
                stress.UnlockIncreases(chase);
                int deaths = 0;
                stress.Fainted += _ => deaths++;
                stress.SetStress(100);
                Assert.That(deaths, Is.EqualTo(1));
            }
            finally { Object.DestroyImmediate(definition); }
        }

        [Test]
        public void DescendingElevatorBlocksUntilEveryRequiredLightIsOffThenEscapeClearsLock()
        {
            var first = root.AddComponent<LightSwitchInteract>();
            var secondObject = new GameObject("Second switch");
            secondObject.transform.SetParent(root.transform);
            var second = secondObject.AddComponent<LightSwitchInteract>();
            Set(first, "_lightsOn", true);
            Set(second, "_lightsOn", false);
            Set(chase, "requiredLights", new[] { first, second });
            Set(chase, "_phase", SmillyChaseEncounter.ChasePhase.Chasing);
            stress.LockIncreases(chase);
            Assert.That(chase.TryAllowElevatorTravel(), Is.False);
            chase.NotifyEscaped();
            Assert.That(chase.IsActive, Is.True);
            Set(first, "_lightsOn", false);
            Assert.That(chase.TryAllowElevatorTravel(), Is.True);
            chase.NotifyEscaped();
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Escaped));
            Assert.That(stress.AreIncreasesLocked, Is.False);
        }

        [Test]
        public void ResetReleasesStressLockAndReturnsIdle()
        {
            Set(chase, "_phase", SmillyChaseEncounter.ChasePhase.Chasing);
            stress.LockIncreases(chase);
            chase.ResetEncounter();
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Idle));
            Assert.That(stress.AreIncreasesLocked, Is.False);
        }

        [Test]
        public void AuthoredNavigationAssetHasFilenameAsObjectName()
        {
            const string path = "Assets/_Project/Settings/Stress/SmillyChaseNavigation.asset";
            var data = UnityEditor.AssetDatabase.LoadAssetAtPath<UnityEngine.AI.NavMeshData>(path);
            Assert.That(data, Is.Not.Null);
            Assert.That(data.name, Is.EqualTo(System.IO.Path.GetFileNameWithoutExtension(path)));
        }

        [Test]
        public void ExternalEncounterReservationAllowsOnlyItsOwnerAndBlocksSaving()
        {
            var directorObject = new GameObject("Director reservation test");
            directorObject.SetActive(false);
            try
            {
                AbnormalEventDirector director = directorObject.AddComponent<AbnormalEventDirector>();
                Assert.That(director.TryReserveExternalEncounter(chase), Is.True);
                Assert.That(director.TryReserveExternalEncounter(stress), Is.False);
                Assert.That(director.IsStableForSaveForDay(1), Is.False);
                director.ReleaseExternalEncounter(stress);
                Assert.That(director.IsStableForSaveForDay(1), Is.False);
                director.ReleaseExternalEncounter(chase);
                Assert.That(director.IsStableForSaveForDay(1), Is.True);
            }
            finally { Object.DestroyImmediate(directorObject); }
        }

        [Test]
        public void ExternalEncounterCanPauseAnArmedButNotStartedObjectiveEncounter()
        {
            var directorObject = new GameObject("Pending objective reservation test");
            directorObject.SetActive(false);
            try
            {
                AbnormalEventDirector director = directorObject.AddComponent<AbnormalEventDirector>();
                AddArmedObjectiveEncounter(director);

                Assert.That(director.TryReserveExternalEncounter(chase), Is.True);
                Assert.That(director.IsStableForSaveForDay(1), Is.False);
                director.ReleaseExternalEncounter(chase);

                var activeEventObject = new GameObject("Active Director event");
                activeEventObject.SetActive(false);
                try
                {
                    AbnormalEvent activeEvent = activeEventObject.AddComponent<AbnormalEvent>();
                    typeof(AbnormalEventDirector).GetField("_activeEvent", BindingFlags.Instance | BindingFlags.NonPublic)
                        .SetValue(director, activeEvent);
                    Assert.That(director.TryReserveExternalEncounter(chase), Is.False,
                        "An actual Director event remains an exclusive conflict.");
                }
                finally { Object.DestroyImmediate(activeEventObject); }
            }
            finally { Object.DestroyImmediate(directorObject); }
        }

        [TestCase(SmillyChaseEncounter.ChasePhase.Introduction)]
        [TestCase(SmillyChaseEncounter.ChasePhase.BlackFlash)]
        [TestCase(SmillyChaseEncounter.ChasePhase.Chasing)]
        public void ToggleOffHidesChaserAndReleasesEncounter(SmillyChaseEncounter.ChasePhase phase)
        {
            var actor = new GameObject("Cloud chaser");
            actor.transform.SetParent(root.transform);
            actor.SetActive(false);
            var agent = actor.AddComponent<UnityEngine.AI.NavMeshAgent>();
            agent.enabled = false;
            actor.SetActive(true);
            var viewObject = new GameObject("Cloud chase cameras");
            viewObject.transform.SetParent(root.transform);
            var playerView = viewObject.AddComponent<Camera>();
            var introObject = new GameObject("Cloud introduction camera");
            introObject.transform.SetParent(root.transform);
            var introView = introObject.AddComponent<Camera>();
            var directorObject = new GameObject("Cloud chase director");
            directorObject.transform.SetParent(root.transform);
            directorObject.SetActive(false);
            var director = directorObject.AddComponent<AbnormalEventDirector>();
            Set(chase, "chaser", actor);
            Set(chase, "agent", agent);
            Set(chase, "playerCamera", playerView);
            Set(chase, "introductionCamera", introView);
            Set(chase, "_cameraWasEnabled", true);
            Set(chase, "abnormalDirector", director);
            Set(chase, "_phase", phase);
            stress.LockIncreases(chase);
            Assert.That(director.TryReserveExternalEncounter(chase), Is.True);
            Assert.That(chase.SetCloudChaseActive(true), Is.True, "Duplicate ON must not restart an active chase.");
            Assert.That(chase.Phase, Is.EqualTo(phase));
            Assert.That(chase.SetCloudChaseActive(false), Is.True);
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Idle));
            Assert.That(actor.activeSelf, Is.False);
            Assert.That(agent.enabled, Is.False);
            Assert.That(stress.AreIncreasesLocked, Is.False);
            Assert.That(director.IsStableForSaveForDay(1), Is.True);
            if (phase != SmillyChaseEncounter.ChasePhase.Chasing)
            {
                Assert.That(playerView.enabled, Is.True);
                Assert.That(introView.enabled, Is.False);
            }
            Assert.That(chase.SetCloudChaseActive(false), Is.True);
        }

        private static void AddArmedObjectiveEncounter(AbnormalEventDirector director)
        {
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            Type directorType = typeof(AbnormalEventDirector);
            Type profileType = directorType.GetNestedType("AbnormalDayProfile", BindingFlags.NonPublic);
            Type ruleType = directorType.GetNestedType("ObjectiveEncounterRule", BindingFlags.NonPublic);
            object profile = System.Activator.CreateInstance(profileType, true);
            object rule = System.Activator.CreateInstance(ruleType, true);
            ruleType.GetField("armed").SetValue(rule, true);
            ((System.Collections.IList)profileType.GetField("objectiveEncounters").GetValue(profile)).Add(rule);
            ((System.Collections.IList)directorType.GetField("dayProfiles", privateInstance).GetValue(director)).Add(profile);
        }

        private static void Set(object target, string field, object value) => target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);
        private static void Invoke(object target, string method) => target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(target, null);
    }
}
