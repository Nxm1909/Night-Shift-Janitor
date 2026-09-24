using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Items;
using NightShiftJanitor.Gameplay.Inventory;
using UnityEngine;
using NightShiftJanitor.Gameplay;

public class WorldItemPickup : MonoBehaviour, IInteractable
{
    [Header("ItemData")]
    [Tooltip("Scriptable object chứa data của item")]
    [SerializeField] private ItemDataSO itemData;

    [Tooltip("Object gốc cần xóa sau khi nhặt. Để trống sẽ xóa GameObject đang gắn script này.")]
    [SerializeField] private GameObject pickupRoot;

    [Header("Interactions Settings")]
    [SerializeField] private float holdDuration = 0.4f;

    [Header("Action id for mission")]
    [Tooltip("Id cho hành động để update state cho objective của mission")]
    [SerializeField] private ObjectiveId objectiveId = ObjectiveId.None;

    [Header("Required ItemDataSO to be interacted")]
    [Tooltip("Item cần thiết để có thể được interact")]
    [SerializeField] private ItemDataSO requiredItem;
    
    private bool CanInteract => requiredItem == null ||
        (InventorySystem.Instance != null && InventorySystem.Instance.ActiveItemOnHand == requiredItem);

    public string InteractionPrompt => !CanInteract ? string.Empty : itemData != null
        ? $"[E] Nhặt {itemData.ItemName}" :
        "[E] để nhặt vật phẩm";
    public float HoldDuration => holdDuration;

    public void Interact(GameObject interactor)
    {
        if (itemData == null)
        {
            Debug.LogWarning("Item chưa được gắn ItemDataSO", this); 
        }

        //Return if not correct required item
        if (!CanInteract) return;

        if(interactor.TryGetComponent<InventorySystem>(out var inventory))
        {
            //Add vao trong inventory
            bool isAdded = inventory.TryAddItem(itemData, 1);
            
            if (isAdded == true)
            {
                if(objectiveId != ObjectiveId.None)
                {
                    MissionEvents.ReportProgress(objectiveId, 1);
                }
                Destroy(pickupRoot != null ? pickupRoot : gameObject);
            }
            else
            {
                Debug.Log("Inventory is full");
            }
        }

    }
}
