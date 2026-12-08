using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Items;
using NightShiftJanitor.Save;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Inventory
{
    [DefaultExecutionOrder(-30)]
    public class InventorySystem : MonoBehaviour
    {
        public static InventorySystem Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSingleton() => Instance = null;
        [SerializeField] private Transform playerCamera;
        [SerializeField] private Transform handPivot;
        [SerializeField] private bool attachToCharacterHand = true;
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
        public int ActiveSlotIndex => activeSlotIndex;

        private void LateUpdate()
        {
            if(!attachToCharacterHand||!handPivot||!playerCamera||!activeItemOnHand)return;
            // Item prefabs use Y-up/Z-forward. The animated wrist socket has its own
            // rolled axes; inherit its position while keeping a stable item grip frame.
            Vector3 forward=Vector3.ProjectOnPlane(playerCamera.forward,Vector3.up);
            if(forward.sqrMagnitude<.001f)forward=Vector3.ProjectOnPlane(transform.forward,Vector3.up);
            handPivot.rotation=Quaternion.LookRotation(forward.normalized,Vector3.up);
        }

        public bool ContainsItem(ItemDataSO item) => item != null && slots != null &&
            Array.Exists(slots, slot => !slot.IsEmpty && slot.itemData == item);

        public void CaptureSaveData(GameplayInventorySaveData data)
        {
            if (data == null) return;
            EnsureSlotsInitialized();
            data.captured = slots.Length == 5;
            data.activeSlotIndex = activeSlotIndex;
            FlashlightHeldVisual flashlight = activeItemOnHand != null ? activeItemOnHand.GetComponentInChildren<FlashlightHeldVisual>(true) : null;
            data.flashlightOn = flashlight != null && flashlight.IsOn;
            data.slots.Clear();
            foreach (InventorySlot slot in slots)
            {
                data.slots.Add(new InventoryItemSaveData
                {
                    itemId = slot != null && !slot.IsEmpty ? slot.itemData.ItemId : string.Empty,
                    quantity = slot != null && !slot.IsEmpty ? slot.quantity : 0
                });
            }
        }

        public bool RestoreSaveData(GameplayInventorySaveData data, IReadOnlyList<ItemDataSO> catalog)
        {
            if (!TryResolveSaveData(data, catalog, out ItemDataSO[] resolved)) return false;

            if (activeItemOnHand != null) Destroy(activeItemOnHand);
            activeItemOnHand = null;
            ActiveItemOnHand = null;
            for (int i = 0; i < 5; i++)
            {
                slots[i].itemData = resolved[i];
                slots[i].quantity = resolved[i] == null ? 0 : data.slots[i].quantity;
                OnSlotUpdate?.Invoke(i, slots[i]);
            }
            activeSlotIndex = data.activeSlotIndex;
            HandleHeldItem();
            FlashlightHeldVisual flashlight = activeItemOnHand != null ? activeItemOnHand.GetComponentInChildren<FlashlightHeldVisual>(true) : null;
            if (flashlight != null) flashlight.SetLit(data.flashlightOn);
            OnActiveSlotChanged?.Invoke(activeSlotIndex);
            return true;
        }

        public bool CanRestoreSaveData(GameplayInventorySaveData data, IReadOnlyList<ItemDataSO> catalog)
        {
            return TryResolveSaveData(data, catalog, out _);
        }

        private bool TryResolveSaveData(GameplayInventorySaveData data, IReadOnlyList<ItemDataSO> catalog, out ItemDataSO[] resolved)
        {
            EnsureSlotsInitialized();
            resolved = null;
            if (data == null || !data.captured || data.slots == null || data.slots.Count != 5 || slots.Length != 5 ||
                data.activeSlotIndex < -1 || data.activeSlotIndex >= 5 || catalog == null)
                return false;

            ItemDataSO[] candidate = new ItemDataSO[5];
            for (int i = 0; i < 5; i++)
            {
                InventoryItemSaveData saved = data.slots[i];
                if (saved == null || saved.quantity < 0) return false;
                if (string.IsNullOrEmpty(saved.itemId))
                {
                    if (saved.quantity != 0) return false;
                    continue;
                }
                if (saved.quantity <= 0) return false;
                for (int itemIndex = 0; itemIndex < catalog.Count; itemIndex++)
                {
                    if (catalog[itemIndex] != null && string.Equals(catalog[itemIndex].ItemId, saved.itemId, StringComparison.Ordinal))
                    {
                        candidate[i] = catalog[itemIndex];
                        break;
                    }
                }
                if (candidate[i] == null) return false;
            }
            resolved = candidate;
            return true;
        }

        private void Awake()
        {
            Instance = this;
            if (attachToCharacterHand && handPivot != null && playerCamera != null && handPivot.IsChildOf(playerCamera))
            {
                Transform handSocket = FindChildByName(transform, "Socket_Hand_R") ?? FindChildByName(transform, "R_Hand");
                if (handSocket != null)
                {
                    handPivot.SetParent(handSocket, false);
                    handPivot.localPosition = Vector3.zero;
                    handPivot.localRotation = Quaternion.identity;
                }
            }
            EnsureSlotsInitialized();
        }

        private static Transform FindChildByName(Transform root, string targetName)
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == targetName) return child;
            }
            return null;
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
            PushableCart.PushingStateChanged += HandleCartPushing;
        }

        private void OnDisable()
        {
            if (_inputs == null)
            {
                return;
            }

            _inputs.OnSlotSelected -= HandleSlotSelected;
            _inputs.OnDropItemPressed -= HandleDropItemPressed;
            PushableCart.PushingStateChanged -= HandleCartPushing;
        }

        private int _slotBeforeCart = -1;
        private bool _flashlightLitBeforeCart;

        /// <summary>The cart takes both hands: the held item is put away while pushing and comes back after.</summary>
        public bool HandsBusyWithCart => PushableCart.Active != null && PushableCart.Active.IsPushedBy(transform);

        private void HandleCartPushing(bool pushing)
        {
            if (pushing)
            {
                if (!HandsBusyWithCart || activeSlotIndex < 0) { _slotBeforeCart = -1; return; }
                _slotBeforeCart = activeSlotIndex;
                FlashlightHeldVisual held = activeItemOnHand != null ? activeItemOnHand.GetComponentInChildren<FlashlightHeldVisual>(true) : null;
                _flashlightLitBeforeCart = held != null && held.IsOn;
                activeSlotIndex = -1;
                HandleHeldItem();
                NightShiftJanitor.Audio.GameSfx.Play(NightShiftJanitor.Audio.SfxId.ItemStow);
                OnActiveSlotChanged?.Invoke(activeSlotIndex);
                return;
            }
            int slot = _slotBeforeCart;
            _slotBeforeCart = -1;
            if (slot < 0 || activeSlotIndex >= 0 || slots == null || slot >= slots.Length || slots[slot].IsEmpty) return;
            if (_flashlightLitBeforeCart) _litWhenNextHeld = slots[slot].itemData;
            activeSlotIndex = slot;
            HandleHeldItem();
            NightShiftJanitor.Audio.GameSfx.Play(NightShiftJanitor.Audio.SfxId.ItemEquip);
            OnActiveSlotChanged?.Invoke(activeSlotIndex);
        }

        public bool TryAddItem(ItemDataSO itemData, int amount = 1) =>
            TryAddItem(itemData, amount, out _);

        private ItemDataSO _litWhenNextHeld;

        /// <summary>The next time this item is taken in hand, its flashlight starts switched on.</summary>
        public void KeepFlashlightLit(ItemDataSO item)
        {
            _litWhenNextHeld = item;
            if (item != null && ActiveItemOnHand == item) RelightHeldFlashlight();
        }

        private void RelightHeldFlashlight()
        {
            if (_litWhenNextHeld == null || ActiveItemOnHand != _litWhenNextHeld || activeItemOnHand == null) return;
            FlashlightHeldVisual held = activeItemOnHand.GetComponentInChildren<FlashlightHeldVisual>(true);
            if (held != null) held.SetLit(true);
            _litWhenNextHeld = null;
        }

        /// <summary>Whether <see cref="TryAddItem(ItemDataSO, int)"/> would succeed, without changing anything.</summary>
        public bool CanAddItem(ItemDataSO itemData, int amount = 1)
        {
            if (itemData == null || amount <= 0) return false;
            EnsureSlotsInitialized();
            int maxStack = Mathf.Max(1, itemData.MaxStack);
            foreach (InventorySlot slot in slots)
                if (!slot.IsEmpty && slot.itemData == itemData && slot.quantity + amount <= maxStack) return true;
            if (amount > maxStack) return false;
            foreach (InventorySlot slot in slots)
                if (slot.IsEmpty) return true;
            return false;
        }

        public bool TryAddItemToHand(ItemDataSO itemData)
        {
            if (!TryAddItem(itemData, 1, out int slotIndex)) return false;
            activeSlotIndex = slotIndex;
            HandleHeldItem();
            OnActiveSlotChanged?.Invoke(slotIndex);
            return true;
        }

        private bool TryAddItem(ItemDataSO itemData, int amount, out int slotIndex)
        {
            slotIndex = -1;
            if (itemData == null || amount <= 0) return false;
            EnsureSlotsInitialized();

            int maxStack = Mathf.Max(1, itemData.MaxStack);

            // 1. Try stacking into an existing slot that still has room
            for (int i = 0; i < slots.Length; i++)
            {
                if (!slots[i].IsEmpty && slots[i].itemData == itemData && slots[i].quantity + amount <= maxStack)
                {
                    slots[i].Add(amount);
                    slotIndex = i;
                    OnSlotUpdate?.Invoke(i, slots[i]);
                    return true;
                }
            }

            // 2. Otherwise place into the first empty slot (capped by maxStack)
            if (amount > maxStack) return false;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].IsEmpty)
                {
                    slots[i].itemData = itemData;
                    slots[i].quantity = amount;
                    slotIndex = i;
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
            if (HandsBusyWithCart) return false;   // both hands on the cart handle
           //Check if button player pressed is valid in range of [0, maxSlot)
            if (slotIndex < 0 || slotIndex >= _maxSlots)
            {
                return false;
            }

            //Nếu như nhấn lại slot đang active thì set inactive không thì set slotIndex
            ItemDataSO previouslyHeld = ActiveItemOnHand;
            activeSlotIndex = slotIndex == activeSlotIndex ? -1 : slotIndex;

            //Spawn held item on hand
            HandleHeldItem();
            if (Time.timeScale > 0f && previouslyHeld != ActiveItemOnHand)
                NightShiftJanitor.Audio.GameSfx.Play(ActiveItemOnHand != null
                    ? NightShiftJanitor.Audio.SfxId.ItemEquip : NightShiftJanitor.Audio.SfxId.ItemStow);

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
                if (Application.isPlaying) Destroy(activeItemOnHand);
                else DestroyImmediate(activeItemOnHand);
                activeItemOnHand = null;
            }
            if (activeSlotIndex == -1 || slots[activeSlotIndex].IsEmpty == true)
            {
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
                // The camera fill uses rendering-layer bit 2; world objects stay on Default.
                foreach (Renderer renderer in activeItemOnHand.GetComponentsInChildren<Renderer>(true))
                    renderer.renderingLayerMask |= 1u << 2;
                ActiveItemOnHand = slots[activeSlotIndex].itemData;
                RelightHeldFlashlight();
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

            // A lit flashlight in hand keeps shining after it is dropped.
            FlashlightHeldVisual heldBeam = slotIndex == activeSlotIndex && activeItemOnHand != null
                ? activeItemOnHand.GetComponentInChildren<FlashlightHeldVisual>(true) : null;

            //Instantiate model truoc mat player
            if (slot.itemData.WorldPrefab != null)
            {
                Vector3 dir = playerCamera.forward;
                float dropDist = 1.2f;
                int ignorePlayerMask = ~(1 << gameObject.layer | 1 << LayerMask.NameToLayer("FirstPersonBody"));
                Vector3 spawnPos = Physics.Raycast(playerCamera.position, dir, out RaycastHit hit, dropDist, ignorePlayerMask, QueryTriggerInteraction.Ignore)
                    ? hit.point - dir * 0.25f + Vector3.up * 0.35f
                    : playerCamera.position + dir * dropDist + Vector3.up * 0.2f;

                float minSafeY = transform.position.y - 0.2f;
                if (spawnPos.y < minSafeY) spawnPos.y = minSafeY;

                GameObject spawned = Instantiate(slot.itemData.WorldPrefab, spawnPos, playerCamera.rotation);
                WorldItemPickup pickup = spawned.GetComponentInChildren<WorldItemPickup>(true);
                if (pickup != null) pickup.AssignRuntimeSaveId(Guid.NewGuid().ToString("N"));
                else Debug.LogWarning($"Dropped item prefab '{spawned.name}' has no WorldItemPickup and will not be included in mid-shift saves.", spawned);
                DroppedFlashlightLight.Attach(spawned, heldBeam);
                // The sound belongs to the moment it hits the floor, not to the moment it leaves the hand.
                NightShiftJanitor.Audio.DropImpactSound.Attach(spawned, slot.itemData.DropSfx);
            }

            return RemoveItem(slotIndex, amount);
        }

    }
}

