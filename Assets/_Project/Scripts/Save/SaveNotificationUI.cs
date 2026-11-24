using UnityEngine;
using UnityEngine.Events;

public sealed class SaveNotificationUI : MonoBehaviour
{
    [SerializeField] private UnityEvent saving;
    [SerializeField] private UnityEvent saveCompleted;
    [SerializeField] private UnityEvent saveFailed;

    private void OnEnable()
    {
        SaveManager.BeforeSave += ShowSaving;
        SaveManager.SaveCompleted += ShowSaveCompleted;
        SaveManager.SaveFailed += ShowSaveFailed;
    }

    private void OnDisable()
    {
        SaveManager.BeforeSave -= ShowSaving;
        SaveManager.SaveCompleted -= ShowSaveCompleted;
        SaveManager.SaveFailed -= ShowSaveFailed;
    }

    public void ShowSaving()
    {
        saving?.Invoke();
    }

    public void ShowSaveCompleted()
    {
        saveCompleted?.Invoke();
    }

    public void ShowSaveFailed()
    {
        saveFailed?.Invoke();
    }
}
