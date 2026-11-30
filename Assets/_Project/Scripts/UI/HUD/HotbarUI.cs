using NightShiftjanitor.UI;
using NightShiftJanitor.Gameplay.Inventory;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    public class HotbarUI : MonoBehaviour
    {
        [SerializeField] private InventorySystem inventorySystem;

        [Tooltip("Kéo thả các ui object chứa SlotUI class lần lượt theo thứ tự vào đây")]
        [SerializeField] private SlotUI[] slots;

        private void Awake()
        {
            if (TryGetComponent(out Image panel)) panel.enabled = false;
        }

        private void OnEnable()
        {
            if (inventorySystem != null)
            {
                //Listen to change slot button changes
                inventorySystem.OnActiveSlotChanged += UpdateSlotHighlight;

                //Listen to new item added or removed
                inventorySystem.OnSlotUpdate += UpdateSlotDisplay;
            }
        }
        private void UpdateSlotHighlight(int activeIndex)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                slots[i].SetSelected(i == activeIndex);
            }
        }

        private void UpdateSlotDisplay(int slotIndex, InventorySlot slotData)
        {
            if (slotIndex < 0 || slotIndex >= slots.Length) return;

            if (slotData == null || slotData.IsEmpty == true)
            {
                slots[slotIndex].ClearSlot();
            }
            else
            {
                slots[slotIndex].SetItem(slotData.itemData, slotData.quantity);
            }
        }
    }

}
