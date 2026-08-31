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

    public static bool Save(PlayerSaveData data)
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
            Normalize(data);
            BeforeSave?.Invoke();
            SaveSnapshot snapshot = new SaveSnapshot
            {
                savedAtUtcTicks = DateTime.UtcNow.Ticks,
                data = data
            };

            saveService.Save(CreateSaveId(), JsonUtility.ToJson(snapshot, true));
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
                    saveSlots.Add(new SaveSlotInfo(saveId, snapshot.savedAtUtcTicks));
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
        data.stress ??= new StressSaveData();
        data.economy ??= new EconomySaveData();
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

            if (!Migrate(snapshot.data))
            {
                return false;
            }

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

        Debug.LogWarning($"No migration is available from save version {data.saveVersion}.");
        return false;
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
