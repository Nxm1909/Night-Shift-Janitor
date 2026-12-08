using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.Items;
using NightShiftJanitor.Localization;
using UnityEngine;

public sealed class TrashBinInteractable : MonoBehaviour, IInteractable
{
    [SerializeField] private ObjectiveId objectiveId = ObjectiveId.CollectCan;
    public float HoldDuration => 0f;
    public string InteractionPrompt => InventorySystem.Instance != null &&
        InventorySystem.Instance.ActiveItemData != null &&
        InventorySystem.Instance.ActiveItemData.ItemType == ItemType.Trash
        ? GameLocalization.Pair("[E] Bỏ rác vào thùng", "[E] Put trash in bin") : string.Empty;
    public void Interact(GameObject interactor)
    {
        if (interactor == null || !interactor.TryGetComponent<InventorySystem>(out var inventory)) return;
        var item = inventory.ActiveItemData;
        if (item != null && item.ItemType == ItemType.Trash && inventory.TryConsumeActiveItem(item))
        {
            NightShiftJanitor.Audio.GameSfx.PlayAt(NightShiftJanitor.Audio.SfxId.TrashDeposit, transform.position);
            MissionEvents.ReportProgress(objectiveId, 1f);
        }
    }
}
