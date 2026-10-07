using System.Collections.Generic;
using System.Reflection;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Stress;
using NUnit.Framework;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class AbnormalEventTests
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
        public void ConditionsRequireEveryEnabledRuleAndUseInclusiveThreeDimensionalBounds()
        {
            AbnormalEvent abnormalEvent = CreateEvent(out _);
            Transform anchor = CreateObject("Anchor").transform;
            MissionSystem missionSystem = CreateObject("Mission").AddComponent<MissionSystem>();
            var objective = new MissionObjectiveState(new MissionObjectiveDefinition
            {
                ObjectiveId = ObjectiveId.CollectCan,
                TargetAmount = 3
            });
            objective.AddProgress(1f);
            ((List<MissionObjectiveState>)missionSystem.ObjectiveStates).Add(objective);

            Set(abnormalEvent, "requirePosition", true);
            Set(abnormalEvent, "activationAnchor", anchor);
            Set(abnormalEvent, "activationRadius", 2f);
            Set(abnormalEvent, "requireMissionProgress", true);
            Set(abnormalEvent, "requiredObjectiveId", ObjectiveId.CollectCan);
            Set(abnormalEvent, "minimumMissionProgress", 1f);
            Set(abnormalEvent, "requireTimeWindow", true);
            Set(abnormalEvent, "earliestGameHour", 19f);
            Set(abnormalEvent, "latestGameHour", 23f);
            Set(abnormalEvent, "requireStressRange", true);
            Set(abnormalEvent, "minimumStress", 25);
            Set(abnormalEvent, "maximumStress", 99);

            Assert.That(abnormalEvent.AreConditionsMet(new Vector3(2f, 0f, 0f), missionSystem, 19f, 25), Is.True);
            Assert.That(abnormalEvent.AreConditionsMet(new Vector3(0f, 0f, 2f), missionSystem, 23f, 99), Is.True);
            Assert.That(abnormalEvent.AreConditionsMet(new Vector3(0f, 2.001f, 0f), missionSystem, 20f, 50), Is.False);
            Assert.That(abnormalEvent.AreConditionsMet(Vector3.zero, missionSystem, 18.99f, 50), Is.False);
            Assert.That(abnormalEvent.AreConditionsMet(Vector3.zero, missionSystem, 20f, 24), Is.False);
            Assert.That(abnormalEvent.AreConditionsMet(Vector3.zero, missionSystem, 20f, 100), Is.False);

            Set(abnormalEvent, "minimumMissionProgress", 2f);
            Assert.That(abnormalEvent.AreConditionsMet(Vector3.zero, missionSystem, 20f, 50), Is.False);
        }

        [Test]
        public void ActivationRadiusUsesTheAuthoredThreeDimensionalAnchor()
        {
            AbnormalEvent abnormalEvent = CreateEvent(out _);
            Transform anchor = CreateObject("Anchor").transform;
            anchor.position = new Vector3(3f, 1f, -2f);

            Set(abnormalEvent, "activationAnchor", anchor);
            Set(abnormalEvent, "activationRadius", 2f);

            Assert.That(abnormalEvent.IsWithinActivationRadius(anchor.position + new Vector3(2f, 0f, 0f)), Is.True);
            Assert.That(abnormalEvent.IsWithinActivationRadius(anchor.position + new Vector3(0f, 2.01f, 0f)), Is.False);
            Assert.That(abnormalEvent.IsWithinActivationRadius(anchor.position + new Vector3(0f, 0f, 2.01f)), Is.False);
        }

        [Test]
        public void PositionDisabledEventIsEligibleAnywhereButStillRequiresTimeAndStress()
        {
            AbnormalEvent abnormalEvent = CreateEvent(out _);
            Set(abnormalEvent, "requirePosition", false);
            Set(abnormalEvent, "activationAnchor", null);
            Set(abnormalEvent, "requireTimeWindow", true);
            Set(abnormalEvent, "earliestGameHour", 21.5f);
            Set(abnormalEvent, "latestGameHour", 23f);
            Set(abnormalEvent, "requireStressRange", true);
            Set(abnormalEvent, "minimumStress", 55);
            Set(abnormalEvent, "maximumStress", 99);

            Assert.That(abnormalEvent.AreConditionsMet(new Vector3(-500f, 20f, 730f), null, 21.5f, 55), Is.True);
            Assert.That(abnormalEvent.AreConditionsMet(new Vector3(900f, -10f, -420f), null, 23f, 99), Is.True);
            Assert.That(abnormalEvent.AreConditionsMet(Vector3.zero, null, 21.49f, 70), Is.False);
            Assert.That(abnormalEvent.AreConditionsMet(Vector3.zero, null, 22f, 54), Is.False);
            Assert.That(abnormalEvent.AreConditionsMet(Vector3.zero, null, 22f, 100), Is.False);
            Assert.That(abnormalEvent.IsWithinActivationRadius(new Vector3(500f, 500f, 500f)), Is.True);
        }

        [Test]
        public void ObjectiveEncounterCanIgnoreOnlyTimeAndStressConditions()
        {
            AbnormalEvent abnormalEvent = CreateEvent(out _);
            Transform anchor = CreateObject("Anchor").transform;
            MissionSystem missionSystem = CreateObject("Mission").AddComponent<MissionSystem>();
            var objective = new MissionObjectiveState(new MissionObjectiveDefinition
            {
                ObjectiveId = ObjectiveId.CleanPuddle,
                TargetAmount = 1
            });
            objective.AddProgress(1f);
            ((List<MissionObjectiveState>)missionSystem.ObjectiveStates).Add(objective);

            Set(abnormalEvent, "requirePosition", true);
            Set(abnormalEvent, "activationAnchor", anchor);
            Set(abnormalEvent, "activationRadius", 2f);
            Set(abnormalEvent, "requireMissionProgress", true);
            Set(abnormalEvent, "requiredObjectiveId", ObjectiveId.CleanPuddle);
            Set(abnormalEvent, "minimumMissionProgress", 1f);
            Set(abnormalEvent, "requireTimeWindow", true);
            Set(abnormalEvent, "earliestGameHour", 20f);
            Set(abnormalEvent, "latestGameHour", 23f);
            Set(abnormalEvent, "requireStressRange", true);
            Set(abnormalEvent, "minimumStress", 70);
            Set(abnormalEvent, "maximumStress", 99);

            Assert.That(abnormalEvent.AreConditionsMet(Vector3.zero, missionSystem, 10f, 10, true), Is.True);
            Assert.That(abnormalEvent.AreConditionsMet(new Vector3(2.01f, 0f, 0f), missionSystem, 10f, 10, true), Is.False,
                "The encounter bypass must preserve position eligibility.");

            objective.AddProgress(-1f);
            Assert.That(abnormalEvent.AreConditionsMet(Vector3.zero, missionSystem, 10f, 10, true), Is.False,
                "The encounter bypass must preserve mission prerequisites.");
        }

        [Test]
        public void RequireAllObjectivesConditionBlocksUntilMissionCompletion()
        {
            AbnormalEvent abnormalEvent = CreateEvent(out _);
            MissionSystem missionSystem = CreateObject("Mission").AddComponent<MissionSystem>();
            Set(abnormalEvent, "requirePosition", false);
            Set(abnormalEvent, "requireAllMissionObjectivesCompleted", true);

            Assert.That(abnormalEvent.AreConditionsMet(Vector3.zero, null, 22f, 80), Is.False);
            Assert.That(abnormalEvent.AreConditionsMet(Vector3.zero, missionSystem, 22f, 80), Is.False);

            Set(missionSystem, "completeReported", true);
            Assert.That(abnormalEvent.AreConditionsMet(Vector3.zero, missionSystem, 22f, 80), Is.True);
        }

        [Test]
        public void ActivationTracksActiveStateLocalCooldownAndPerShiftLimit()
        {
            AbnormalEvent abnormalEvent = CreateEvent(out GameObject eventObject);
            LightFlickerAnimation presentation = eventObject.AddComponent<LightFlickerAnimation>();
            Set(abnormalEvent, "presentationBehaviour", presentation);
            Set(abnormalEvent, "requirePosition", false);
            Set(abnormalEvent, "activeDuration", 10f);
            Set(abnormalEvent, "localCooldown", 5f);
            Set(abnormalEvent, "maxActivationsPerShift", 1);

            Assert.That(abnormalEvent.CanActivate(), Is.True);
            Assert.That(abnormalEvent.TryActivate(null), Is.True);
            Assert.That(abnormalEvent.IsActive, Is.True);
            Assert.That(abnormalEvent.ActivationCount, Is.EqualTo(1));
            Assert.That(abnormalEvent.TryActivate(null), Is.False);

            abnormalEvent.Stop();
            Assert.That(abnormalEvent.IsActive, Is.False);
            Assert.That(abnormalEvent.CooldownRemaining, Is.GreaterThan(0f));
            Assert.That(abnormalEvent.CanActivate(), Is.False);

            Set(abnormalEvent, "_cooldownUntil", Time.time - 1f);
            Assert.That(abnormalEvent.CanActivate(), Is.False);
            Set(abnormalEvent, "maxActivationsPerShift", 0);
            Assert.That(abnormalEvent.CanActivate(), Is.True);
        }

        private AbnormalEvent CreateEvent(out GameObject gameObject)
        {
            gameObject = CreateObject("Abnormal Event");
            return gameObject.AddComponent<AbnormalEvent>();
        }

        private GameObject CreateObject(string objectName)
        {
            var gameObject = new GameObject(objectName);
            _objects.Add(gameObject);
            return gameObject;
        }

        private static void Set(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"Missing field {fieldName}");
            field.SetValue(target, value);
        }
    }
}
