using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class PlayerSaveTestUI : MonoBehaviour
{
    [SerializeField] private PlayerDataManager playerDataManager;
    [SerializeField] private TMP_Text statusText;
    [SerializeField] private TMP_Text dataText;
    [SerializeField] private GameObject savePanel;
    [SerializeField] private GameObject loadPanel;
    [SerializeField] private Button[] loadSlotButtons;
    [SerializeField] private TMP_Text[] loadSlotLabels;

    private SaveSlotInfo[] saveSlots = Array.Empty<SaveSlotInfo>();

    private void Awake()
    {
        for (int index = 0; index < loadSlotButtons.Length; index++)
        {
            int slotIndex = index;
            loadSlotButtons[slotIndex].onClick.AddListener(() => OnLoadSlotClicked(slotIndex));
        }
    }

    private void OnEnable()
    {
        if (playerDataManager != null)
        {
            playerDataManager.DataChanged += RefreshData;
        }
    }

    private void Start()
    {
        savePanel?.SetActive(true);
        loadPanel?.SetActive(false);
        Debug.Log($"Save folder: {Application.persistentDataPath}");
        if (playerDataManager == null)
        {
            SetStatus("Player Data Manager is not assigned.");
            return;
        }

        loadPanel?.SetActive(false);
        RefreshData(playerDataManager.Data);
    }

    private void OnDisable()
    {
        if (playerDataManager != null)
        {
            playerDataManager.DataChanged -= RefreshData;
        }
    }

    public void OnNewGameClicked()
    {
        if (!HasPlayerDataManager())
        {
            return;
        }

        playerDataManager.NewGame();
        SetStatus("New Game saved.");
        RefreshLoadPanelIfVisible();
    }

    public void OnSaveClicked()
    {
        if (!HasPlayerDataManager())
        {
            return;
        }

        SetStatus(playerDataManager.SaveGame()
            ? "Save succeeded."
            : "Save failed.");
        RefreshLoadPanelIfVisible();
    }

    public void OnLoadClicked()
    {
        if (!HasPlayerDataManager())
        {
            return;
        }

        saveSlots = SaveManager.GetSaveSlots();

        if (saveSlots.Length == 0)
        {
            SetStatus("No valid save found.");
            loadPanel?.SetActive(false);
            return;
        }

        PopulateLoadSlots();
        savePanel?.SetActive(false);
        loadPanel?.SetActive(true);
        SetStatus("Choose a save.");
    }

    public void OnDeleteClicked()
    {
        SetStatus(SaveManager.DeleteAllSaves()
            ? "All saves deleted."
            : "Delete failed.");
        saveSlots = Array.Empty<SaveSlotInfo>();
        loadPanel?.SetActive(false);
        savePanel?.SetActive(true);
    }

    public void OnLoadSlotClicked(int slotIndex)
    {
        if (!HasPlayerDataManager() || slotIndex < 0 || slotIndex >= saveSlots.Length)
        {
            return;
        }

        bool loaded = playerDataManager.LoadGame(saveSlots[slotIndex].SaveId);
        SetStatus(loaded ? "Load succeeded." : "Load failed.");

        if (loaded)
        {
            loadPanel?.SetActive(false);
            savePanel?.SetActive(true);
        }
    }

    public void OnCloseLoadPanelClicked()
    {
        loadPanel?.SetActive(false);
        savePanel?.SetActive(true);
    }

    private void RefreshData(PlayerSaveData data)
    {
        dataText.text =
            $"Day: {data.run.currentDay}\n" +
            $"Stress: {data.stress.currentStress}\n" +
            $"Money: {data.economy.money}";
    }

    private bool HasPlayerDataManager()
    {
        if (playerDataManager != null)
        {
            return true;
        }

        SetStatus("Player Data Manager is not assigned.");
        return false;
    }

    private void PopulateLoadSlots()
    {
        int slotCount = Mathf.Min(loadSlotButtons.Length, loadSlotLabels.Length);

        for (int index = 0; index < slotCount; index++)
        {
            bool hasSave = index < saveSlots.Length;
            loadSlotButtons[index].gameObject.SetActive(hasSave);

            if (hasSave)
            {
                loadSlotLabels[index].text = $"Save {index + 1} - {saveSlots[index].LocalTime}";
            }
        }
    }

    private void RefreshLoadPanelIfVisible()
    {
        if (loadPanel != null && loadPanel.activeSelf)
        {
            OnLoadClicked();
        }
    }

    private void SetStatus(string message)
    {
        if (statusText != null)
        {
            statusText.text = message;
        }
    }
}
