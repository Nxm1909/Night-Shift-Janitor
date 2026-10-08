using NightShiftJanitor.Gameplay.Stress;
using TMPro;
using UnityEngine;
using NightShiftJanitor.Localization;

namespace NightShiftJanitor.UI
{
    public sealed class MarceNotificationUI : MonoBehaviour
    {
        [SerializeField] private MarceLittleGame encounter;
        [SerializeField] private TMP_Text message;
        [SerializeField] private CanvasGroup panel;

        private void Awake()
        {
            if (panel == null || !(panel.transform is RectTransform rect)) return;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -70f);
        }

        private void LateUpdate()
        {
            if (encounter == null || message == null || panel == null) return;
            string text = encounter.CanShowNotification ? encounter.NotificationText : string.Empty;
            switch (text)
            {
                case "có gì đó vừa xuất hiện":
                    text = GameLocalization.Pair(text, "Something just appeared"); break;
                case "Marce đã giận":
                    text = GameLocalization.Pair(text, "Marce is angry"); break;
                case "hãy nói chuyện với cô ấy":
                    text = GameLocalization.Pair(text, "Talk to her"); break;
                default:
                    if (!string.IsNullOrEmpty(text) && text.StartsWith("Bạn vừa bỏ lỡ điều gì đó ("))
                        text = string.Format(GameLocalization.Pair("Bạn vừa bỏ lỡ điều gì đó ({0}/3)",
                            "You just missed something ({0}/3)"), encounter.MissCount);
                    break;
            }
            message.text = text;
            panel.alpha = string.IsNullOrEmpty(text) ? 0f : 1f;
        }
    }
}
