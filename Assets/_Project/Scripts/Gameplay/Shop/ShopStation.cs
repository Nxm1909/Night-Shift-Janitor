using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay.Economy;
using System;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    public class ShopStation : MonoBehaviour, IInteractable
    {
        [SerializeField] private BuyableItemDataSO[] itemForSale;
        [SerializeField] private Transform _tableTransform;
        public BuyableItemDataSO[] ItemForSale => itemForSale;
        [SerializeField] private float holdDuration = 0f;
        [SerializeField] private string promptInteractShop = "";
        public float HoldDuration => holdDuration;
        public string InteractionPrompt => promptInteractShop == "" ? "Open shop" : promptInteractShop;

        public static event Action<ShopStation> OnShopOpened;
        public void Interact(GameObject interactor)
        {
            if (itemForSale.Length != 0)
            {                    
                // Fire event for ui to listen
                OnShopOpened?.Invoke(this);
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

            GameObject spawnedItem = Instantiate(itemDataSO.WorldPrefab, spawnPosition, _tableTransform.rotation);
            Collider itemCollider = spawnedItem.GetComponentInChildren<Collider>();
            if (itemCollider != null)
            {
                spawnedItem.transform.position += Vector3.up * (spawnPosition.y - itemCollider.bounds.min.y);
            }
        }
    }
}
