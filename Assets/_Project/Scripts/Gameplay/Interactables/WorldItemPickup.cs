using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Items;
using NightShiftJanitor.Gameplay.Inventory;
using UnityEngine;

public class WorldItemPickup : MonoBehaviour, IInteractable
{
    [Header("ItemData")]
    [Tooltip("Scriptable object chứa data của item")]
    [SerializeField] private ItemDataSO itemData;

    [Header("Interactions Settings")]
    [SerializeField] private float holdDuration = 0.4f;
    
    public string InteractionPrompt => itemData != null 
        ? $"[E] Nhặt {itemData.ItemName}" :
        "[E] để nhặt vật phẩm";
    public float HoldDuration => holdDuration;

    public void Interact(GameObject interactor)
    {
        if (itemData == null)
        {
            Debug.LogWarning("Item chưa được gắn ItemDataSO", this); 
        }

        if(interactor.TryGetComponent<InventorySystem>(out var inventory))
        {
            //Add vao trong inventory
            bool isAdded = inventory.TryAddItem(itemData, 1);
            
            if (isAdded == true)
            {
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
