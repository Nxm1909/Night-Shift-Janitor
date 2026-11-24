using NightShiftJanitor.Gameplay.Stress;
using UnityEngine;
using TMPro;
using NightShiftJanitor.Localization;

namespace NightShiftJanitor.UI
{
    public sealed class SmillyChaseUI : MonoBehaviour
    {
        [SerializeField] private SmillyChaseEncounter encounter;
        [SerializeField] private CanvasGroup banner;
        [SerializeField] private CanvasGroup warning;
        [SerializeField] private CanvasGroup blackFlash;
        [SerializeField] private SmillyFirstEntryEncounter classroomEncounter;
        private TMP_Text _bannerText;
        private TMP_Text _warningText;
        private TextMeshProUGUI _classroomWarning;
        private void Awake()
        {
            if (banner != null) _bannerText = banner.GetComponentInChildren<TMP_Text>(true);
            if (warning != null) _warningText = warning.GetComponentInChildren<TMP_Text>(true);
            if (classroomEncounter == null) return;

            var message = new GameObject("Smilly light warning", typeof(RectTransform));
            message.transform.SetParent(transform, false);
            var rect = (RectTransform)message.transform;
            rect.anchorMin = new Vector2(0.08f, 1f);
            rect.anchorMax = new Vector2(0.92f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -48f);
            rect.sizeDelta = new Vector2(0f, 76f);
            _classroomWarning = message.AddComponent<TextMeshProUGUI>();
            if (_warningText != null) _classroomWarning.font = _warningText.font;
            _classroomWarning.alignment = TextAlignmentOptions.Top;
            _classroomWarning.color = new Color(1f, 0.22f, 0.22f);
            _classroomWarning.fontStyle = FontStyles.Bold;
            _classroomWarning.fontSize = 36f;
            _classroomWarning.enableAutoSizing = true;
            _classroomWarning.fontSizeMin = 24f;
            _classroomWarning.fontSizeMax = 36f;
            _classroomWarning.raycastTarget = false;
            message.SetActive(false);
        }
        private void LateUpdate()
        {
            if (_classroomWarning != null)
            {
                bool show = classroomEncounter != null && classroomEncounter.ShowLightWarning;
                if (show) _classroomWarning.text = GameLocalization.Pair(
                    "Bạn thấy bất an. Tốt hơn hết là bật đèn.",
                    "You feel uneasy. Better turn on the light.");
                _classroomWarning.gameObject.SetActive(show);
            }
            if (encounter == null) return;
            if (_bannerText != null) _bannerText.text = GameLocalization.Pair(
                "CHẠY NHƯNG ĐỪNG QUÊN TẮT ĐÈN!!!", "RUN, BUT DON'T FORGET TO TURN OFF THE LIGHTS!!!");
            if (_warningText != null) _warningText.text = GameLocalization.Pair(
                "Xin hãy tắt tất cả các đèn", "Please turn off all the lights");
            banner.alpha = encounter.ShowChaseBanner ? 1 : 0;
            warning.alpha = encounter.ShowElevatorWarning ? 1 : 0;
            blackFlash.alpha = encounter.ShowBlackFlash ? 1 : 0;
        }
    }
}
