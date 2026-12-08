using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using System.Text.RegularExpressions;
using System.Collections;
using System.Linq;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEditor.SceneManagement;

public sealed class SaveManagerTests
{
    private FakeSaveService saveService;

    [Test]
    public void SerializedWorldIdentitySurvivesHierarchyChanges()
    {
        var original=new GameObject("Original entity");var parent=new GameObject("Events group");var restored=new GameObject("Reloaded entity");
        try
        {
            var identity=NightShiftJanitor.Save.PersistentWorldObject.EnsureIdentity(original);
            string id=identity.StableId;string json=JsonUtility.ToJson(identity);
            original.transform.SetParent(parent.transform,true);
            var loaded=restored.AddComponent<NightShiftJanitor.Save.PersistentWorldObject>();
            JsonUtility.FromJsonOverwrite(json,loaded);
            Assert.That(NightShiftJanitor.Save.PersistentWorldObject.EnsureIdentity(restored).StableId,Is.EqualTo(id));
            Assert.That(NightShiftJanitor.Save.PersistentWorldObject.EnsureIdentity(original).StableId,Is.EqualTo(id));
        }
        finally{UnityEngine.Object.DestroyImmediate(original);UnityEngine.Object.DestroyImmediate(parent);UnityEngine.Object.DestroyImmediate(restored);}
    }

    [Test]
    public void EntityControllersAreGroupedUnderEvents()
    {
        var scene=EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        var components=scene.GetRootGameObjects().SelectMany(root=>root.GetComponentsInChildren<MonoBehaviour>(true)).Where(item=>item).ToArray();
        var expected=new Dictionary<string,string>{{"SmillyChaseEncounter","The Thing"},{"SmillyFirstEntryEncounter","Smilly"},{"MarceLittleGame","Marce"},{"MarceClassroomEncounter","Marce"},{"WeepingAngelEncounter","Snatcher"},{"SnatcherPowerOutage","Snatcher"}};
        foreach(var pair in expected)
        {
            var controller=components.Single(item=>item.GetType().Name==pair.Key);
            Assert.That(controller.transform.parent.name,Is.EqualTo(pair.Value),pair.Key);
            Assert.That(controller.transform.parent.parent.name,Is.EqualTo("Entities"));
            Assert.That(controller.transform.parent.parent.parent.name.Trim(),Is.EqualTo("Events"));
        }
        var identities=components.OfType<NightShiftJanitor.Save.PersistentWorldObject>().ToArray();
        Assert.That(identities.All(item=>!string.IsNullOrEmpty(item.StableId)),Is.True);
        Assert.That(identities.Select(item=>item.StableId).Distinct().Count(),Is.EqualTo(identities.Length));
    }

    [SetUp]
    public void SetUp()
    {
        saveService = new FakeSaveService();
        SaveManager.SetSaveService(saveService);
    }

    [TearDown]
    public void TearDown()
    {
        SaveManager.UseDefaultSaveService();
    }

    [UnityTearDown]
    public IEnumerator LeavePlayMode()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator QuitWithoutSavingAsksFirstThenReturnsWithoutWritingASave()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        saveService = new FakeSaveService();
        SaveManager.SetSaveService(saveService);
        const string scenePath = "Assets/Scenes/MainScene.unity";
        SceneManager.LoadScene(scenePath);
        for (int frame = 0; frame < 3; frame++) yield return null;
        DayBootstrapper bootstrapper = UnityEngine.Object.FindFirstObjectByType<DayBootstrapper>();
        Assert.That(bootstrapper.BeginNewGame(out string error), Is.True, error);
        yield return null;

        for (int cycle = 0; cycle < 2; cycle++)
        {
            if (cycle == 1)
            {
                Assert.That(bootstrapper.BeginNewGame(out error), Is.True, error);
                Assert.That(PlayerDataManager.Instance.TrySaveDayCheckpoint(2, false, out error), Is.True, error);
                DayBootstrapper.ContinueGameplayAfterSceneReload();
                SceneManager.LoadScene(scenePath);
                for (int frame = 0; frame < 3; frame++) yield return null;
                bootstrapper = UnityEngine.Object.FindFirstObjectByType<DayBootstrapper>();
                Assert.That(bootstrapper.CurrentDay, Is.EqualTo(2));
            }
            bootstrapper.PauseGameplay();
            string[] savesBeforeReturn = SaveManager.GetSaveSlots().Select(slot => slot.SaveId).ToArray();
            MenuScreenController menu = UnityEngine.Object.FindFirstObjectByType<MenuScreenController>();
            Transform pause = menu.GetComponentsInChildren<Transform>(true).Single(item => item.name == "PausePanel");
            Button returnButton = pause.GetComponentsInChildren<Button>(true).Single(button => IsQuitWithoutSaving(button));
            returnButton.onClick.Invoke();
            yield return null;
            Assert.That(bootstrapper.IsGameplayActive, Is.True, "Quitting without saving asks first.");
            Transform dialog = menu.GetComponentsInChildren<Transform>(true).Single(item => item.name == "ConfirmationDialog");
            dialog.GetComponentsInChildren<Button>(true).Single(button => IsConfirmQuit(button)).onClick.Invoke();
            for (int frame = 0; frame < 3; frame++) yield return null;
            bootstrapper = UnityEngine.Object.FindFirstObjectByType<DayBootstrapper>();
            Assert.That(bootstrapper.IsGameplayActive, Is.False, "Confirming reaches the main menu.");
            Assert.That(SaveManager.GetSaveSlots().Select(slot => slot.SaveId).ToArray(), Is.EqualTo(savesBeforeReturn),
                "Quitting without saving must not write or prune any history entry, even when all three slots are full.");
        }
        yield return new ExitPlayMode();
    }

    private static bool IsQuitWithoutSaving(Button button) => HasLabel(button, "VỀ MÀN HÌNH CHÍNH", "QUIT TO MAIN MENU");

    private static bool IsConfirmQuit(Button button) => HasLabel(button, "THOÁT", "QUIT");

    private static bool HasLabel(Button button, string vietnamese, string english)
    {
        string text = button.GetComponentInChildren<Text>(true)?.text?.ToUpperInvariant();
        return text == vietnamese || text == english;
    }

    [Test]
    public void Save_OverwritesTheAutosaveAndRecordsTheKind()
    {
        Assert.That(SaveManager.Save(CreateData(2, 0, 0), SaveKind.DayStart), Is.True);
        Assert.That(SaveManager.Save(CreateData(2, 0, 0), SaveKind.Interval), Is.True);
        Assert.That(SaveManager.Save(CreateData(3, 0, 0), SaveKind.Suspend), Is.True);

        SaveSlotInfo autosave = SaveManager.GetSaveSlots().Single();
        Assert.That(autosave.SaveId, Is.EqualTo(SaveManager.AutosaveId));
        Assert.That(autosave.IsAutosave, Is.True);
        Assert.That(autosave.Kind, Is.EqualTo(SaveKind.Suspend));
        Assert.That(autosave.Day, Is.EqualTo(3));
        Assert.That(saveService.ListSaveIds(), Is.EquivalentTo(new[] { SaveManager.AutosaveId }), "no staging file is left behind");
    }

    [Test]
    public void GetSlotLayout_AlwaysHasTheAutosaveAndThreePlayerSlots()
    {
        SaveSlotInfo[] empty = SaveManager.GetSlotLayout();
        Assert.That(empty, Has.Length.EqualTo(SaveManager.ManualSlotCount + 1));
        Assert.That(empty, Is.All.Null);

        SaveManager.Save(CreateData(3, 0, 0), SaveKind.ShiftStart);
        Assert.That(SaveManager.SaveToSlot(CreateData(3, 10, 20), 2), Is.True);

        SaveSlotInfo[] layout = SaveManager.GetSlotLayout();
        Assert.That(layout[0].SaveId, Is.EqualTo(SaveManager.AutosaveId));
        Assert.That(layout[0].Kind, Is.EqualTo(SaveKind.ShiftStart));
        Assert.That(layout[1], Is.Null);
        Assert.That(layout[2].SaveId, Is.EqualTo(SaveManager.ManualSlotId(2)));
        Assert.That(layout[2].Slot, Is.EqualTo(2));
        Assert.That(layout[2].Kind, Is.EqualTo(SaveKind.Manual));
        Assert.That(layout[3], Is.Null);
    }

    [Test]
    public void SaveToSlot_KeepsPlayerSlotsApartFromTheAutosave()
    {
        for (int slot = 1; slot <= SaveManager.ManualSlotCount; slot++)
            Assert.That(SaveManager.SaveToSlot(CreateData(slot, 0, 0), slot), Is.True);
        SaveManager.Save(CreateData(4, 0, 0), SaveKind.DayStart);
        SaveManager.Save(CreateData(5, 0, 0), SaveKind.Interval);
        Assert.That(SaveManager.GetSlotLayout().Select(slot => slot.Day), Is.EqualTo(new[] { 5, 1, 2, 3 }));

        Assert.That(SaveManager.SaveToSlot(CreateData(6, 0, 0), 2), Is.True, "a player slot is overwritten");
        Assert.That(SaveManager.GetSlotLayout().Select(slot => slot.Day), Is.EqualTo(new[] { 5, 1, 6, 3 }));

        LogAssert.Expect(LogType.Error, new Regex("There is no save slot 0"));
        Assert.That(SaveManager.SaveToSlot(CreateData(7, 0, 0), 0), Is.False, "the autosave is not a player slot");
        LogAssert.Expect(LogType.Error, new Regex("There is no save slot 4"));
        Assert.That(SaveManager.SaveToSlot(CreateData(7, 0, 0), 4), Is.False);

        Assert.That(SaveManager.Delete(SaveManager.ManualSlotId(2)), Is.True);
        Assert.That(SaveManager.Delete(SaveManager.ManualSlotId(2)), Is.False, "already gone");
        Assert.That(SaveManager.GetSlotLayout()[2], Is.Null);
        Assert.That(SaveManager.KindOf("missing"), Is.EqualTo(SaveKind.Legacy));
    }

    [Test]
    public void OlderSnapshotsWithoutAKindReadAsLegacy()
    {
        saveService.AddSnapshot("save_before_kinds", CreateData(2, 0, 0), 100);
        Assert.That(SaveManager.GetSaveSlots().Single().Kind, Is.EqualTo(SaveKind.Legacy));
    }

    [Test]
    public void Load_ReadsSelectedCurrentVersionSnapshot()
    {
        saveService.AddSnapshot("save_day_2", CreateData(2, 35, 70), 100);

        PlayerSaveData data = SaveManager.Load("save_day_2");

        Assert.That(data.saveVersion, Is.EqualTo(PlayerSaveData.CurrentSaveVersion));
        Assert.That(data.run.currentDay, Is.EqualTo(2));
        Assert.That(data.stress.currentStress, Is.EqualTo(35));
        Assert.That(data.economy.money, Is.EqualTo(70));
    }

    [Test]
    public void Load_MigratesVersionOneValuesToFreshDayCheckpoint()
    {
        const string legacy = "{\"savedAtUtcTicks\":100,\"data\":{\"saveVersion\":1,\"run\":{\"currentDay\":3},\"stress\":{\"currentStress\":42},\"economy\":{\"money\":125}}}";
        saveService.AddJson("save_v1", legacy);

        PlayerSaveData data = SaveManager.Load("save_v1");

        Assert.That(data.saveVersion, Is.EqualTo(3));
        Assert.That(data.run.currentDay, Is.EqualTo(3));
        Assert.That(data.stress.currentStress, Is.EqualTo(42));
        Assert.That(data.economy.money, Is.EqualTo(125));
        Assert.That(data.gameplay.hasResumeState, Is.False);
        Assert.That(SaveManager.GetSaveSlots()[0].SourceVersion, Is.EqualTo(1));
    }

    [Test]
    public void Load_NormalizesMissingNestedData()
    {
        saveService.AddJson("save_missing_data", "{\"savedAtUtcTicks\":100,\"data\":{\"saveVersion\":1}}");

        PlayerSaveData data = SaveManager.Load("save_missing_data");

        Assert.That(data.run.currentDay, Is.EqualTo(1));
        Assert.That(data.stress.currentStress, Is.EqualTo(0));
        Assert.That(data.economy.money, Is.EqualTo(0));
    }

    [Test]
    public void Load_RejectsFutureVersion()
    {
        saveService.AddJson("save_future", "{\"savedAtUtcTicks\":100,\"data\":{\"saveVersion\":4}}");

        Assert.That(SaveManager.Load("save_future"), Is.Null);
    }

    [Test]
    public void Load_ReturnsNullWhenSelectedSaveIsMissing()
    {
        Assert.That(SaveManager.Load("missing"), Is.Null);
    }

    [Test]
    public void Load_RejectsOlderVersionWithoutMigrationRule()
    {
        saveService.AddJson("save_old", "{\"savedAtUtcTicks\":100,\"data\":{\"saveVersion\":0}}");

        Assert.That(SaveManager.Load("save_old"), Is.Null);
    }

    [Test]
    public void GetSaveSlots_IgnoresCorruptJson()
    {
        saveService.AddJson("save_broken", "{not json}");

        Assert.That(SaveManager.GetSaveSlots(), Is.Empty);
    }

    [Test]
    public void GetSlotLayout_MovesOldHistoryIntoTheSlotsNewestFirst()
    {
        saveService.AddSnapshot("save_day_1", CreateData(1, 0, 0), 100);
        saveService.AddSnapshot("save_day_4", CreateData(4, 0, 0), 400);
        saveService.AddSnapshot("save_day_2", CreateData(2, 0, 0), 200);
        saveService.AddSnapshot("save_day_5", CreateData(5, 0, 0), 500);
        saveService.AddSnapshot("save_day_3", CreateData(3, 0, 0), 300);

        SaveSlotInfo[] layout = SaveManager.GetSlotLayout();

        Assert.That(layout.Select(slot => slot.Day), Is.EqualTo(new[] { 5, 4, 3, 2 }), "the newest becomes the autosave");
        Assert.That(layout[0].SourceVersion, Is.EqualTo(PlayerSaveData.CurrentSaveVersion));
        Assert.That(saveService.Exists("save_day_5"), Is.False, "moved files are removed");
        Assert.That(saveService.Exists("save_day_1"), Is.True, "a save with no free slot is never deleted");
        Assert.That(SaveManager.GetSlotLayout().Select(slot => slot.Day), Is.EqualTo(new[] { 5, 4, 3, 2 }), "moving happens once");
    }

    [Test]
    public void Save_WritesPrettyVersionThreeSnapshotWithFiveProgressSlots()
    {
        Assert.That(SaveManager.Save(new PlayerSaveData()), Is.True);

        string saveId = SaveManager.GetSaveSlots()[0].SaveId;
        string json = saveService.Load(saveId);

        Assert.That(saveId, Is.EqualTo(SaveManager.AutosaveId));
        Assert.That(json, Does.Contain("\n"));
        Assert.That(json, Does.Contain("\"saveVersion\": 3"));
        Assert.That(SaveManager.Load(saveId).run.dailyMissionProgress, Has.Length.EqualTo(5));
        Assert.That(json, Does.Contain("\"savedAtUtcTicks\":"));
    }

    [Test]
    public void Load_MigratesVersionTwoAndNormalizesFiveDayProgress()
    {
        const string legacy = "{\"savedAtUtcTicks\":100,\"data\":{\"saveVersion\":2,\"run\":{\"currentDay\":2,\"dailyMissionProgress\":[0.5,2,-1,NaN]}}}";
        saveService.AddJson("save_v2", legacy.Replace("NaN", "0"));

        PlayerSaveData data = SaveManager.Load("save_v2");

        Assert.That(data.saveVersion, Is.EqualTo(3));
        Assert.That(data.run.currentDay, Is.EqualTo(2));
        Assert.That(data.run.dailyMissionProgress, Is.EqualTo(new[] { 0.5f, 1f, 0f, 0f, 0f }));
    }

    [Test]
    public void GetSaveSlots_ImportsExistingVersionOneSave()
    {
        saveService.AddLegacy(CreateData(3, 45, 999999), 500);

        SaveSlotInfo[] saveSlots = SaveManager.GetSaveSlots();

        Assert.That(saveSlots, Has.Length.EqualTo(1));
        Assert.That(saveService.Exists(JsonFileSaveService.LegacySaveId), Is.False);
        Assert.That(SaveManager.Load(saveSlots[0].SaveId).economy.money, Is.EqualTo(999999));
    }

    [Test]
    public void SavedSessionIsAvailableForEverySuccessfulSavePath()
    {
        GameObject host = new GameObject("SavedSessionTest");
        host.SetActive(false);
        try
        {
            PlayerDataManager manager = host.AddComponent<PlayerDataManager>();
            Assert.That(manager.HasSavedSession, Is.False);
            Assert.That(manager.TryNewGame(out _), Is.True);
            Assert.That(manager.HasSavedSession, Is.True);
            Assert.That(manager.TrySaveDayCheckpoint(2, false, out _), Is.True);
            Assert.That(manager.HasSavedSession, Is.True);
            manager.Data.economy.money = 20;
            Assert.That(manager.HasSavedSession, Is.True, "Returning uses the existing save without autosaving later changes.");
            Assert.That(manager.SaveGame(), Is.True);
            Assert.That(manager.HasSavedSession, Is.True);
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
    }

    [Test]
    public void FailedFirstSaveAndCancelledRestoreDoNotEnableDirectReturn()
    {
        GameObject host = new GameObject("FailedSessionTest");
        host.SetActive(false);
        try
        {
            PlayerDataManager manager = host.AddComponent<PlayerDataManager>();
            saveService.FailWrites = true;
            LogAssert.Expect(LogType.Error, new Regex("Failed to write save file:"));
            Assert.That(manager.TryNewGame(out _), Is.False);
            Assert.That(manager.HasSavedSession, Is.False);
            saveService.FailWrites = false;
            saveService.AddSnapshot("saved", CreateData(2, 0, 0), 100);
            Assert.That(manager.TryLoadGame("saved", out _), Is.True);
            manager.CancelPendingRestore();
            Assert.That(manager.HasSavedSession, Is.False);
            Assert.That(manager.TryLoadGame("saved", out _), Is.True);
            manager.CompletePendingRestore();
            Assert.That(manager.HasSavedSession, Is.True);
        }
        finally { UnityEngine.Object.DestroyImmediate(host); }
    }

    private static PlayerSaveData CreateData(int day, int stress, int money)
    {
        return new PlayerSaveData
        {
            run = new RunSaveData { currentDay = day },
            stress = new StressSaveData { currentStress = stress },
            economy = new EconomySaveData { money = money }
        };
    }

    private sealed class FakeSaveService : ISaveService
    {
        public bool FailWrites;
        private readonly Dictionary<string, string> jsonBySaveId = new Dictionary<string, string>();
        private readonly Dictionary<string, long> writeTicksBySaveId = new Dictionary<string, long>();

        public void Save(string saveId, string json)
        {
            if (FailWrites) throw new System.IO.IOException("Simulated write failure");
            jsonBySaveId[saveId] = json;
            writeTicksBySaveId[saveId] = DateTime.UtcNow.Ticks;
        }

        public string Load(string saveId)
        {
            return jsonBySaveId[saveId];
        }

        public string[] ListSaveIds()
        {
            List<string> saveIds = new List<string>();

            foreach (string saveId in jsonBySaveId.Keys)
            {
                if (saveId != JsonFileSaveService.LegacySaveId)
                {
                    saveIds.Add(saveId);
                }
            }

            return saveIds.ToArray();
        }

        public bool Exists(string saveId)
        {
            return jsonBySaveId.ContainsKey(saveId);
        }

        public long GetLastWriteTimeUtcTicks(string saveId)
        {
            return writeTicksBySaveId[saveId];
        }

        public void Delete(string saveId)
        {
            jsonBySaveId.Remove(saveId);
            writeTicksBySaveId.Remove(saveId);
        }

        public void AddSnapshot(string saveId, PlayerSaveData data, long savedAtUtcTicks)
        {
            AddJson(saveId, JsonUtility.ToJson(new SaveSnapshot
            {
                savedAtUtcTicks = savedAtUtcTicks,
                data = data
            }));
        }

        public void AddJson(string saveId, string json)
        {
            jsonBySaveId[saveId] = json;
            writeTicksBySaveId[saveId] = DateTime.UtcNow.Ticks;
        }

        public void AddLegacy(PlayerSaveData data, long savedAtUtcTicks)
        {
            jsonBySaveId[JsonFileSaveService.LegacySaveId] = JsonUtility.ToJson(data);
            writeTicksBySaveId[JsonFileSaveService.LegacySaveId] = savedAtUtcTicks;
        }
    }
}
