using UnityEngine.UI;
using TMPro;
using System;
using UnityEngine.EventSystems;
using UnityEngine;

namespace NightShiftjanitor.UI
{
    public class SlotUI : MonoBehaviour
    {
        [Header("UI References")]
        [SerializeField] private Image slotFrameImage;
        [SerializeField] private Image itemIconImage;
        [SerializeField] private TextMeshProUGUI itemCounText;
        [SerializeField] private GameObject selectionHighlight;

        private int _slotIndex;
        private Action<int> _onSlotClickedCallback;

        /// <summary>
        // khởi tạo chỉ số slot và sự kiện click
        /// </summary>
        public void InitSlot(int index, Action<int> onClicked)
        {
            
        }
    }
}
