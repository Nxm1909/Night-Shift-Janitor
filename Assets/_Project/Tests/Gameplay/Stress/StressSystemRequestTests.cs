using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class StressSystemRequestTests
    {
        private readonly List<Object> _owned = new();
        private int _notificationCount;

        [TearDown]
        public void TearDown()
        {
            for (int i = _owned.Count - 1; i >= 0; i--)
            {
                if (_owned[i] != null)
                {
                    Object.DestroyImmediate(_owned[i]);
                }
            }

            _owned.Clear();
        }

        [UnityTest]
        public IEnumerator ApplyEventReportsAppliedThenCooldown()
        {
            yield return new EnterPlayMode();

            StressCooldownGroup cooldown = CreateCooldown(30f);
            StressEventDefinition definition = CreateDefinition(5, cooldown);
            StressSystem system = CreateSystem();
            yield return null;
            Assert.That(system.IsReady, Is.True);

            StressApplyResult applied = system.ApplyEvent(definition, system);
            StressApplyResult blocked = system.ApplyEvent(definition, system);

            Assert.That(applied.Status, Is.EqualTo(StressApplyStatus.Applied));
            Assert.That(applied.AppliedDelta, Is.EqualTo(5));
            Assert.That(blocked.Status, Is.EqualTo(StressApplyStatus.CooldownActive));
            Assert.That(blocked.CooldownRemaining, Is.GreaterThan(0f));
            Assert.That(system.CurrentStress, Is.EqualTo(5));

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator ApplyEventReportsNoChangeAtClampWithoutNotification()
        {
            yield return new EnterPlayMode();

            StressEventDefinition definition = CreateDefinition(5, null);
            StressSystem system = CreateSystem();
            yield return null;
            Assert.That(system.IsReady, Is.True);
            _notificationCount = 0;
            system.StressChanged += CountStressChange;

            system.SetStress(100, system);
            _notificationCount = 0;
            StressApplyResult result = system.ApplyEvent(definition, system);

            Assert.That(result.Status, Is.EqualTo(StressApplyStatus.NoChange));
            Assert.That(result.AppliedDelta, Is.Zero);
            Assert.That(_notificationCount, Is.Zero);

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator ForcedStressLandsThroughAnotherEncountersLock()
        {
            yield return new EnterPlayMode();

            StressSystem system = CreateSystem();
            yield return null;
            Assert.That(system.IsReady, Is.True);
            var chaseLock = new GameObject("The Thing chase lock");
            _owned.Add(chaseLock);
            system.LockIncreases(chaseLock);

            // The Snatcher's bite while The Thing chases: a plain SetStress is refused, the kill must still land.
            Assert.That(system.SetStress(system.MaximumStress, system), Is.False);
            Assert.That(system.ForceStress(system.MaximumStress, system), Is.True);
            Assert.That(system.CurrentLevel, Is.EqualTo(StressLevel.Fainted));
            Assert.That(system.AreIncreasesLocked, Is.True, "The other encounter's lock is kept.");

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator InvalidAndDisabledRequestsAreExplicit()
        {
            yield return new EnterPlayMode();

            StressSystem system = CreateSystem();
            yield return null;
            Assert.That(system.IsReady, Is.True);
            StressEventDefinition invalid = CreateDefinition(0, null);

            Assert.That(system.ApplyEvent(invalid).Status, Is.EqualTo(StressApplyStatus.InvalidDefinition));

            system.enabled = false;
            Assert.That(system.ApplyEvent(CreateDefinition(1, null)).Status, Is.EqualTo(StressApplyStatus.Disabled));

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator CooldownsAreOwnedByEachSystemInstance()
        {
            yield return new EnterPlayMode();

            StressCooldownGroup cooldown = CreateCooldown(30f);
            StressEventDefinition definition = CreateDefinition(5, cooldown);
            StressSystem first = CreateSystem();
            StressSystem second = CreateSystem();
            yield return null;
            Assert.That(first.IsReady, Is.True);
            Assert.That(second.IsReady, Is.True);

            Assert.That(first.ApplyEvent(definition).Status, Is.EqualTo(StressApplyStatus.Applied));
            Assert.That(second.ApplyEvent(definition).Status, Is.EqualTo(StressApplyStatus.Applied));

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator ResetCooldownRemovesOnlyRequestedGroup()
        {
            yield return new EnterPlayMode();

            StressCooldownGroup firstCooldown = CreateCooldown(30f);
            StressCooldownGroup secondCooldown = CreateCooldown(30f);
            StressSystem system = CreateSystem();
            StressEventDefinition firstDefinition = CreateDefinition(1, firstCooldown);
            StressEventDefinition secondDefinition = CreateDefinition(1, secondCooldown);
            yield return null;

            Assert.That(system.ApplyEvent(firstDefinition).Status, Is.EqualTo(StressApplyStatus.Applied));
            Assert.That(system.ApplyEvent(secondDefinition).Status, Is.EqualTo(StressApplyStatus.Applied));
            Assert.That(system.GetCooldownRemaining(firstCooldown), Is.GreaterThan(0f));
            Assert.That(system.GetCooldownRemaining(secondCooldown), Is.GreaterThan(0f));

            system.ResetCooldown(firstCooldown);

            Assert.That(system.GetCooldownRemaining(firstCooldown), Is.Zero);
            Assert.That(system.GetCooldownRemaining(secondCooldown), Is.GreaterThan(0f));

            yield return new ExitPlayMode();
        }

        private StressSystem CreateSystem()
        {
            StressSettings settings = ScriptableObject.CreateInstance<StressSettings>();
            _owned.Add(settings);

            var gameObject = new GameObject("StressSystemTest");
            _owned.Add(gameObject);
            gameObject.SetActive(false);
            StressSystem system = gameObject.AddComponent<StressSystem>();

            var serializedSystem = new SerializedObject(system);
            serializedSystem.FindProperty("settings").objectReferenceValue = settings;
            serializedSystem.ApplyModifiedPropertiesWithoutUndo();

            gameObject.SetActive(true);
            return system;
        }

        private StressEventDefinition CreateDefinition(int delta, StressCooldownGroup cooldown)
        {
            var definition = ScriptableObject.CreateInstance<StressEventDefinition>();
            _owned.Add(definition);

            var serializedDefinition = new SerializedObject(definition);
            serializedDefinition.FindProperty("stressDelta").intValue = delta;
            serializedDefinition.FindProperty("cooldownGroup").objectReferenceValue = cooldown;
            serializedDefinition.ApplyModifiedPropertiesWithoutUndo();
            return definition;
        }

        private void CountStressChange(StressChange _)
        {
            _notificationCount++;
        }

        private StressCooldownGroup CreateCooldown(float seconds)
        {
            var cooldown = ScriptableObject.CreateInstance<StressCooldownGroup>();
            _owned.Add(cooldown);

            var serializedCooldown = new SerializedObject(cooldown);
            serializedCooldown.FindProperty("cooldownSeconds").floatValue = seconds;
            serializedCooldown.ApplyModifiedPropertiesWithoutUndo();
            return cooldown;
        }
    }
}
