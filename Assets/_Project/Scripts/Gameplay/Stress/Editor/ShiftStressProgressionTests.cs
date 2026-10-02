using System.Collections.Generic;
using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using NUnit.Framework;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class ShiftStressProgressionTests
    {
        private readonly List<GameObject> _gameObjects = new();
        private readonly List<ScriptableObject> _assets = new();

        [TearDown]
        public void TearDown()
        {
            for (int index = _gameObjects.Count - 1; index >= 0; index--)
            {
                if (_gameObjects[index] != null)
                {
                    Object.DestroyImmediate(_gameObjects[index]);
                }
            }

            for (int index = _assets.Count - 1; index >= 0; index--)
            {
                if (_assets[index] != null)
                {
                    Object.DestroyImmediate(_assets[index]);
                }
            }

            _gameObjects.Clear();
            _assets.Clear();
        }

        [Test]
        public void BaselineProgressIsAppliedOnceAcrossForwardAndReverseSeek()
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out _);

            PublishProgress(progression, 0f);
            PublishProgress(progression, 0.5f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(50));

            // Seeking backwards must not make the same portion of the shift count twice.
            PublishProgress(progression, 0.25f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(50));

            PublishProgress(progression, 1f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(100));
            PublishProgress(progression, 1f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(100));
        }

        [Test]
        public void DarknessBonusStartsAfterGraceAndResetsOutsideRadius()
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out ShiftTimeManager shiftTimeManager);

            GameObject playerObject = CreateObject("Progression Player", false);
            PlayerController player = playerObject.AddComponent<PlayerController>();
            playerObject.transform.position = Vector3.zero;

            GameObject eventObject = CreateObject("Darkness Event", false);
            AbnormalEvent darknessEvent = eventObject.AddComponent<AbnormalEvent>();
            Transform anchor = eventObject.transform;
            SetField(darknessEvent, "activationAnchor", anchor);
            SetField(darknessEvent, "activationRadius", 3.5f);
            SetField(darknessEvent, "_isActive", true);

            SetField(progression, "player", player);
            SetField(progression, "darknessEvent", darknessEvent);
            SetField(progression, "darknessGraceSeconds", 3f);
            SetField(progression, "darknessExtraRate", 0.25f);

            Assert.That(shiftTimeManager.ShiftDuration, Is.EqualTo(100f));
            PublishProgress(progression, 0f);
            PublishProgress(progression, 0.02f); // 2 seconds: baseline only.
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(2));
            Assert.That(progression.DarknessExposureSeconds, Is.EqualTo(2f).Within(0.001f));

            PublishProgress(progression, 0.05f); // 5 seconds total: 2 seconds at x1.25.
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(5));
            Assert.That(progression.DarknessExposureSeconds, Is.EqualTo(5f).Within(0.001f));

            playerObject.transform.position = new Vector3(4f, 0f, 0f);
            PublishProgress(progression, 0.06f);
            Assert.That(progression.DarknessExposureSeconds, Is.Zero);
        }

        private ShiftStressProgression CreateProgression(
            out StressSystem stressSystem,
            out ShiftTimeManager shiftTimeManager)
        {
            StressSettings settings = CreateAsset<StressSettings>();
            SetField(settings, "maximumStress", 1000);

            GameObject stressObject = CreateObject("Progression Stress System", false);
            stressSystem = stressObject.AddComponent<StressSystem>();
            SetField(stressSystem, "settings", settings);
            stressSystem.enabled = true;
            stressObject.SetActive(true);
            InvokePrivate(stressSystem, "Awake");

            ShiftConfig shiftConfig = CreateAsset<ShiftConfig>();
            SetField(shiftConfig, "shiftDuration", 100f);
            ShiftEventChannel channel = CreateAsset<ShiftEventChannel>();

            GameObject timeObject = CreateObject("Progression Shift Time", false);
            shiftTimeManager = timeObject.AddComponent<ShiftTimeManager>();
            SetField(shiftTimeManager, "shiftConfig", shiftConfig);

            GameObject progressionObject = CreateObject("Shift Stress Progression", false);
            ShiftStressProgression progression = progressionObject.AddComponent<ShiftStressProgression>();
            SetField(progression, "stressSystem", stressSystem);
            SetField(progression, "shiftTimeManager", shiftTimeManager);
            SetField(progression, "shiftEventChannel", channel);
            return progression;
        }

        private static void PublishProgress(ShiftStressProgression progression, float progress)
        {
            InvokePrivate(
                progression,
                "OnTimeProgress",
                new TimePayload(progress, 18f + progress * 5f, ShiftPhase.IN_PROGRESS));
        }

        private T CreateAsset<T>() where T : ScriptableObject
        {
            T asset = ScriptableObject.CreateInstance<T>();
            _assets.Add(asset);
            return asset;
        }

        private GameObject CreateObject(string objectName, bool active)
        {
            GameObject gameObject = new(objectName);
            gameObject.SetActive(active);
            _gameObjects.Add(gameObject);
            return gameObject;
        }

        private static void InvokePrivate(object target, string methodName, params object[] arguments)
        {
            MethodInfo method = target.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, $"Missing method {methodName}");
            method.Invoke(target, arguments);
        }

        private static void SetField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"Missing field {fieldName}");
            field.SetValue(target, value);
        }
    }
}
