using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class StressSystemRequestTests
    {
        private readonly List<Object> _owned = new();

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

        [Test]
        public void ApplyEventReportsAppliedThenCooldown()
        {
            StressCooldownGroup cooldown = CreateCooldown(30f);
            StressEventDefinition definition = CreateDefinition(5, cooldown);
            StressSystem system = CreateSystem();

            StressApplyResult applied = system.ApplyEvent(definition, system);
            StressApplyResult blocked = system.ApplyEvent(definition, system);

            Assert.That(applied.Status, Is.EqualTo(StressApplyStatus.Applied));
            Assert.That(applied.AppliedDelta, Is.EqualTo(5));
            Assert.That(blocked.Status, Is.EqualTo(StressApplyStatus.CooldownActive));
            Assert.That(blocked.CooldownRemaining, Is.GreaterThan(0f));
            Assert.That(system.CurrentStress, Is.EqualTo(5));
        }

        [Test]
        public void ApplyEventReportsNoChangeAtClampWithoutNotification()
        {
            StressEventDefinition definition = CreateDefinition(5, null);
            StressSystem system = CreateSystem();
            int notificationCount = 0;
            system.StressChanged += _ => notificationCount++;

            system.SetStress(100, system);
            notificationCount = 0;
            StressApplyResult result = system.ApplyEvent(definition, system);

            Assert.That(result.Status, Is.EqualTo(StressApplyStatus.NoChange));
            Assert.That(result.AppliedDelta, Is.Zero);
            Assert.That(notificationCount, Is.Zero);
        }

        [Test]
        public void InvalidAndDisabledRequestsAreExplicit()
        {
            StressSystem system = CreateSystem();
            StressEventDefinition invalid = CreateDefinition(0, null);

            Assert.That(system.ApplyEvent(invalid).Status, Is.EqualTo(StressApplyStatus.InvalidDefinition));

            system.enabled = false;
            Assert.That(system.ApplyEvent(CreateDefinition(1, null)).Status, Is.EqualTo(StressApplyStatus.Disabled));
        }

        [Test]
        public void CooldownsAreOwnedByEachSystemInstance()
        {
            StressCooldownGroup cooldown = CreateCooldown(30f);
            StressEventDefinition definition = CreateDefinition(5, cooldown);
            StressSystem first = CreateSystem();
            StressSystem second = CreateSystem();

            Assert.That(first.ApplyEvent(definition).Status, Is.EqualTo(StressApplyStatus.Applied));
            Assert.That(second.ApplyEvent(definition).Status, Is.EqualTo(StressApplyStatus.Applied));
        }

        private StressSystem CreateSystem()
        {
            StressSettings settings = ScriptableObject.CreateInstance<StressSettings>();
            _owned.Add(settings);

            var gameObject = new GameObject("StressSystemTest");
            _owned.Add(gameObject);
            StressSystem system = gameObject.AddComponent<StressSystem>();

            var serializedSystem = new SerializedObject(system);
            serializedSystem.FindProperty("settings").objectReferenceValue = settings;
            serializedSystem.ApplyModifiedPropertiesWithoutUndo();

            system.enabled = true;
            typeof(StressSystem)
                .GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(system, null);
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
