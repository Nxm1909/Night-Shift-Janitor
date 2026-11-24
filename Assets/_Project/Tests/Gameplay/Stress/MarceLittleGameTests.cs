using System.Reflection;
using NightShiftJanitor.Gameplay.TimeShift;
using NUnit.Framework;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class MarceLittleGameTests
    {
        private GameObject root;
        private MarceLittleGame game;
        private StressSystem stress;
        private ShiftTimeManager shift;
        private StressSettings settings;
        private float previousTimeScale;

        [SetUp]
        public void SetUp()
        {
            previousTimeScale = Time.timeScale;
            Time.timeScale = 1f;
            root = new GameObject("Marce test");
            root.SetActive(false);
            stress = root.AddComponent<StressSystem>();
            settings = ScriptableObject.CreateInstance<StressSettings>();
            Set(stress, "settings", settings);
            Invoke(stress, "Awake");
            shift = root.AddComponent<ShiftTimeManager>();
            Set(shift, "_phase", ShiftPhase.IN_PROGRESS);
            game = root.AddComponent<MarceLittleGame>();
            var characters = new GameObject[7];
            for (int i = 0; i < 7; i++)
            {
                characters[i] = new GameObject("Marce " + i);
                characters[i].transform.SetParent(root.transform);
            }
            Set(game, "characters", characters);
            Set(game, "stress", stress);
            Set(game, "shift", shift);
            Set(game, "spawnDelay", new Vector2(20f, 20f));
            Set(game, "searchSeconds", 15f);
            Invoke(game, "Awake");
            root.SetActive(true);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(settings);
            Time.timeScale = previousTimeScale;
        }

        private void Unlock()
        {
            Invoke(game, "OnLightsChanged", true);
            Invoke(game, "Advance", 0.1f);
        }
        private void Spawn() => Invoke(game, "Advance", game.IsAngry ? 2.21f : 20.1f);
        private void Timeout() => Invoke(game, "Advance", 15f);

        [Test]
        public void OriginalMarceSpawnsFirstAndGuidesPlayerWhenNearby()
        {
            var visitor = new GameObject("Player test");
            visitor.transform.SetParent(root.transform);
            Set(game, "player", visitor.transform);
            visitor.transform.position = new Vector3(10, 0, 0);
            Unlock(); Spawn();
            Assert.That(game.CaptureSaveData().visibleIndices[0], Is.Zero);
            Assert.That(game.NotificationText, Is.EqualTo("có gì đó vừa xuất hiện"));
            Invoke(game, "Advance", 2.01f);
            Assert.That(game.NotificationText, Is.Empty);
            visitor.transform.position = Vector3.zero;
            Assert.That(game.NotificationText, Is.EqualTo("hãy nói chuyện với cô ấy"));
            var saved = game.CaptureSaveData();
            game.ResetEncounter();
            Assert.That(game.RestoreSaveData(saved), Is.True);
            Assert.That(game.NotificationText, Is.EqualTo("hãy nói chuyện với cô ấy"));
            Assert.That(game.CaptureSaveData().hasSpawned, Is.True);
            Assert.That(game.TryDismiss(0), Is.True);
            Assert.That(game.NotificationText, Is.Empty);
        }

        [Test]
        public void MissNotificationIncludesCounterAndInteractionRequiresHold()
        {
            Unlock(); Spawn(); Timeout();
            Assert.That(game.NotificationText, Is.EqualTo("Bạn vừa bỏ lỡ điều gì đó (1/3)"));
            Spawn(); Timeout();
            Assert.That(game.NotificationText, Is.EqualTo("Bạn vừa bỏ lỡ điều gì đó (2/3)"));
            Spawn(); Timeout();
            Assert.That(game.NotificationText, Is.EqualTo("Bạn vừa bỏ lỡ điều gì đó (3/3)"));
            var target = new GameObject("Hold target");
            target.transform.SetParent(root.transform);
            Assert.That(target.AddComponent<MarceInteractable>().HoldDuration, Is.EqualTo(1f));
        }

        [Test]
        public void AngrySpawnsEveryTwoPointTwoSecondsWithGapAfterNotification()
        {
            Unlock();
            for (int i = 0; i < 3; i++) { Spawn(); Timeout(); }
            Assert.That(game.CaptureSaveData().spawnRemaining, Is.EqualTo(2.2f));
            Invoke(game, "Advance", 2.19f);
            Assert.That(game.VisibleCount, Is.Zero);
            Invoke(game, "Advance", 0.02f);
            Assert.That(game.VisibleCount, Is.EqualTo(1));
            Assert.That(game.NotificationText, Is.EqualTo("Marce đã giận"));
            Invoke(game, "Advance", 2.01f);
            Assert.That(game.NotificationText, Is.Empty);
            Assert.That(game.VisibleCount, Is.EqualTo(1));
            var saved = game.CaptureSaveData();
            game.ResetEncounter();
            Assert.That(game.RestoreSaveData(saved), Is.True);
            Invoke(game, "Advance", 0.2f);
            Assert.That(game.VisibleCount, Is.EqualTo(2));
            Assert.That(game.NotificationText, Is.EqualTo("Marce đã giận"));
        }

        [Test]
        public void RequiresShiftAndLightThenWaitsFullDelay()
        {
            Invoke(game, "Advance", 100f);
            Assert.That(game.VisibleCount, Is.Zero);
            Set(shift, "_phase", ShiftPhase.PREPARING);
            Invoke(game, "OnLightsChanged", true);
            Assert.That(game.CaptureSaveData().lightsUnlocked, Is.False);
            Set(shift, "_phase", ShiftPhase.IN_PROGRESS);
            Unlock();
            Invoke(game, "Advance", 19.9f);
            Assert.That(game.VisibleCount, Is.Zero);
            Invoke(game, "Advance", 0.2f);
            Assert.That(game.VisibleCount, Is.EqualTo(1));
            Assert.That(game.CaptureSaveData().visibleIndices[0], Is.LessThan(6));
            Assert.That(stress.CurrentStress, Is.EqualTo(5));
        }

        [Test]
        public void FiveSuccessfulInteractionsEndGameAndRefundStress()
        {
            stress.SetStress(25);
            Unlock();
            for (int i = 0; i < 5; i++)
            {
                Spawn();
                Assert.That(stress.CurrentStress, Is.EqualTo(30), "Round " + i + ": " + JsonUtility.ToJson(game.CaptureSaveData()));
                int index = game.CaptureSaveData().visibleIndices[0];
                if (i > 0) Assert.That(index, Is.Not.Zero, "The guide position cannot repeat in normal mode.");
                Assert.That(game.TryDismiss(index), Is.True);
                Assert.That(game.TryDismiss(index), Is.False);
                Assert.That(stress.CurrentStress, Is.EqualTo(25));
            }
            Assert.That(game.IsComplete, Is.True);
            Assert.That(game.SuccessCount, Is.EqualTo(5));
            Spawn();
            Assert.That(game.VisibleCount, Is.Zero);
        }

        [Test]
        public void ThreeMissesMakeSevenPermanentMarcesWithoutForcingStressDeath()
        {
            int deaths = 0;
            stress.Fainted += _ => deaths++;
            Unlock();
            for (int i = 0; i < 3; i++) { Spawn(); Timeout(); }
            Assert.That(game.IsAngry, Is.True);
            Assert.That(game.SuccessCount, Is.Zero);
            Assert.That(stress.CurrentStress, Is.EqualTo(15));
            for (int i = 0; i < 7; i++)
            {
                if (i == 6) UnityEngine.TestTools.LogAssert.Expect(LogType.Error,
                    "[Marcile] Assign the death video, green-screen material and stress effects controller.");
                Spawn();
                Assert.That(game.VisibleCount, Is.EqualTo(i + 1));
                if (i == 0)
                {
                    Assert.That(game.CaptureSaveData().visibleIndices[0], Is.Zero);
                    Assert.That(game.NotificationText, Is.EqualTo("Marce đã giận"));
                    Invoke(game, "Advance", 2.01f);
                    Assert.That(game.NotificationText, Is.Empty);
                }
                Assert.That(game.TryDismiss(game.CaptureSaveData().visibleIndices[0]), Is.False);
                // The seventh triggers the video instead of adding stress or forcing 100.
                if (i < 6) stress.SetStress(0);
            }
            Assert.That(stress.CurrentStress, Is.EqualTo(0));
            Assert.That(deaths, Is.EqualTo(0));
            Assert.That(game.IsComplete, Is.True);
        }

        [Test]
        public void SaveRestoresActiveSearchWithoutDoubleStressAndStillTimesOut()
        {
            Unlock(); Spawn();
            Invoke(game, "Advance", 5f);
            var saved = game.CaptureSaveData();
            game.ResetEncounter();
            Assert.That(game.RestoreSaveData(saved), Is.True);
            Assert.That(stress.CurrentStress, Is.EqualTo(5));
            Assert.That(game.VisibleCount, Is.EqualTo(1));
            Invoke(game, "Advance", 9.9f);
            Assert.That(game.VisibleCount, Is.EqualTo(1));
            Invoke(game, "Advance", 0.2f);
            Assert.That(game.VisibleCount, Is.Zero);
            Assert.That(game.MissCount, Is.EqualTo(1));
            Assert.That(game.SuccessCount, Is.Zero);
            Assert.That(stress.CurrentStress, Is.EqualTo(5));
        }

        [Test]
        public void PauseAndPreparingDoNotAdvanceTimersOrAllowDismissal()
        {
            Unlock(); Spawn();
            int index = game.CaptureSaveData().visibleIndices[0];
            float remaining = game.CaptureSaveData().searchRemaining;
            Time.timeScale = 0;
            Invoke(game, "Update");
            Assert.That(game.TryDismiss(index), Is.False);
            Assert.That(game.CaptureSaveData().searchRemaining, Is.EqualTo(remaining));
            Time.timeScale = 1;
            Set(shift, "_phase", ShiftPhase.PREPARING);
            Invoke(game, "Update");
            Assert.That(game.TryDismiss(index), Is.False);
            Assert.That(game.CaptureSaveData().searchRemaining, Is.EqualTo(remaining));
        }

        [Test]
        public void AngrySaveKeepsUniqueVisiblePositionsAndRejectsInvalidTimers()
        {
            Unlock();
            for (int i = 0; i < 3; i++) { Spawn(); Timeout(); }
            Spawn(); Spawn();
            var saved = game.CaptureSaveData();
            game.ResetEncounter();
            Assert.That(game.RestoreSaveData(saved), Is.True);
            Assert.That(game.IsAngry, Is.True);
            Assert.That(game.VisibleCount, Is.EqualTo(2));
            saved.visibleIndices.Add(saved.visibleIndices[0]);
            Assert.That(game.CanRestoreSaveData(saved), Is.False);
            saved.visibleIndices.RemoveAt(2);
            saved.spawnRemaining = float.NaN;
            Assert.That(game.CanRestoreSaveData(saved), Is.False);
        }

        [Test]
        public void CloudTriggerStartsAngryWithoutFabricatingMissesAndCanBeSaved()
        {
            Assert.That(game.SetCloudAbnormalActive(true, out _), Is.True);

            MarceGameSaveData saved = game.CaptureSaveData();
            Assert.That(saved.angry, Is.True);
            Assert.That(saved.cloudTriggered, Is.True);
            Assert.That(saved.misses, Is.Zero);
            Assert.That(game.SetCloudAbnormalActive(true, out _), Is.True, "A duplicate ON value must be idempotent.");
            Assert.That(game.IsCloudAbnormalActive, Is.True);

            Assert.That(game.SetCloudAbnormalActive(false, out _), Is.True);
            Assert.That(game.IsCloudAbnormalActive, Is.False);
            Assert.That(game.IsAngry, Is.False);
            Assert.That(game.VisibleCount, Is.Zero);
            Assert.That(game.RestoreSaveData(saved), Is.True);
            Assert.That(game.IsAngry, Is.True);
            Assert.That(game.MissCount, Is.Zero);
        }

        [Test]
        public void ToggleOffHidesCompletedCloudMarceAndPreventsAutomaticRespawn()
        {
            Assert.That(game.SetCloudAbnormalActive(true, out _), Is.True);
            MarceGameSaveData saved = game.CaptureSaveData();
            saved.completed = true;
            saved.visibleIndices.AddRange(new[] { 0, 1, 2, 3, 4, 5, 6 });
            Assert.That(game.RestoreSaveData(saved), Is.True);
            Assert.That(game.IsCloudAbnormalActive, Is.True, "Visible completed Marce must still be switchable OFF.");
            Assert.That(game.SetCloudAbnormalActive(false, out _), Is.True);
            foreach (Transform child in root.transform) Assert.That(child.gameObject.activeSelf, Is.False);
            Unlock();
            Invoke(game, "Advance", 200f);
            Assert.That(game.VisibleCount, Is.Zero);
            Assert.That(game.SetCloudAbnormalActive(true, out _), Is.True);
            Spawn();
            Assert.That(game.VisibleCount, Is.EqualTo(1));
            Assert.That(game.SetCloudAbnormalActive(false, out _), Is.True);
            Assert.That(game.SetCloudAbnormalActive(false, out _), Is.True);
            Assert.That(game.VisibleCount, Is.Zero);
        }

        [Test]
        public void CloudMarceUsesClassroomStateAndOffDismissesCurrentRage()
        {
            var classroom = root.AddComponent<MarceClassroomEncounter>();
            Set(game, "classroomEncounter", classroom);
            var stageField = typeof(MarceClassroomEncounter).GetField("_stage", BindingFlags.NonPublic | BindingFlags.Instance);
            stageField.SetValue(classroom, System.Enum.Parse(stageField.FieldType, "Haunt"));
            Assert.That(game.IsCloudAbnormalActive, Is.True);
            Assert.That(game.SetCloudAbnormalActive(true, out _), Is.True);
            Assert.That(game.SetCloudAbnormalActive(false, out _), Is.True);
            Assert.That(game.IsCloudAbnormalActive, Is.False);
            Assert.That(stageField.GetValue(classroom).ToString(), Is.EqualTo("Complete"));
        }

        [Test]
        public void CloudMarceDoesNotSkipIntroductionAndOffLeavesItIntact()
        {
            var classroom = root.AddComponent<MarceClassroomEncounter>();
            Set(game, "classroomEncounter", classroom);
            Set(classroom, "shift", shift);
            Set(classroom, "stress", stress);
            Assert.That(game.SetCloudAbnormalActive(true, out string reason), Is.False);
            Assert.That(reason, Does.Contain("introduction"));
            Assert.That(game.SetCloudAbnormalActive(false, out _), Is.True);
            Assert.That(classroom.CaptureSaveData("test").classroomStage, Is.Zero);
        }

        private static void Set(object target, string field, object value) =>
            target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);
        private static void Invoke(object target, string method, params object[] arguments) =>
            target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance).Invoke(target, arguments);
    }
}
