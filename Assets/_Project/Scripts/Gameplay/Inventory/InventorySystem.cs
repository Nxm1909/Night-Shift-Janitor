using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Items;
using System;
using System.Net.NetworkInformation;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Inventory
{
    public class InventorySystem : MonoBehaviour
    {
        private PlayerInputs _inputs;
        private InventorySlot[] slots;
        private int activeSlotIndex = -1;
        [SerializeField] private int _maxSlots = 5;

        public event Action<int, InventorySlot> OnSlotUpdate; //Fire when item on a slot updated
        public event Action<int> OnActiveSlotChanded; //Fire when change active slot

        private void Start()
        {
            _inputs = GetComponent<PlayerInputs>();
            slots = new InventorySlot[_maxSlots];
            for (int i=0; i<slots.Length; i++)
            {
                slots[i] = new InventorySlot(); //Khởi tạo trước các phần tử trong slots
            }
            //Subs OnSlotSelected event from playerInputs to SelectSlot method
            _inputs.OnSlotSelected += SelectSlot;
            _inputs.OnDropItemPressed += HandleDropItemPressed;
        }

        private void Update()
        {
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] != null && slots[i].IsEmpty == false)
                {
                    Debug.Log($"Item dang co trong slots la: {slots[i].itemData.ItemName} trong slot : {i}");
                }
            }
        }

        public bool TryAddItem(ItemDataSO itemData, int amount = 1)
        {
            for (int i=0; i<=slots.Length; i++)
            {
                if (slots[i].itemData == itemData)
                {
                    slots[i].Add(1);
                    OnSlotUpdate?.Invoke(i, slots[i]);
                    return true;

                }else if (slots[i].IsEmpty == true) //Mặc định sẽ add vào trong slot trống đầu tiên
                {
                    slots[i].itemData = itemData;
                    slots[i].quantity = amount;
                    OnSlotUpdate?.Invoke(i, slots[i]);
                    return true;
                }
            }
            return false;
        }

        private void SelectSlot(int slotIndex)
        {
            //Check if button player pressed is valid in range of [0, maxSlot)
            if (slotIndex >= 0 && slotIndex < _maxSlots)
            {
                //Nếu như nhấn lại slot đang active thì set inactive không thì set slotIndex
                activeSlotIndex = slotIndex == activeSlotIndex ? -1 : slotIndex;

                //Fire event
                OnActiveSlotChanded?.Invoke(slotIndex);
            }
        }

        private bool RemoveItem(int slotIndex, int amount = 1) //Dành cho consumable items
        {
            if (slotIndex < 0 || slotIndex >= _maxSlots) return false;

            var slot = slots[slotIndex];
            if (slot == null || slot.IsEmpty == true) return false;

            //Decrease amount
            slot.Remove(amount);

            //Fire event de update UI
            OnSlotUpdate?.Invoke(slotIndex, slot);
            return true;
        }

        private void HandleDropItemPressed()
        {
            if (activeSlotIndex >= 0 && activeSlotIndex < _maxSlots)
            {
                Debug.Log("Player pressed drop button");
                DropItem(activeSlotIndex, 1);
            }
        }
        private bool DropItem(int slotIndex, int amount =1)
        {
            if (slotIndex < 0 || slotIndex >= _maxSlots) return false;

            var slot = slots[slotIndex];
            if (slot == null || slot.IsEmpty == true) return false;

            //Kiểm tra item có drop được hay không
            if (slot.itemData.IsDropable == false) return false;

            //Instantiate model truoc mat player
            if (slot.itemData.WorldPrefab != null)
            {
                Vector3 spawnPos = transform.position + transform.forward * 1.2f + Vector3.up * 0.5f;
                Instantiate(slot.itemData.WorldPrefab, spawnPos, Quaternion.identity);
            }

            return RemoveItem(slotIndex, amount);
        }

    }
}

