using UnityEngine;

public sealed class PlayerDataManager : MonoBehaviour
{
    private const int DailyStressRecovery = 40;
    private const int MaximumStress = 100;

    public static PlayerDataManager Instance { get; private set; }
    public PlayerSaveData Data { get; private set; } = new PlayerSaveData();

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
    }

    public void AddStress(int amount)
    {
        Data.stress = Mathf.Clamp(Data.stress + amount, 0, MaximumStress);
    }

    public void CompleteDay(int reward)
    {
        Data.money += reward;
        Data.stress = Mathf.Max(0, Data.stress - DailyStressRecovery);
        Data.currentDay++;

        SaveManager.Save(Data);
    }

    public void ResetRun()
    {
        Data.currentDay = 1;
        Data.stress = 0;
        Data.money = 0;

        SaveManager.Save(Data);
    }
}
