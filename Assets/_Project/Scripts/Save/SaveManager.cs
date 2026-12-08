using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Save slots, like most PC games: one autosave slot that the game overwrites by itself (start of the day, start of
/// the shift, every few minutes of quiet play, "Lưu và thoát") and three slots the player saves into from the pause
/// menu. Every write goes to a staging file first and is read back before it replaces the slot, so a failed write
/// never damages the save that was there. Saves from the older history layout ("save_*") move into the slots once:
/// the newest becomes the autosave, the next ones fill the empty player slots.
/// </summary>
public static class SaveManager
{
    public const string AutosaveId = "autosave";
    public const int ManualSlotCount = 3;

    private const string SaveIdPrefix = "save_";
    private const string ManualSlotPrefix = "slot_";
    private const string StagingSuffix = "_writing";
    private static ISaveService saveService = new JsonFileSaveService();

    public static event Action BeforeSave;
    public static event Action SaveCompleted;
    /// <summary>After a save is written and read back, with why it was made (the HUD shows autosaves).</summary>
    public static event Action<SaveKind> SavedAs;
    public static event Action SaveFailed;
    public static event Action LoadCompleted;
    public static event Action LoadFailed;

    /// <summary>The id of player slot 1..<see cref="ManualSlotCount"/>.</summary>
    public static string ManualSlotId(int slot) => ManualSlotPrefix + slot;

    /// <summary>0 for the autosave, 1..3 for the player slots, -1 for anything else.</summary>
    public static int SlotOf(string saveId)
    {
        if (saveId == AutosaveId) return 0;
        for (int slot = 1; slot <= ManualSlotCount; slot++)
            if (saveId == ManualSlotId(slot)) return slot;
        return -1;
    }

    /// <summary>Writes the autosave slot.</summary>
    public static bool Save(PlayerSaveData data) => Save(data, SaveKind.Legacy);

    /// <summary>Writes the autosave slot (any kind but <see cref="SaveKind.Manual"/>).</summary>
    public static bool Save(PlayerSaveData data, SaveKind kind) =>
        WriteSlot(AutosaveId, data, kind == SaveKind.Manual ? SaveKind.Legacy : kind);

    /// <summary>Writes player slot 1..3.</summary>
    public static bool SaveToSlot(PlayerSaveData data, int slot)
    {
        if (slot < 1 || slot > ManualSlotCount)
        {
            Debug.LogError($"There is no save slot {slot}.");
            SaveFailed?.Invoke();
            return false;
        }
        return WriteSlot(ManualSlotId(slot), data, SaveKind.Manual);
    }

    private static bool WriteSlot(string saveId, PlayerSaveData data, SaveKind kind)
    {
        if (data == null)
        {
            Debug.LogError("Cannot save player data because it is null.");
            SaveFailed?.Invoke();
            return false;
        }

        string staging = saveId + StagingSuffix;
        try
        {
            ImportLegacySaveIfNeeded();
            MoveHistoryIntoSlots();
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

            string json = JsonUtility.ToJson(snapshot, true);
            saveService.Save(staging, json);
            if (!TryLoadSnapshot(staging, out _)) throw new InvalidOperationException("The written save could not be read back.");
            saveService.Save(saveId, json);
            TryDelete(staging);
            SaveCompleted?.Invoke();
            SavedAs?.Invoke(kind);
            return true;
        }
        catch (Exception exception)
        {
            TryDelete(staging);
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

    /// <summary>Removes one save.</summary>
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

    /// <summary>The slots that hold a save, autosave first, then player slots 1..3.</summary>
    public static SaveSlotInfo[] GetSaveSlots()
    {
        if (TryGetSaveSlots(out SaveSlotInfo[] slots, out string error)) return slots;
        Debug.LogError($"Failed to list save files: {error}");
        return new SaveSlotInfo[0];
    }

    public static bool TryGetSaveSlots(out SaveSlotInfo[] slots, out string error)
    {
        try
        {
            slots = GetSlotLayout().Where(slot => slot != null).ToArray();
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

    /// <summary>All four slots in screen order (autosave, 1, 2, 3); an empty or unreadable slot is null.</summary>
    public static SaveSlotInfo[] GetSlotLayout()
    {
        ImportLegacySaveIfNeeded();
        MoveHistoryIntoSlots();
        var layout = new SaveSlotInfo[ManualSlotCount + 1];
        for (int slot = 0; slot <= ManualSlotCount; slot++)
        {
            string id = slot == 0 ? AutosaveId : ManualSlotId(slot);
            if (saveService.Exists(id) && TryLoadSnapshot(id, out SaveSnapshot snapshot))
                layout[slot] = new SaveSlotInfo(id, snapshot.savedAtUtcTicks, snapshot.data, snapshot.sourceVersion, (SaveKind)snapshot.kind);
        }
        return layout;
    }

    /// <summary>
    /// Older builds kept a history of "save_*" files. Once, the newest readable one becomes the autosave (when there
    /// is none) and the next ones fill the empty player slots, as they are, byte for byte; the moved files are removed.
    /// </summary>
    private static void MoveHistoryIntoSlots()
    {
        var history = new List<KeyValuePair<string, long>>();
        foreach (string id in saveService.ListSaveIds())
        {
            if (!id.StartsWith(SaveIdPrefix, StringComparison.Ordinal) || id.EndsWith(StagingSuffix, StringComparison.Ordinal)) continue;
            if (TryLoadSnapshot(id, out SaveSnapshot snapshot)) history.Add(new KeyValuePair<string, long>(id, snapshot.savedAtUtcTicks));
        }
        if (history.Count == 0) return;
        history.Sort((left, right) => right.Value.CompareTo(left.Value));
        var free = new List<string>();
        if (!saveService.Exists(AutosaveId)) free.Add(AutosaveId);
        for (int slot = 1; slot <= ManualSlotCount; slot++)
            if (!saveService.Exists(ManualSlotId(slot))) free.Add(ManualSlotId(slot));
        for (int i = 0; i < history.Count && i < free.Count; i++)
        {
            saveService.Save(free[i], saveService.Load(history[i].Key));
            saveService.Delete(history[i].Key);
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
            for (int slot = 0; slot <= ManualSlotCount; slot++)
                saveService.Delete(slot == 0 ? AutosaveId : ManualSlotId(slot));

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
}
