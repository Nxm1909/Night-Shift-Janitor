using UnityEngine;
using System.Collections.Generic;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Core;
using UnityEngine.UI;
using TMPro;
using NightShiftJanitor.Gameplay.Economy;
using NightShiftJanitor.Scripts.UI;

namespace NightShiftJanitor.UI
{
    public class ShopUIController: MonoBehaviour
    {
        [Header("Shop UI References")]
        [SerializeField] private GameObject shopUI;
        [Tooltip("Object chứa các slot ui")]
        [SerializeField] private Transform slotsHolder;
        [SerializeField] private ShopSlotUI slotUITemplate;
        [SerializeField] private Button btn_close;

        [Header("Detail frame references")]
        [SerializeField] private Image img_itemIconDetailFrame;
        [SerializeField] private TMP_Text txt_itemName;
        [SerializeField] private TMP_Text txt_itemDescription;
        [SerializeField] private TMP_Text txt_itemPrice;
        [SerializeField] private Button btn_buyButton;

        [SerializeField] private TMP_Text balanceText;
        [SerializeField] private TMP_Text shopTitleText;

        private bool _isDetailFrameEnabled;
        private BuyableItemDataSO _selectedItem;
        private ShopStation _currentStation;
        private System.IDisposable _dialogueHud;
        private static readonly Dictionary<GameObject, ShopUIController> Owners = new();
        private bool CanPresent => shopUI != null && (!Owners.TryGetValue(shopUI, out var owner) || owner == null || owner == this);
        private bool OwnsUI => shopUI != null && Owners.TryGetValue(shopUI, out var owner) && owner == this;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOwners() => Owners.Clear();

        public bool IsOpen => shopUI != null && shopUI.activeSelf;

        private void ClaimControls()
        {
            if (Owners.TryGetValue(shopUI, out var previous) && previous != null) previous.ReleaseControls();
            Owners[shopUI] = this;
            btn_close.onClick.AddListener(OnCloseButtonClicked);
            btn_buyButton.onClick.AddListener(OnBuyButtonClicked);
        }

        private void ReleaseControls()
        {
            if (btn_close != null) btn_close.onClick.RemoveListener(OnCloseButtonClicked);
            if (btn_buyButton != null) btn_buyButton.onClick.RemoveListener(OnBuyButtonClicked);
            if (OwnsUI) Owners.Remove(shopUI);
        }
        private void OnEnable()
        {
            NightShiftJanitor.Localization.GameLocalization.Changed += RefreshLanguage;
            ShopStation.OnShopOpened += HandleOpenUI;
            EconomySystem.OnMoneyChanged += HandleMoneyChanged;
        }

        private void OnDisable()
        {
            _dialogueHud?.Dispose();_dialogueHud=null;
            ReleaseControls();
            NightShiftJanitor.Localization.GameLocalization.Changed -= RefreshLanguage;
            ShopStation.OnShopOpened -= HandleOpenUI;   
            EconomySystem.OnMoneyChanged -= HandleMoneyChanged;
        }
        private void DisplaySlotUI(BuyableItemDataSO[] items)
        {
            foreach (Transform child in slotsHolder)
            {
                Destroy(child.gameObject);
            }

            foreach (var item in items)
            {
                ShopSlotUI newSlot= Instantiate(slotUITemplate, slotsHolder);
                newSlot.gameObject.SetActive(true);

                //Init slot trong ui
                newSlot.SetUp(item, OnUpdateDetailFrame);
            }
        }
        private void OnUpdateDetailFrame(BuyableItemDataSO selectedItem)
        {
            _isDetailFrameEnabled = true;

            _selectedItem = selectedItem;

            img_itemIconDetailFrame.enabled = true;
            img_itemIconDetailFrame.sprite = selectedItem.Icon;

            txt_itemName.enabled = true;
            txt_itemName.text = selectedItem.ItemName;

            txt_itemDescription.enabled = true;
            txt_itemDescription.text = selectedItem.Description;

            txt_itemPrice.enabled = true;
            txt_itemPrice.text = NightShiftJanitor.Localization.GameLocalization.Format("Mua ${0}", selectedItem.Price);

            btn_buyButton.gameObject.SetActive(true);
            btn_buyButton.interactable = (EconomySystem.Instance.CurrentMoney >=  selectedItem.Price);
        }
        private void RefreshLanguage()
        {
            if (!CanPresent) return;
            RefreshBalance();
            if (IsOpen && _currentStation != null) DisplaySlotUI(_currentStation.ItemForSale);
            if (_isDetailFrameEnabled && _selectedItem != null) OnUpdateDetailFrame(_selectedItem);
        }

        //Adapter Method
        private void HandleMoneyChanged(int currentMoney)
        {
            if (!CanPresent) return;
            OnUpdateBuyButton(currentMoney);
            RefreshBalance();
        }

        //Update buyButton visual everytime player's money changes
        private void OnUpdateBuyButton(int currentMoney)
        {
            btn_buyButton.gameObject.SetActive(_isDetailFrameEnabled);
            btn_buyButton.interactable = _selectedItem != null && currentMoney >= _selectedItem.Price;
        }

        //Method for buybutton onClick event 
        private void OnBuyButtonClicked()
        {
            if(_currentStation != null && _selectedItem != null)
            {
                _currentStation.SpawnPurchasedItem(_selectedItem);
            }
        }
        private void HandleOpenUI(ShopStation station)
        {
            if(!CanPresent)return;
            ClaimControls();
            _dialogueHud??=PlayerDialogueUI.BeginInteraction();
            _currentStation = station;

            PlayerInputs.Instance?.SwitchUIActionMap();
            DisplaySlotUI(station.ItemForSale);
            shopUI.SetActive(true);
            ResetDetailFrame();
            RefreshBalance();
            if (station.ItemForSale.Length > 0) OnUpdateDetailFrame(station.ItemForSale[0]);
        }

        private void RefreshBalance()
        {
            if (shopTitleText != null) shopTitleText.text = NightShiftJanitor.Localization.GameLocalization.Pair("C\u1eecA H\u00c0NG", "SHOP");
            if (balanceText != null) balanceText.text = NightShiftJanitor.Localization.GameLocalization.Pair("S\u1ed0 D\u01af", "BALANCE") + "    $" + (EconomySystem.Instance != null ? EconomySystem.Instance.CurrentMoney : 0);
        }
        private void OnCloseButtonClicked()
        {
            CloseForCancel();
        }

        public void CloseForCancel()
        {
            if (shopUI != null && Owners.TryGetValue(shopUI, out var owner) && owner != null && owner != this)
            { owner.CloseForCancel(); return; }
            PlayerInputs.Instance?.SwitchPlayerActionMap();
            ReleaseControls();
            if (shopUI != null) shopUI.SetActive(false);
            _dialogueHud?.Dispose();_dialogueHud=null;
            _currentStation = null;
            ResetDetailFrame();
        }
        private void ResetDetailFrame()
        {
            _isDetailFrameEnabled = false;
            _selectedItem = null;

            txt_itemDescription.enabled = false;
            txt_itemName.enabled = false;
            txt_itemPrice.enabled = false;
            img_itemIconDetailFrame.enabled = false;
            btn_buyButton.gameObject.SetActive(false);
            btn_buyButton.interactable = false;
        }
    }
}
