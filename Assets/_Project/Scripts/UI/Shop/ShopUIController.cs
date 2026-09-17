using UnityEngine;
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


        private void Awake()
        {
            btn_close.onClick.AddListener(OnCloseButtonClicked);
        }
        private void OnEnable()
        {
            ShopStation.OnShopOpened += HandleOpenUI;
        }

        private void OnDisable()
        {
            ShopStation.OnShopOpened -= HandleOpenUI;   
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
            img_itemIconDetailFrame.enabled = true;
            img_itemIconDetailFrame.sprite = selectedItem.Icon;

            txt_itemName.enabled = true;
            txt_itemName.text = selectedItem.name;

            txt_itemDescription.enabled = true;
            txt_itemDescription.text = selectedItem.Description;

            txt_itemPrice.enabled = true;
            txt_itemPrice.text = $"Buy ${selectedItem.Price}";

            btn_buyButton.gameObject.SetActive(true);
            btn_buyButton.interactable = (EconomySystem.Instance.CurrentMoney >=  selectedItem.Price);
        }
        private void HandleOpenUI(ShopStation station)
        {
            PlayerInputs.Instance?.SwitchUIActionMap();
            DisplaySlotUI(station.ItemForSale);
            shopUI.SetActive(true);
            ResetDetailFrame();
        }
        private void OnCloseButtonClicked()
        {
            PlayerInputs.Instance?.SwitchPlayerActionMap();
            shopUI.SetActive(false);
            ResetDetailFrame();
        }
        private void ResetDetailFrame()
        {
            txt_itemDescription.enabled = false;
            txt_itemName.enabled = false;
            txt_itemPrice.enabled = false;
            img_itemIconDetailFrame.enabled = false;
            btn_buyButton.gameObject.SetActive(false);
            btn_buyButton.enabled = false;
        }
    }
}