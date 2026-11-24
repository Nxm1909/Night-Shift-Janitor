using System;
using TMPro;
using NightShiftJanitor.Core;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.Scripts.UI
{
    public class ShopSlotUI : MonoBehaviour
    {
        [SerializeField] private Image img_itemIcon;
        [SerializeField] private Button btn_slot;
        [SerializeField] private TMP_Text itemNameText;
        [SerializeField] private TMP_Text priceText;

        public void SetUp(BuyableItemDataSO itemData, Action<BuyableItemDataSO> onSlotClicked)
        {
            img_itemIcon.sprite = itemData.Icon;
            img_itemIcon.color = Color.white;
            if (itemNameText != null) itemNameText.text = itemData.ItemName;
            if (priceText != null) priceText.text = "$" + itemData.Price;

            btn_slot.onClick.RemoveAllListeners();
            btn_slot.onClick.AddListener(() =>
            {
                //Fire event ve ShopUiController de hien thi tren detail frame
                onSlotClicked?.Invoke(itemData);
            });

        }
    }
}
