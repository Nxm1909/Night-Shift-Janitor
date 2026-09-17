using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;
using System;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    public class ShopStation : MonoBehaviour, IInteractable
    {
        [SerializeField] private BuyableItemDataSO[] itemForSale;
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
    }
}
