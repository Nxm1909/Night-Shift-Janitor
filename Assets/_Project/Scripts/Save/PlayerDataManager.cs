using System;
using UnityEngine;

public sealed class PlayerDataManager : MonoBehaviour
{
    public static PlayerDataManager Instance { get; private set; }
    public PlayerSaveData Data { get; private set; } = new PlayerSaveData();
    private PlayerSaveData _rollbackData;
    public bool IsRestorePending { get; private set; }
    public bool HasSavedSession { get; private set; }
    public event Action<PlayerSaveData> DataChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSingleton() => Instance = null;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        if (transform.parent != null)
        {
            transform.SetParent(null, true);
        }
        DontDestroyOnLoad(gameObject);
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }
    }

    public void NewGame()
    {
        TryNewGame(out _);
    }

    public bool TryNewGame(out string error)
    {
        PlayerSaveData candidate = new PlayerSaveData();
        if (!SaveManager.Save(candidate, SaveKind.DayStart))
        {
            error = "Could not write a new save.";
            return false;
        }

        HasSavedSession = true;
        ReplaceData(candidate);
        error = null;
        return true;
    }

    public bool LoadGame(string saveId)
    {
        if (!TryLoadGame(saveId, out _)) return false;
        CompletePendingRestore();
        return true;
    }

    public bool TryLoadGame(string saveId, out string error)
    {
        PlayerSaveData loadedData = SaveManager.Load(saveId);
        if (loadedData == null)
        {
            error = "The selected save could not be read.";
            return false;
        }

        _rollbackData = Data;
        IsRestorePending = true;
        ReplaceData(loadedData);
        error = null;
        return true;
    }

    public void CancelPendingRestore()
    {
        if (!IsRestorePending) return;
        PlayerSaveData rollback = _rollbackData;
        _rollbackData = null;
        IsRestorePending = false;
        if (rollback != null) ReplaceData(rollback);
    }

    public void CompletePendingRestore()
    {
        if (!IsRestorePending) return;
        _rollbackData = null;
        IsRestorePending = false;
        HasSavedSession = true;
        DataChanged?.Invoke(Data);
    }

    public bool SaveGame()
    {
        return TrySaveGame(out _);
    }

    public bool TrySaveGame(out string error)
    {
        return TrySaveGame(CreateSaveCandidate(), out error);
    }

    public PlayerSaveData CreateSaveCandidate()
    {
        return Clone(Data);
    }

    public bool TrySaveGame(PlayerSaveData candidate, out string error) => TrySaveGame(candidate, SaveKind.Legacy, out error);

    /// <param name="kind">Why the game is saved (see <see cref="SaveKind"/>).</param>
    public bool TrySaveGame(PlayerSaveData candidate, SaveKind kind, out string error)
    {
        if (candidate == null)
        {
            error = "The save data is not initialized.";
            return false;
        }

        if (!SaveManager.Save(candidate, kind))
        {
            error = "The save could not be written.";
            return false;
        }

        HasSavedSession = true;
        ReplaceData(candidate);
        error = null;
        return true;
    }

    /// <summary>
    /// Writes <paramref name="snapshot"/> into player slot 1..3. The game keeps running on its current data: the
    /// snapshot may be a moment a few seconds ago (see DayBootstrapper.SaveToSlot), so it never replaces it.
    /// </summary>
    public bool TrySaveToSlot(PlayerSaveData snapshot, int slot, out string error)
    {
        if (snapshot == null)
        {
            error = "The save data is not initialized.";
            return false;
        }
        if (!SaveManager.SaveToSlot(snapshot, slot))
        {
            error = "The save could not be written.";
            return false;
        }
        HasSavedSession = true;
        error = null;
        return true;
    }

    public bool TrySaveDayCheckpoint(int targetDay, bool completed, out string error)
    {
        if (targetDay < 1)
        {
            error = "The target day is invalid.";
            return false;
        }

        PlayerSaveData candidate = ToDayStart(Data, targetDay, completed);

        if (!SaveManager.Save(candidate, SaveKind.DayStart))
        {
            error = "The day checkpoint could not be written.";
            return false;
        }

        HasSavedSession = true;
        ReplaceData(candidate);
        error = null;
        return true;
    }

    /// <summary>
    /// A copy of <paramref name="source"/> at the start of <paramref name="day"/>: the run, money and stress level
    /// stay, everything about the shift in progress (position, clock, inventory, world) is dropped.
    /// </summary>
    public static PlayerSaveData ToDayStart(PlayerSaveData source, int day, bool completed = false)
    {
        PlayerSaveData candidate = Clone(source);
        candidate.run ??= new RunSaveData();
        candidate.stress ??= new StressSaveData();
        candidate.run.currentDay = Mathf.Max(1, day);
        candidate.run.completed = completed;
        candidate.gameplay = new GameplaySaveData();
        candidate.stress.fractionalStress = 0d;
        candidate.stress.automaticStressUsedThisShift = 0d;
        candidate.stress.darknessExposureSeconds = 0f;
        candidate.stress.lastProgress = 0f;
        candidate.stress.highestProcessedProgress = 0f;
        candidate.stress.hasProgress = false;
        candidate.stress.cooldowns?.Clear();
        return candidate;
    }

    /// <summary>While a loaded save is pending: play its day from the start instead of where it was made.</summary>
    public void ConvertPendingRestoreToDayStart()
    {
        if (!IsRestorePending) return;
        ReplaceData(ToDayStart(Data, Data.run != null ? Data.run.currentDay : 1));
    }

    public void ResetRun()
    {
        HasSavedSession = false;
        ReplaceData(new PlayerSaveData());
        TrySaveGame(CreateSaveCandidate(), SaveKind.DayStart, out _);
    }

    public void ReplaceData(PlayerSaveData data)
    {
        if (data == null)
        {
            Debug.LogError("Cannot replace player data with null.");
            return;
        }

        Data = data;
        DataChanged?.Invoke(Data);
    }

    private static PlayerSaveData Clone(PlayerSaveData source)
    {
        if (source == null) return new PlayerSaveData();
        PlayerSaveData clone = JsonUtility.FromJson<PlayerSaveData>(JsonUtility.ToJson(source));
        return clone ?? new PlayerSaveData();
    }
}
