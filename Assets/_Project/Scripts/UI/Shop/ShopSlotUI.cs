using System;
using TMPro;
using NightShiftJanitor.Core;
using NightShiftJanitor.UI;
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

        private HorrorMenuCursor _cursor;

        public BuyableItemDataSO Item { get; private set; }

        public void SetUp(BuyableItemDataSO itemData, Action<BuyableItemDataSO> onSlotClicked)
        {
            Item = itemData;
            ApplyHorrorLayout();
            img_itemIcon.sprite = itemData.Icon;
            img_itemIcon.color = Color.white;
            if (itemNameText != null) itemNameText.text = itemData.ItemName;
            if (priceText != null) priceText.text = HudStyle.Money(itemData.Price);

            btn_slot.onClick.RemoveAllListeners();
            btn_slot.onClick.AddListener(() =>
            {
                //Fire event ve ShopUiController de hien thi tren detail frame
                onSlotClicked?.Invoke(itemData);
            });
        }

        /// <summary>Marks the item shown in the detail block with the menu ▶.</summary>
        public void SetSelected(bool selected) => _cursor?.SetSelected(selected);

        /// <summary>A plain menu row like the pause screen: icon, name with the red ▶ cursor, price on the right.</summary>
        private void ApplyHorrorLayout()
        {
            if (_cursor != null) return;
            if (TryGetComponent(out LayoutElement row)) row.preferredHeight = row.minHeight = 64f;
            foreach (Outline outline in GetComponentsInChildren<Outline>(true)) outline.enabled = false;

            RectTransform icon = img_itemIcon.rectTransform;
            icon.anchorMin = icon.anchorMax = new Vector2(0f, 0.5f);
            icon.pivot = new Vector2(0f, 0.5f);
            icon.anchoredPosition = new Vector2(24f, 0f);
            icon.sizeDelta = new Vector2(48f, 48f);
            img_itemIcon.preserveAspect = true;

            StyleText(itemNameText, 34f, TextAlignmentOptions.MidlineLeft, new Vector2(130f, 0f), new Vector2(-230f, 0f));
            StyleText(priceText, 30f, TextAlignmentOptions.MidlineRight, new Vector2(0f, 0f), new Vector2(-8f, 0f));
            if (priceText != null)
            {
                RectTransform price = priceText.rectTransform;
                price.anchorMin = new Vector2(1f, 0f);
                price.offsetMin = new Vector2(-220f, 0f);
                priceText.color = HorrorScreens.MenuDim;
            }
            _cursor = HorrorMenuCursor.Attach(btn_slot, 26f);
        }

        private static void StyleText(TMP_Text text, float size, TextAlignmentOptions alignment, Vector2 offsetMin, Vector2 offsetMax)
        {
            if (text == null) return;
            RectTransform rect = text.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            text.enableAutoSizing = false;
            text.fontSize = size;
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
            HudStyle.Outline(text);
        }
    }
}
