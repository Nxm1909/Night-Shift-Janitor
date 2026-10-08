using NightShiftJanitor.Gameplay.Stress;
using TMPro;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    public sealed class MarceNotificationUI : MonoBehaviour
    {
        [SerializeField] private MarceLittleGame encounter;
        [SerializeField] private TMP_Text message;
        [SerializeField] private CanvasGroup panel;

        private void LateUpdate()
        {
            if (encounter == null || message == null || panel == null) return;
            string text = encounter.CanShowNotification ? encounter.NotificationText : string.Empty;
            message.text = text;
            panel.alpha = string.IsNullOrEmpty(text) ? 0f : 1f;
        }
    }
}
