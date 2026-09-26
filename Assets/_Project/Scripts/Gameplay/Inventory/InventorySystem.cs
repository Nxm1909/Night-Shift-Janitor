using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Items;
using System;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Inventory
{
    public class InventorySystem : MonoBehaviour
    {
        public static InventorySystem Instance { get; private set; }
        [SerializeField] private Transform playerCamera;
        [SerializeField] private Transform handPivot;
        public ItemDataSO ActiveItemOnHand { get; private set; }
        private GameObject activeItemOnHand = null;
        private PlayerInputs _inputs;
        private InventorySlot[] slots;
        private int activeSlotIndex = -1;
        [SerializeField] private int _maxSlots = 5;

        public event Action<int, InventorySlot> OnSlotUpdate; //Fire when item on a slot updated
        public event Action<int> OnActiveSlotChanged; //Fire when change active slot

        public ItemDataSO ActiveItemData
        {
            get
            {
                if (slots == null || activeSlotIndex < 0 || activeSlotIndex >= slots.Length)
                {
                    return null;
                }

                return slots[activeSlotIndex].IsEmpty ? null : slots[activeSlotIndex].itemData;
            }
        }

        public GameObject ActiveHeldVisual => activeItemOnHand;

        private void Awake()
        {
            Instance = this;
            EnsureSlotsInitialized();
        }

        private void EnsureSlotsInitialized()
        {
            if (slots != null)
            {
                return;
            }

            slots = new InventorySlot[_maxSlots];
            for (int i = 0; i < slots.Length; i++)
            {
                slots[i] = new InventorySlot();
            }
        }

        private void Start()
        {
            ActiveItemOnHand = null; //ItemDataSO for item on hand

            _inputs = GetComponent<PlayerInputs>();
            if (playerCamera == null && Camera.main != null)
            {
                playerCamera = Camera.main.transform;
            }
        }

        private void OnEnable()
        {
            if (_inputs == null)
            {
                _inputs = GetComponent<PlayerInputs>();
            }

            if (_inputs == null)
            {
                return;
            }

            //Subs OnSlotSelected event from playerInputs to SelectSlot method
            _inputs.OnSlotSelected += HandleSlotSelected;
            _inputs.OnDropItemPressed += HandleDropItemPressed;
        }

        private void OnDisable()
        {
            if (_inputs == null)
            {
                return;
            }

            _inputs.OnSlotSelected -= HandleSlotSelected;
            _inputs.OnDropItemPressed -= HandleDropItemPressed;
        }

        public bool TryAddItem(ItemDataSO itemData, int amount = 1)
        {
            EnsureSlotsInitialized();
            for (int i=0; i<slots.Length; i++)
            {
                if (slots[i].itemData == itemData)
                {
                    slots[i].Add(amount);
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

        private void HandleSlotSelected(int slotIndex)
        {
            TrySelectSlot(slotIndex);
        }

        public bool TrySelectSlot(int slotIndex)
        {
           //Check if button player pressed is valid in range of [0, maxSlot)
            if (slotIndex < 0 || slotIndex >= _maxSlots)
            {
                return false;
            }

            //Nếu như nhấn lại slot đang active thì set inactive không thì set slotIndex
            activeSlotIndex = slotIndex == activeSlotIndex ? -1 : slotIndex;

            //Spawn held item on hand
            HandleHeldItem();

            //Fire event
            OnActiveSlotChanged?.Invoke(activeSlotIndex);
            return true;
        }
        private void HandleHeldItem()
        {
            ActiveItemOnHand = null;
            if (handPivot == null) return;
            //Destroy current item on hand
            if (activeItemOnHand != null)
            {
                Destroy(activeItemOnHand);
                activeItemOnHand = null;
            }
            if (activeSlotIndex == -1 || slots[activeSlotIndex].IsEmpty == true)
            {
                Destroy(activeItemOnHand);
                activeItemOnHand = null;
                ActiveItemOnHand = null;
                return;
            }

            GameObject itemToSpawn = slots[activeSlotIndex].itemData.HeldPrefab;
            if (itemToSpawn == null)
            {
                Debug.Log("Prefab item khong co");
            }
            if (itemToSpawn != null)
            {
                activeItemOnHand = Instantiate(itemToSpawn, handPivot);
                ActiveItemOnHand = slots[activeSlotIndex].itemData;
            }

            return;
        }


        private bool RemoveItem(int slotIndex, int amount = 1) //Dành cho consumable items
        {
            if (slotIndex < 0 || slotIndex >= _maxSlots) return false;

            var slot = slots[slotIndex];
            if (slot == null || slot.IsEmpty == true) return false;

            //Decrease amount
            slot.Remove(amount);

            //Set activeSlotIndex = -1 if slot is empty
            if (slot.IsEmpty == true)
            {
                activeSlotIndex = -1;
                //Remove current held item on hand
                HandleHeldItem();
                OnActiveSlotChanged?.Invoke(activeSlotIndex);

            }

            //Khi doi qua slot khac Fire event de update UI
            OnSlotUpdate?.Invoke(slotIndex, slot);
            return true;
        }

        public bool TryConsumeActiveItem(ItemDataSO expectedItem, int amount = 1)
        {
            if (expectedItem == null || amount <= 0 || ActiveItemData != expectedItem)
            {
                return false;
            }

            InventorySlot slot = slots[activeSlotIndex];
            if (slot.quantity < amount)
            {
                return false;
            }

            return RemoveItem(activeSlotIndex, amount);
        }

        private void HandleDropItemPressed()
        {
            if (activeSlotIndex >= 0 && activeSlotIndex < _maxSlots)
            {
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
                Vector3 spawnPos = playerCamera.position + playerCamera.forward * 1.2f + Vector3.up * 0.2f;
                Instantiate(slot.itemData.WorldPrefab, spawnPos, playerCamera.rotation);
            }

            return RemoveItem(slotIndex, amount);
        }

    }
}

