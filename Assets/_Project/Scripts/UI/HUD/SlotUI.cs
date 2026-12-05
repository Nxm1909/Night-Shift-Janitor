using UnityEngine.UI;
using TMPro;
using System;
using UnityEngine.EventSystems;
using UnityEngine;
using NightShiftJanitor.Core;

namespace NightShiftjanitor.UI
{
    public class SlotUI : MonoBehaviour
    {
        [Header("UI References")]
        [SerializeField] private Image slotFrameImage;
        [SerializeField] private Image itemIconImage;
        [SerializeField] private TextMeshProUGUI itemCountText;
        [SerializeField] private GameObject selectionHighlight;
        [Tooltip("Số phím (1-5) của ô. Ô trống: số to kín ô; có vật phẩm: ẩn số.")]
        [SerializeField] private TMP_Text keyText;
        [SerializeField, Min(8f)] private float emptyKeyFontSize = 72f;
        [Tooltip("Độ mờ của số phím khi ô trống (0 = ẩn, 1 = rõ hẳn).")]
        [SerializeField, Range(0f, 1f)] private float emptyKeyOpacity = 0.25f;

        private void Awake()
        {
            ApplyKeyLayout();
            RefreshKey(itemIconImage != null && itemIconImage.enabled && itemIconImage.sprite != null);
        }

        /// <summary>Centres the slot number over the whole slot. Safe to call again; the Editor bakes it into the scene.</summary>
        public void ApplyKeyLayout()
        {
            if (keyText == null) keyText = transform.Find("Key_Text")?.GetComponent<TMP_Text>();
            if (keyText == null) return;
            RectTransform rect = keyText.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            keyText.text = keyText.text.Trim();
            keyText.alignment = TextAlignmentOptions.Center;
            keyText.enableAutoSizing = false;
            keyText.fontSize = emptyKeyFontSize;
            // A faint watermark number: it marks the slot without competing with the scene.
            keyText.color = new Color(1f, 1f, 1f, emptyKeyOpacity);
            keyText.raycastTarget = false;
        }

        private void RefreshKey(bool hasItem)
        {
            if (keyText != null) keyText.gameObject.SetActive(!hasItem);
        }

        public void SetItem(ItemDataSO item, int count)
        {
            itemIconImage.enabled = true;
            itemIconImage.sprite = item.Icon;
            RefreshKey(true);
            //Chỉ set quantity text đối với item nào có số lượng lớn hơn 1
            if (count > 1)
            {
                itemCountText.text = "x" + count.ToString();
            }
            else
            {
                itemCountText.text = "";
            }
        }
        public void ClearSlot()
        {
            itemIconImage.sprite = null;
            itemIconImage.enabled = false;
            itemCountText.text = "";
            RefreshKey(false);
        }

        public void SetSelected(bool isSelected)
        {
            selectionHighlight.SetActive(isSelected);
        }
    }
}
