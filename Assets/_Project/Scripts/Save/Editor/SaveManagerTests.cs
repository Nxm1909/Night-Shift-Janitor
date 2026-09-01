using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

public sealed class SaveManagerTests
{
    private FakeSaveService saveService;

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

    [Test]
    public void Load_ReadsSelectedVersionOneSnapshot()
    {
        saveService.AddSnapshot("save_day_2", CreateData(2, 35, 70), 100);

        PlayerSaveData data = SaveManager.Load("save_day_2");

        Assert.That(data.saveVersion, Is.EqualTo(PlayerSaveData.CurrentSaveVersion));
        Assert.That(data.run.currentDay, Is.EqualTo(2));
        Assert.That(data.stress.currentStress, Is.EqualTo(35));
        Assert.That(data.economy.money, Is.EqualTo(70));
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
        saveService.AddJson("save_future", "{\"savedAtUtcTicks\":100,\"data\":{\"saveVersion\":2}}");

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
    public void GetSaveSlots_SortsNewestSnapshotFirst()
    {
        saveService.AddSnapshot("save_old", CreateData(1, 0, 0), 100);
        saveService.AddSnapshot("save_new", CreateData(2, 0, 0), 200);

        SaveSlotInfo[] saveSlots = SaveManager.GetSaveSlots();

        Assert.That(saveSlots[0].SaveId, Is.EqualTo("save_new"));
        Assert.That(saveSlots[1].SaveId, Is.EqualTo("save_old"));
    }

    [Test]
    public void Save_WritesPrettyVersionOneSnapshot()
    {
        Assert.That(SaveManager.Save(new PlayerSaveData()), Is.True);

        string saveId = SaveManager.GetSaveSlots()[0].SaveId;
        string json = saveService.Load(saveId);

        Assert.That(saveId, Does.Match("^save_\\d{8}_\\d{4}_[a-f0-9]{4}$"));
        Assert.That(json, Does.Contain("\n"));
        Assert.That(json, Does.Contain("\"saveVersion\": 1"));
        Assert.That(json, Does.Contain("\"savedAtUtcTicks\":"));
    }

    [Test]
    public void Save_KeepsOnlyThreeMostRecentSnapshots()
    {
        SaveManager.Save(CreateData(1, 0, 0));
        SaveManager.Save(CreateData(2, 0, 0));
        SaveManager.Save(CreateData(3, 0, 0));
        SaveManager.Save(CreateData(4, 0, 0));

        SaveSlotInfo[] saveSlots = SaveManager.GetSaveSlots();
        List<int> days = new List<int>();

        foreach (SaveSlotInfo saveSlot in saveSlots)
        {
            days.Add(SaveManager.Load(saveSlot.SaveId).run.currentDay);
        }

        CollectionAssert.AreEquivalent(new[] { 2, 3, 4 }, days);
        Assert.That(saveSlots, Has.Length.EqualTo(SaveManager.MaximumSaveCount));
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
        private readonly Dictionary<string, string> jsonBySaveId = new Dictionary<string, string>();
        private readonly Dictionary<string, long> writeTicksBySaveId = new Dictionary<string, long>();

        public void Save(string saveId, string json)
        {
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
