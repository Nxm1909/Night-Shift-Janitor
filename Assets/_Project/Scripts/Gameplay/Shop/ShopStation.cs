using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay.Economy;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using System;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    public class ShopStation : MonoBehaviour, IInteractable
    {
        private const string PurchaseIdPrefix = "shop-purchase-";
        [SerializeField] private BuyableItemDataSO[] itemForSale;
        [SerializeField] private Transform _tableTransform;
        [SerializeField, Min(0.1f)] private float greetingDistance = 3f;
        public BuyableItemDataSO[] ItemForSale => itemForSale;
        [SerializeField] private float holdDuration = 0f;
        [SerializeField] private string promptInteractShop = "";
        public float HoldDuration => holdDuration;
        public string InteractionPrompt => GameLocalization.Text(promptInteractShop == "" ? "Open shop" : promptInteractShop);

        private DayBootstrapper _gameplay;
        private bool _hasGreeted;
        private int _purchasesThisVisit;

        /// <summary>The shopkeeper's upper body (this object's own collider); the shop view frames it on the right.</summary>
        public Vector3 KeeperFocusPoint => TryGetComponent(out Collider keeper)
            ? keeper.bounds.center + Vector3.up * (keeper.bounds.extents.y * 0.45f)
            : transform.position + Vector3.up * 1.6f;

        public static event Action<ShopStation> OnShopOpened;

        /// <summary>The station whose shop window is open (set by ShopUIController), null when none is.</summary>
        public static ShopStation Serving { get; internal set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Serving = null;

        private void Awake() => SetUpKeeperLook();

        private void Start() => _gameplay = NightShiftJanitor.Core.SceneLookup.Find<DayBootstrapper>();

        /// <summary>
        /// The shopkeeper follows the player with his head when they are near, like the guard, and turns a little
        /// toward them while the shop window is open. Bones come from ProceduralCharacterBody (1 spine, 2 chest,
        /// 3 head), else by name.
        /// </summary>
        private void SetUpKeeperLook()
        {
            Transform[] bones = TryGetComponent(out ProceduralCharacterBody body) ? body.Bones : null;
            Transform head = Bone(bones, 3, "Head");
            if (head == null) return;
            if (!TryGetComponent(out NpcLookAtPlayer look)) look = gameObject.AddComponent<NpcLookAtPlayer>();
            look.Configure(head, Bone(bones, 2, "Chest"), Bone(bones, 1, "Spine"));
            look.Engaged = () => Serving == this;
        }

        private Transform Bone(Transform[] bones, int index, string name)
        {
            if (bones != null && index < bones.Length && bones[index] != null) return bones[index];
            foreach (Transform bone in GetComponentsInChildren<Transform>(true))
                if (string.Equals(bone.name, name, StringComparison.OrdinalIgnoreCase)) return bone;
            return null;
        }

        private void Update()
        {
            var player = PlayerInputs.Instance;
            if (player == null || itemForSale == null || itemForSale.Length == 0 || Time.timeScale <= 0f ||
                (_gameplay != null && (!_gameplay.IsGameplayActive || _gameplay.IsGameplayPaused))) return;

            Vector3 offset = player.transform.position - (_tableTransform ? _tableTransform.position : transform.position);
            float distanceSquared = new Vector2(offset.x, offset.z).sqrMagnitude;
            float rearmDistance = greetingDistance + 1f;
            if (distanceSquared >= rearmDistance * rearmDistance) _hasGreeted = false;
            if (_hasGreeted || distanceSquared > greetingDistance * greetingDistance || Mathf.Abs(offset.y)>4f ||
                PlayerDialogueUI.IsInteractionActive || player.GetComponent<PlayerController>()?.HasScriptedControls==true) return;

            _hasGreeted = true;
            PlayerDialogueUI.ShowConversation(GameLocalization.Pair("Chủ cửa hàng","Shopkeeper"),(GameLocalization.Pair("Chào chú, cần gì cứ xem nhé.", "Hi there. Have a look around."),false));
        }

        /// <summary>
        /// The shop window closed (ShopUIController): the shopkeeper thanks the player once if anything was bought
        /// during this visit, instead of on every purchased item picked up from the counter.
        /// </summary>
        internal void FinishVisit()
        {
            if (_purchasesThisVisit <= 0) return;
            _purchasesThisVisit = 0;
            PlayerDialogueUI.ShowConversation(GameLocalization.Pair("Chủ cửa hàng","Shopkeeper"),(GameLocalization.Pair(
                "Cảm ơn chú, hẹn gặp lại.", "Thanks. See you again."),false));
        }

        public void Interact(GameObject interactor)
        {
            if (itemForSale.Length != 0)
            {                    
                _purchasesThisVisit = 0;
                // Fire event for ui to listen
                OnShopOpened?.Invoke(this);
                _hasGreeted=true;
                PlayerDialogueUI.ShowConversation(GameLocalization.Pair("Chủ cửa hàng","Shopkeeper"),(GameLocalization.Pair("Chú muốn mua gì? Cứ xem qua nhé.", "What can I get you? Have a look around."),false));
            }
        }
        public void SpawnPurchasedItem(BuyableItemDataSO itemDataSO)
        {
            if (itemDataSO == null || itemDataSO.WorldPrefab == null || _tableTransform == null || EconomySystem.Instance == null)
            {
                return;
            }

            if (!EconomySystem.Instance.TrySubtractMoney(itemDataSO.Price, $"Bought {itemDataSO.ItemName}"))
            {
                return;
            }

            Vector3 spawnPosition = _tableTransform.position;
            if (_tableTransform.TryGetComponent(out Collider tableCollider))
            {
                spawnPosition = new Vector3(tableCollider.bounds.center.x, tableCollider.bounds.max.y, tableCollider.bounds.center.z);
            }

            _purchasesThisVisit++;
            GameObject spawnedItem = Instantiate(itemDataSO.WorldPrefab, spawnPosition, _tableTransform.rotation);
            WorldItemPickup pickup = spawnedItem.GetComponentInChildren<WorldItemPickup>(true);
            if (pickup != null) pickup.AssignRuntimeSaveId(PurchaseIdPrefix + Guid.NewGuid().ToString("N"));
            else Debug.LogWarning($"Purchased item prefab '{spawnedItem.name}' has no WorldItemPickup and will not be included in mid-shift saves.", spawnedItem);
            Collider itemCollider = spawnedItem.GetComponentInChildren<Collider>();
            if (itemCollider != null)
            {
                spawnedItem.transform.position += Vector3.up * (spawnPosition.y - itemCollider.bounds.min.y);
            }
            PlayerDialogueUI.ShowConversation(GameLocalization.Pair("Chủ cửa hàng","Shopkeeper"),(GameLocalization.Pair(
                $"Của chú hết {NightShiftJanitor.UI.HudStyle.Money(itemDataSO.Price)}. Đồ ở trên bàn, chú nhớ lấy nhé.",
                $"That's {NightShiftJanitor.UI.HudStyle.Money(itemDataSO.Price)}. Your item's on the counter. Don't forget to pick it up."),false));
        }
    }
}
