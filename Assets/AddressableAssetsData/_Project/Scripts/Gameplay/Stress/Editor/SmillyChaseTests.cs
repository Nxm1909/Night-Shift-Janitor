using System.Collections.Generic;
using System.Reflection;
using NightShiftJanitor.Gameplay;
using NUnit.Framework;
using UnityEngine;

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

        [Test]
        public void ObjectivesMustBeCompleteExceptLightsAndIgnoreUnactivatedOptionalTask()
        {
            var work = new MissionObjectiveState(new MissionObjectiveDefinition { ObjectiveId = ObjectiveId.CollectCan, TargetAmount = 3 });
            var lights = new MissionObjectiveState(new MissionObjectiveDefinition { ObjectiveId = ObjectiveId.TurnOffLights, TargetAmount = 2 });
            var optional = new MissionObjectiveState(new MissionObjectiveDefinition { ObjectiveId = ObjectiveId.CleanBlood, TargetAmount = 1, HiddenUntilActivated = true });
            var objectives = new List<MissionObjectiveState> { work, lights, optional };
            Assert.That(SmillyChaseEncounter.OnlyLightsRemain(objectives), Is.False);
            work.AddProgress(3);
            Assert.That(SmillyChaseEncounter.OnlyLightsRemain(objectives), Is.True);
            optional.Activate();
            Assert.That(SmillyChaseEncounter.OnlyLightsRemain(objectives), Is.False);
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

        private static void Set(object target, string field, object value) => target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);
        private static void Invoke(object target, string method) => target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(target, null);
    }
}
