using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class ShiftStressProgressionTests
    {
        private readonly List<GameObject> _gameObjects = new();
        private readonly List<ScriptableObject> _assets = new();
        private float _timeScaleBeforeTest;

        [SetUp]
        public void SetUp()
        {
            _timeScaleBeforeTest = Time.timeScale;
            Time.timeScale = 1f;
        }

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
            Time.timeScale = _timeScaleBeforeTest;
        }

        [UnityTearDown]
        public IEnumerator ExitPlayModeAfterTest()
        {
            if (Application.isPlaying)
                yield return new ExitPlayMode();
        }

        [TestCase(1)]
        [TestCase(4)]
        [TestCase(21600)]
        public void LowStressFullShiftAddsExactlyFortyRegardlessOfChunkSize(int chunks)
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out _);
            PublishProgress(progression, 0f);
            for (int index = 1; index <= chunks; index++)
                PublishProgress(progression, (float)index / chunks);

            Assert.That(stressSystem.CurrentStress, Is.EqualTo(40));
            Assert.That(progression.AutomaticStressUsedThisShift, Is.EqualTo(40f).Within(0.0001f));
            Assert.That(progression.FractionalStress, Is.EqualTo(0f).Within(0.0001f));
        }

        [TestCase(0f, 100, 0)]
        [TestCase(25f, 200, 50)]
        [TestCase(40f, 200, 80)]
        [TestCase(100f, 100, 100)]
        public void BudgetUsesAuthoredPercentageOfConfiguredMaximum(float percent, int maximum, int expected)
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out _, maximum);
            SetField(progression, "baselineStressPercentPerShift", percent);
            SetField(progression, "highStressThreshold", maximum);
            PublishProgress(progression, 0f);
            PublishProgress(progression, 1f);
            Assert.That(stressSystem.MaximumStress, Is.EqualTo(maximum));
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(expected));
        }

        [Test]
        public void AutomaticStressStopsAt2330DuringAnExtendedShift()
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out ShiftTimeManager time);
            var config = CreateAsset<ShiftConfig>();
            SetField(config, "startShiftHour", 18f);
            SetField(config, "endShiftHour", 24f);
            time.InjectConfig(config);

            InvokePrivate(progression, "OnTimeProgress", new TimePayload(0f, 18f, ShiftPhase.IN_PROGRESS));
            InvokePrivate(progression, "OnTimeProgress", new TimePayload(0.95f, 23.7f, ShiftPhase.IN_PROGRESS));
            Assert.That(progression.AutomaticStressUsedThisShift, Is.EqualTo(40f * (5.5f / 6f)).Within(0.0001f));
            int stressAtCutoff = stressSystem.CurrentStress;
            InvokePrivate(progression, "OnTimeProgress", new TimePayload(1f, 24f, ShiftPhase.IN_PROGRESS));
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(stressAtCutoff));
        }

        [Test]
        public void BaselineProgressIsAppliedOnceAcrossForwardAndReverseSeek()
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out _);

            PublishProgress(progression, 0f);
            PublishProgress(progression, 0.5f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(20));

            // Seeking backwards must not make the same portion of the shift count twice.
            PublishProgress(progression, 0.25f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(20));

            PublishProgress(progression, 1f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(40));
            PublishProgress(progression, 1f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(40));
        }

        [Test]
        public void DarknessBonusStartsAfterGraceAndResetsOutsideRadius()
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out ShiftTimeManager shiftTimeManager);

            ConfigureDarkness(progression, true, out PlayerController player);

            Assert.That(shiftTimeManager.ShiftDuration, Is.EqualTo(100f));
            PublishProgress(progression, 0f);
            PublishProgress(progression, 0.02f); // 2 seconds: baseline only.
            Assert.That(stressSystem.CurrentStress, Is.Zero);
            Assert.That(progression.AutomaticStressUsedThisShift, Is.EqualTo(0.8f).Within(0.001f));
            Assert.That(progression.DarknessExposureSeconds, Is.EqualTo(2f).Within(0.001f));

            PublishProgress(progression, 0.05f); // 5 seconds total: 2 seconds at x1.25.
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(2));
            Assert.That(progression.AutomaticStressUsedThisShift, Is.EqualTo(2.2f).Within(0.001f));
            Assert.That(progression.DarknessExposureSeconds, Is.EqualTo(5f).Within(0.001f));

            player.transform.position = new Vector3(4f, 0f, 0f);
            PublishProgress(progression, 0.06f);
            Assert.That(progression.DarknessExposureSeconds, Is.Zero);
        }

        [TestCase(1)]
        [TestCase(1000)]
        public void DarknessSpendsSameBudgetFasterButNeverExceedsIt(int chunks)
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out _);
            ConfigureDarkness(progression, true, out _);
            PublishProgress(progression, 0f);
            PublishProgress(progression, 0.5f);
            Assert.That(progression.AutomaticStressUsedThisShift, Is.EqualTo(24.7f).Within(0.001f));

            for (int index = 1; index <= chunks; index++)
                PublishProgress(progression, 0.5f + 0.5f * index / chunks);

            Assert.That(stressSystem.CurrentStress, Is.EqualTo(40));
            Assert.That(progression.AutomaticStressUsedThisShift, Is.EqualTo(40f));
        }

        [TestCase(1)]
        [TestCase(21600)]
        public void HighStressFullShiftAddsOnlyThirtyWithoutCatchUp(int chunks)
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out _);
            stressSystem.SetStress(70);
            PublishProgress(progression, 0f);
            for (int index = 1; index <= chunks; index++)
                PublishProgress(progression, (float)index / chunks);

            Assert.That(stressSystem.CurrentStress, Is.EqualTo(100));
            Assert.That(progression.AutomaticStressUsedThisShift, Is.EqualTo(30f).Within(0.0001f));
        }

        [TestCase(69, 0.75f, 20)]
        [TestCase(70, 0.75f, 15)]
        [TestCase(80, 0f, 0)]
        [TestCase(70, 0.5f, 10)]
        public void SlowdownHonorsThresholdBoundaryAndInspectorMultiplier(int initial, float multiplier, int added)
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out _);
            stressSystem.SetStress(initial);
            SetField(progression, "highStressRateMultiplier", multiplier);
            PublishProgress(progression, 0f);
            PublishProgress(progression, 0.5f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(initial + added));
        }

        [Test]
        public void ItemRecoveryResumesOnlyFutureRateAndDoesNotRefundBudget()
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out _);
            stressSystem.SetStress(70);
            PublishProgress(progression, 0f);
            PublishProgress(progression, 0.5f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(85));
            stressSystem.SetStress(20); // Existing item/save APIs own current stress, not this budget.
            Assert.That(progression.AutomaticStressUsedThisShift, Is.EqualTo(15f));
            PublishProgress(progression, 1f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(40));
            Assert.That(progression.AutomaticStressUsedThisShift, Is.EqualTo(35f));
        }

        [Test]
        public void EventsAndItemsRemainIndependentAfterAutomaticBudgetIsSpent()
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out _);
            ConfigureDarkness(progression, true, out _);
            PublishProgress(progression, 0f);
            PublishProgress(progression, 0.9f); // Darkness has already spent all 40 points.
            StressEventDefinition abnormal = CreateAsset<StressEventDefinition>();
            SetField(abnormal, "stressDelta", 20);
            stressSystem.ApplyEvent(abnormal);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(60));
            StressEventDefinition item = CreateAsset<StressEventDefinition>();
            SetField(item, "stressDelta", -15);
            stressSystem.ApplyEvent(item);
            PublishProgress(progression, 1f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(45));
            Assert.That(progression.AutomaticStressUsedThisShift, Is.EqualTo(40f));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PauseIncludingDeveloperSeekDoesNotChargeOrCatchUp(bool useTimeScale)
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out ShiftTimeManager time);
            PublishProgress(progression, 0f);
            PublishProgress(progression, 0.25f);
            if (useTimeScale) Time.timeScale = 0f;
            else time.DevPaused = true;
            PublishProgress(progression, 0.5f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(10));
            Time.timeScale = 1f;
            time.DevPaused = false;
            PublishProgress(progression, 0.5f);
            PublishProgress(progression, 1f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(30));
        }

        [TestCase(ShiftPhase.PREPARING)]
        [TestCase(ShiftPhase.ENDED)]
        public void NoStressOutsideRunningShift(ShiftPhase phase)
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out _);
            InvokePrivate(progression, "OnTimeProgress", new TimePayload(1f, 23f, phase));
            Assert.That(stressSystem.CurrentStress, Is.Zero);
            Assert.That(progression.AutomaticStressUsedThisShift, Is.Zero);
        }

        [TestCase("OnDisable")]
        [TestCase("OnPhaseChanged")]
        public void CleanupResetsBudgetFractionsExposureAndProgress(string cleanup)
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out _);
            ConfigureDarkness(progression, true, out _);
            PublishProgress(progression, 0f);
            PublishProgress(progression, 0.05f);
            if (cleanup == "OnDisable") InvokePrivate(progression, cleanup);
            else InvokePrivate(progression, cleanup, ShiftPhase.ENDED);
            Assert.That(progression.AutomaticStressUsedThisShift, Is.Zero);
            Assert.That(progression.FractionalStress, Is.Zero);
            Assert.That(progression.DarknessExposureSeconds, Is.Zero);
            InvokePrivate(progression, "OnPhaseChanged", ShiftPhase.IN_PROGRESS);
            PublishProgress(progression, 0f);
            PublishProgress(progression, 1f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(42));
        }

        [Test]
        public void DisabledSubscriberDoesNotAccumulateAndReenableDoesNotBackfill()
        {
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out ShiftTimeManager time);
            ConfigureDarkness(progression, false, out _);
            InvokePrivate(progression, "OnEnable");
            time.TryStartShift();
            time.DevSeekToHour(20.5f); // Half of 18:00-23:00.
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(20));
            InvokePrivate(progression, "OnDisable");
            time.DevSeekToHour(21.75f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(20));
            Assert.That(progression.AutomaticStressUsedThisShift, Is.Zero);
            InvokePrivate(progression, "OnEnable");
            time.DevSeekToHour(21.75f); // First observation anchors the resumed component.
            time.DevSeekToHour(23f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(30));
            time.EndShift();
            Assert.That(progression.AutomaticStressUsedThisShift, Is.Zero);
            time.DevSeekToHour(18f);
            time.DevSeekToHour(23f);
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(30));
            InvokePrivate(progression, "OnDisable");
        }

        [UnityTest]
        public IEnumerator DayOneClockWaitsForManualEndWithoutDarkness() => RunFullShift(false);

        [UnityTest]
        public IEnumerator DayOneClockWaitsForManualEndWithDarkness() => RunFullShift(true);

        private IEnumerator RunFullShift(bool inDarkness)
        {
            yield return new EnterPlayMode();
            ShiftStressProgression progression = CreateProgression(out StressSystem stressSystem, out ShiftTimeManager time);
            ConfigureDarkness(progression, inDarkness, out _);
            time.InjectConfig(AssetDatabase.LoadAssetAtPath<ShiftConfig>(
                "Assets/_Project/Settings/TimeShiftSystem/Day_configs/day1_config.asset"));
            time.gameObject.SetActive(true);
            progression.gameObject.SetActive(true);
            yield return null; // ShiftTimeManager.Start publishes PREPARING.
            Assert.That(stressSystem.CurrentStress, Is.Zero);
            time.DevTimeScale = 100f;
            time.TryStartShift();
            float deadline = Time.realtimeSinceStartup + 15f;
            while (time.NormalizedProgress < 1f && Time.realtimeSinceStartup < deadline)
                yield return null;

            Assert.That(time.NormalizedProgress, Is.EqualTo(1f));
            Assert.That(time.CurrentGameHour, Is.EqualTo(23f).Within(0.001f));
            Assert.That(time.CurrentPhase, Is.EqualTo(ShiftPhase.IN_PROGRESS),
                "Reaching 23:00 must wait for an explicit player action.");

            time.EndShift();
            Assert.That(time.CurrentPhase, Is.EqualTo(ShiftPhase.ENDED));
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(40));
            Assert.That(progression.AutomaticStressUsedThisShift, Is.Zero, "Shift end resets transient budget.");
            yield return null;
            Assert.That(stressSystem.CurrentStress, Is.EqualTo(40));
        }

        private void ConfigureDarkness(ShiftStressProgression progression, bool active, out PlayerController player)
        {
            GameObject playerObject = CreateObject("Progression Player", false);
            player = playerObject.AddComponent<PlayerController>();
            GameObject eventObject = CreateObject("Darkness Event", false);
            AbnormalEvent darkness = eventObject.AddComponent<AbnormalEvent>();
            SetField(darkness, "activationAnchor", eventObject.transform);
            SetField(darkness, "activationRadius", 3.5f);
            SetField(darkness, "_isActive", active);
            SetField(progression, "player", player);
            SetField(progression, "darknessEvent", darkness);
        }

        private ShiftStressProgression CreateProgression(
            out StressSystem stressSystem,
            out ShiftTimeManager shiftTimeManager,
            int maximum = 100)
        {
            StressSettings settings = CreateAsset<StressSettings>();
            SetField(settings, "maximumStress", maximum);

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
            SetField(shiftTimeManager, "eventChannel", channel);
            InvokePrivate(shiftTimeManager, "Awake");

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
