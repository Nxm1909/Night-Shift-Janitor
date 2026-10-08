using System;
using NightShiftJanitor.Core;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.Scripts.UI
{
    public class ShopSlotUI : MonoBehaviour
    {
        [SerializeField] private Image img_itemIcon;
        [SerializeField] private Button btn_slot;

        public void SetUp(BuyableItemDataSO itemData, Action<BuyableItemDataSO> onSlotClicked)
        {
            img_itemIcon.sprite = itemData.Icon;

            btn_slot.onClick.RemoveAllListeners();
            btn_slot.onClick.AddListener(() =>
            {
                //Fire event ve ShopUiController de hien thi tren detail frame
                onSlotClicked?.Invoke(itemData);
            });

        }
    }
}
