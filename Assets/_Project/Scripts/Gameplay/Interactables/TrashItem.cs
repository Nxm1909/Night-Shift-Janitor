using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Items;
using NightShiftJanitor.Gameplay.Inventory;
using UnityEngine;

public class TrashItem : MonoBehaviour, IInteractable
{
    [Header("ItemData")]
    [Tooltip("Scriptable object chứa data của item")]
    [SerializeField] private ItemDataSO itemData;

    [Header("Interactions Settings")]
    [SerializeField] private float holdDuration = 0.4f;
    
    public string InteractionPrompt => itemData != null 
        ? $"[E] Nhặt {itemData.ItemName}" :
        "[E] để nhặt rác";
    public float HoldDuration => holdDuration;

    public void Interact(GameObject interactor)
    {
        if (itemData == null)
        {
            Debug.LogWarning("Trash item chưa được gắn ItemDataSO", this); 
        }

        if(interactor.TryGetComponent<InventorySystem>(out var inventory))
        {
            //Add vao trong inventory
            bool isAdded = inventory.TryAddItem(itemData, 1);
            
            if (isAdded == true)
            {
                //Kiểm tra loại item
                Debug.Log($"Nhặt được: {itemData.ItemName} - Loại: {itemData.ItemType}");
                Debug.Log($"{interactor.name} đã nhặt rác");
                //Destroy
                Destroy(gameObject);
            }
            else
            {
                Debug.Log("Inventory is full");
            }
        }

    }
}
