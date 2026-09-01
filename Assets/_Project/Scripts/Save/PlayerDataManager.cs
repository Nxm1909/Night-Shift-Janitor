using System;
using UnityEngine;

public sealed class PlayerDataManager : MonoBehaviour
{
    public static PlayerDataManager Instance { get; private set; }
    public PlayerSaveData Data { get; private set; } = new PlayerSaveData();
    public event Action<PlayerSaveData> DataChanged;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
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
        ReplaceData(new PlayerSaveData());
        SaveGame();
    }

    public bool LoadGame(string saveId)
    {
        PlayerSaveData loadedData = SaveManager.Load(saveId);

        if (loadedData == null)
        {
            return false;
        }

        ReplaceData(loadedData);
        return true;
    }

    public bool SaveGame()
    {
        return SaveManager.Save(Data);
    }

    public void ResetRun()
    {
        ReplaceData(new PlayerSaveData());
        SaveGame();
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
}
