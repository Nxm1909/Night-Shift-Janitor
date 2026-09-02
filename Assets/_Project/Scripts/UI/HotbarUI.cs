using NightShiftjanitor.UI;
using UnityEngine;

public class HotbarUI : MonoBehaviour
{
    [Tooltip("Kéo thả các ui object chứa SlotUI class lần lượt theo thứ tự vào đây")]
    [SerializeField] private SlotUI[] slots;

    private void HandleSlotChanged(int activeIndex)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i].SetSelected(i == activeIndex);
        }
    }
}
