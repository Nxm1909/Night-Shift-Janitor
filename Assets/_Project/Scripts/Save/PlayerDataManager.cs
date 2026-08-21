using System;
using UnityEngine;

public sealed class PlayerDataManager : MonoBehaviour
{
    private const int DailyStressRecovery = 40;
    private const int MaximumStress = 100;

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
        Data = new PlayerSaveData
        {
            saveVersion = 1,
            currentDay = 1,
            stress = 0,
            money = 0
        };

        NotifyDataChanged();
        SaveManager.Save(Data);
    }

    public void LoadGame()
    {
        PlayerSaveData loadedData = SaveManager.Load();

        if (loadedData == null)
        {
            NewGame();
            return;
        }

        Data = loadedData;
        NotifyDataChanged();
    }

    public void AddStress(int amount)
    {
        SetStress(Data.stress + amount);
    }

    public void SetStress(int value)
    {
        int clampedValue = Mathf.Clamp(value, 0, MaximumStress);

        if (Data.stress == clampedValue)
        {
            return;
        }

        Data.stress = clampedValue;
        NotifyDataChanged();
    }

    public void CompleteDay(int reward)
    {
        Data.money += reward;
        Data.stress = Mathf.Max(0, Data.stress - DailyStressRecovery);
        Data.currentDay++;

        NotifyDataChanged();
        SaveManager.Save(Data);
    }

    public void ResetRun()
    {
        Data.currentDay = 1;
        Data.stress = 0;
        Data.money = 0;

        NotifyDataChanged();
        SaveManager.Save(Data);
    }

    private void NotifyDataChanged()
    {
        DataChanged?.Invoke(Data);
    }
}
