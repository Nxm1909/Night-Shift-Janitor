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

        public void SetItem(ItemDataSO item, int count)
        {
            itemIconImage.enabled = true;
            itemIconImage.sprite = item.Icon;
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
        }

        public void SetSelected(bool isSelected)
        {
            selectionHighlight.SetActive(isSelected);
        }
    }
}
