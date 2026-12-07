using System;
using System.Collections.Generic;
using UnityEngine;

public static class SaveManager
{
    public const int MaximumSaveCount = 3;

    private const string SaveIdPrefix = "save_";
    private static ISaveService saveService = new JsonFileSaveService();

    public static event Action BeforeSave;
    public static event Action SaveCompleted;
    public static event Action SaveFailed;
    public static event Action LoadCompleted;
    public static event Action LoadFailed;

    public static bool Save(PlayerSaveData data) => Save(data, SaveKind.Legacy);

    /// <summary>
    /// Writes a new snapshot, reads it back to make sure it can be loaded (a bad write is removed and reported as a
    /// failure, so the previous saves stay the newest ones), keeps one suspend save at most, and trims the history.
    /// </summary>
    public static bool Save(PlayerSaveData data, SaveKind kind)
    {
        if (data == null)
        {
            Debug.LogError("Cannot save player data because it is null.");
            SaveFailed?.Invoke();
            return false;
        }

        try
        {
            ImportLegacySaveIfNeeded();
            PlayerSaveData candidate = JsonUtility.FromJson<PlayerSaveData>(JsonUtility.ToJson(data));
            if (candidate == null) throw new InvalidOperationException("Save data could not be copied.");
            Normalize(candidate);
            BeforeSave?.Invoke();
            SaveSnapshot snapshot = new SaveSnapshot
            {
                savedAtUtcTicks = GetNextTimestamp(),
                sourceVersion = PlayerSaveData.CurrentSaveVersion,
                kind = (int)kind,
                data = candidate
            };

            string saveId = CreateSaveId();
            saveService.Save(saveId, JsonUtility.ToJson(snapshot, true));
            if (!TryLoadSnapshot(saveId, out _))
            {
                TryDelete(saveId);
                throw new InvalidOperationException("The written save could not be read back.");
            }
            if (kind == SaveKind.Suspend)
                foreach (SaveSlotInfo slot in GetSaveSlots())
                    if (slot.Kind == SaveKind.Suspend && slot.SaveId != saveId) TryDelete(slot.SaveId);
            TrimHistory();
            SaveCompleted?.Invoke();
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError($"Failed to write save file: {exception.Message}");
            SaveFailed?.Invoke();
            return false;
        }
    }

    public static PlayerSaveData Load(string saveId)
    {
        try
        {
            ImportLegacySaveIfNeeded();

            if (string.IsNullOrWhiteSpace(saveId) || !saveService.Exists(saveId))
            {
                LoadFailed?.Invoke();
                return null;
            }

            if (!TryLoadSnapshot(saveId, out SaveSnapshot snapshot))
            {
                LoadFailed?.Invoke();
                return null;
            }

            LoadCompleted?.Invoke();
            return snapshot.data;
        }
        catch (Exception exception)
        {
            Debug.LogError($"Failed to load save file: {exception.Message}");
            LoadFailed?.Invoke();
            return null;
        }
    }

    /// <summary>The kind of a save, or Legacy when it cannot be read.</summary>
    public static SaveKind KindOf(string saveId)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(saveId) && saveService.Exists(saveId) && TryLoadSnapshot(saveId, out SaveSnapshot snapshot)
                ? (SaveKind)snapshot.kind : SaveKind.Legacy;
        }
        catch (Exception)
        {
            return SaveKind.Legacy;
        }
    }

    /// <summary>Removes one save (a suspend save once it has been loaded).</summary>
    public static bool Delete(string saveId) => TryDelete(saveId);

    private static bool TryDelete(string saveId)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(saveId) || !saveService.Exists(saveId)) return false;
            saveService.Delete(saveId);
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError($"Failed to delete save '{saveId}': {exception.Message}");
            return false;
        }
    }

    public static bool HasSave()
    {
        try
        {
            return GetSaveSlots().Length > 0;
        }
        catch (Exception exception)
        {
            Debug.LogError($"Failed to check save file: {exception.Message}");
            return false;
        }
    }

    public static SaveSlotInfo[] GetSaveSlots()
    {
        try
        {
            ImportLegacySaveIfNeeded();

            List<SaveSlotInfo> saveSlots = new List<SaveSlotInfo>();

            foreach (string saveId in saveService.ListSaveIds())
            {
                if (TryLoadSnapshot(saveId, out SaveSnapshot snapshot))
                {
                    saveSlots.Add(new SaveSlotInfo(saveId, snapshot.savedAtUtcTicks, snapshot.data, snapshot.sourceVersion, (SaveKind)snapshot.kind));
                }
            }

            saveSlots.Sort((left, right) =>
            {
                int timeComparison = right.SavedAtUtcTicks.CompareTo(left.SavedAtUtcTicks);
                return timeComparison != 0
                    ? timeComparison
                    : string.CompareOrdinal(right.SaveId, left.SaveId);
            });

            return saveSlots.ToArray();
        }
        catch (Exception exception)
        {
            Debug.LogError($"Failed to list save files: {exception.Message}");
            return new SaveSlotInfo[0];
        }
    }

    public static bool TryGetSaveSlots(out SaveSlotInfo[] slots, out string error)
    {
        try
        {
            ImportLegacySaveIfNeeded();
            List<SaveSlotInfo> result = new List<SaveSlotInfo>();
            foreach (string id in saveService.ListSaveIds())
            {
                if (TryLoadSnapshot(id, out SaveSnapshot snapshot))
                    result.Add(new SaveSlotInfo(id, snapshot.savedAtUtcTicks, snapshot.data, snapshot.sourceVersion, (SaveKind)snapshot.kind));
            }
            result.Sort((left, right) => right.SavedAtUtcTicks.CompareTo(left.SavedAtUtcTicks));
            slots = result.ToArray();
            error = null;
            return true;
        }
        catch (Exception exception)
        {
            slots = Array.Empty<SaveSlotInfo>();
            error = exception.Message;
            return false;
        }
    }

    public static bool DeleteAllSaves()
    {
        try
        {
            foreach (string saveId in saveService.ListSaveIds())
            {
                saveService.Delete(saveId);
            }

            saveService.Delete(JsonFileSaveService.LegacySaveId);
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogError($"Failed to delete save files: {exception.Message}");
            return false;
        }
    }

    public static void SetSaveService(ISaveService service)
    {
        saveService = service ?? throw new ArgumentNullException(nameof(service));
    }

    public static void UseDefaultSaveService()
    {
        saveService = new JsonFileSaveService();
    }

    private static void Normalize(PlayerSaveData data)
    {
        data.saveVersion = PlayerSaveData.CurrentSaveVersion;
        data.run ??= new RunSaveData();
        NormalizeDailyMissionProgress(data.run);
        data.stress ??= new StressSaveData();
        data.stress.cooldowns ??= new List<StressCooldownSaveData>();
        data.economy ??= new EconomySaveData();
        data.gameplay ??= new GameplaySaveData();
        data.gameplay.player ??= new PlayerRuntimeSaveData();
        data.gameplay.clock ??= new GameplayClockSaveData();
        data.gameplay.inventory ??= new GameplayInventorySaveData();
        data.gameplay.mission ??= new GameplayMissionSaveData();
        data.gameplay.effects ??= new GameplayEffectSaveData();
        data.gameplay.abnormal ??= new GameplayAbnormalSaveData();
        data.gameplay.world ??= new GameplayWorldSaveData();
        data.gameplay.abnormal.events ??= new List<AbnormalEventSaveData>();
        data.gameplay.abnormal.recentEventIds ??= new List<string>();
        data.gameplay.abnormal.consumedEncounterIds ??= new List<string>();
        data.gameplay.world.removedObjectIds ??= new List<string>();
        data.gameplay.world.lightSwitches ??= new List<WorldSwitchSaveData>();
        data.gameplay.world.runtimeItems ??= new List<RuntimeWorldItemSaveData>();
        data.gameplay.world.stains ??= new List<BleedingStainSaveData>();
        data.gameplay.world.elevators ??= new List<ElevatorSaveData>();
        data.gameplay.world.teleporters ??= new List<ElevatorTeleporterSaveData>();
        data.gameplay.world.smillyEncounters ??= new List<SmillyEncounterSaveData>();
        data.gameplay.world.marceGames ??= new List<MarceGameSaveData>();
    }

    private static void ImportLegacySaveIfNeeded()
    {
        if (!saveService.Exists(JsonFileSaveService.LegacySaveId))
        {
            return;
        }

        try
        {
            string json = saveService.Load(JsonFileSaveService.LegacySaveId);
            PlayerSaveData data = JsonUtility.FromJson<PlayerSaveData>(json);

            int sourceVersion = data != null ? data.saveVersion : 0;
            if (data == null || !Migrate(data))
            {
                Debug.LogWarning("Legacy save.json is empty, corrupt, or has an unsupported save version. It was not imported.");
                return;
            }

            Normalize(data);
            long savedAtUtcTicks = saveService.GetLastWriteTimeUtcTicks(JsonFileSaveService.LegacySaveId);
            SaveSnapshot snapshot = new SaveSnapshot
            {
                savedAtUtcTicks = savedAtUtcTicks,
                sourceVersion = sourceVersion,
                data = data
            };

            saveService.Save(CreateSaveId(), JsonUtility.ToJson(snapshot, true));
            saveService.Delete(JsonFileSaveService.LegacySaveId);
            TrimHistory();
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"Failed to import legacy save.json: {exception.Message}");
        }
    }

    private static bool TryLoadSnapshot(string saveId, out SaveSnapshot snapshot)
    {
        snapshot = null;

        try
        {
            string json = saveService.Load(saveId);

            if (string.IsNullOrWhiteSpace(json))
            {
                Debug.LogWarning($"Save '{saveId}' is empty.");
                return false;
            }

            snapshot = JsonUtility.FromJson<SaveSnapshot>(json);

            if (snapshot == null || snapshot.data == null)
            {
                Debug.LogWarning($"Save '{saveId}' contains no player data.");
                return false;
            }

            int sourceVersion = snapshot.sourceVersion > 0 ? snapshot.sourceVersion : snapshot.data.saveVersion;
            if (!Migrate(snapshot.data))
            {
                return false;
            }

            snapshot.sourceVersion = sourceVersion;

            Normalize(snapshot.data);
            return true;
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"Failed to read save '{saveId}': {exception.Message}");
            return false;
        }
    }

    private static string CreateSaveId()
    {
        string saveId;

        do
        {
            saveId = SaveIdPrefix + DateTime.Now.ToString("yyyyMMdd_HHmm") + "_" +
                Guid.NewGuid().ToString("N").Substring(0, 4);
        }
        while (saveService.Exists(saveId));

        return saveId;
    }

    private static bool Migrate(PlayerSaveData data)
    {
        if (data.saveVersion == PlayerSaveData.CurrentSaveVersion)
        {
            return true;
        }

        if (data.saveVersion > PlayerSaveData.CurrentSaveVersion)
        {
            Debug.LogWarning($"Save version {data.saveVersion} is newer than the supported version.");
            return false;
        }

        if (data.saveVersion == 1)
        {
            data.gameplay = new GameplaySaveData();
            data.run ??= new RunSaveData();
            data.stress ??= new StressSaveData();
            data.economy ??= new EconomySaveData();
            data.saveVersion = PlayerSaveData.CurrentSaveVersion;
            return true;
        }

        if (data.saveVersion == 2)
        {
            data.run ??= new RunSaveData();
            data.run.dailyMissionProgress ??= new float[5];
            data.saveVersion = PlayerSaveData.CurrentSaveVersion;
            return true;
        }

        Debug.LogWarning($"No migration is available from save version {data.saveVersion}.");
        return false;
    }

    private static void NormalizeDailyMissionProgress(RunSaveData run)
    {
        float[] source = run.dailyMissionProgress;
        var normalized = new float[5];
        if (source != null)
        {
            for (int i = 0; i < Math.Min(source.Length, normalized.Length); i++)
            {
                float value = source[i];
                normalized[i] = float.IsNaN(value) || float.IsInfinity(value) ? 0f : Mathf.Clamp01(value);
            }
        }
        run.dailyMissionProgress = normalized;
    }

    private static long GetNextTimestamp()
    {
        long latest = 0;
        foreach (string id in saveService.ListSaveIds())
        {
            try
            {
                if (TryLoadSnapshot(id, out SaveSnapshot snapshot))
                {
                    latest = Math.Max(latest, snapshot.savedAtUtcTicks);
                }
            }
            catch
            {
                // A malformed or unreadable old slot does not prevent a new snapshot.
            }
        }

        return Math.Max(DateTime.UtcNow.Ticks, latest + 1);
    }

    private static void TrimHistory()
    {
        SaveSlotInfo[] saveSlots = GetSaveSlots();

        for (int index = MaximumSaveCount; index < saveSlots.Length; index++)
        {
            try
            {
                saveService.Delete(saveSlots[index].SaveId);
            }
            catch (Exception exception)
            {
                Debug.LogError($"Failed to delete old save '{saveSlots[index].SaveId}': {exception.Message}");
            }
        }
    }
}
