using NightShiftJanitor.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// "ĐANG LƯU…" in the bottom-right corner, just above the wallet, for a moment after the game saves by itself
    /// (start of the day, start of the shift), like the autosave notice of most games. Same font and soft white as
    /// the rest of the HUD; the dots step so it reads as working. Builds its own overlay canvas.
    /// </summary>
    public sealed class AutosaveIndicator : MonoBehaviour
    {
        const float FadeIn = 0.2f, Hold = 1.8f, FadeOut = 0.45f;

        private CanvasGroup _group;
        private TMP_Text _label;
        private float _shownAt = -100f;

        private void Awake()
        {
            var canvasObject = new GameObject("AutosaveIndicator", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
            canvasObject.transform.SetParent(transform, false);
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 120;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _group = canvasObject.GetComponent<CanvasGroup>();
            _group.alpha = 0f;
            _group.blocksRaycasts = false;
            _group.interactable = false;

            var labelObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            var rect = (RectTransform)labelObject.transform;
            rect.SetParent(canvasObject.transform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-45f, 104f);   // above the wallet (-45, 39)
            rect.sizeDelta = new Vector2(420f, 40f);
            _label = labelObject.GetComponent<TextMeshProUGUI>();
            TMP_FontAsset font = Resources.Load<TMP_FontAsset>("UI/Departure Mono Viet");
            if (font != null) _label.font = font;
            _label.fontSize = 26f;
            _label.alignment = TextAlignmentOptions.BottomRight;
            _label.color = HudStyle.Text;
            _label.raycastTarget = false;
            _label.textWrappingMode = TextWrappingModes.NoWrap;
            HudStyle.Outline(_label);
        }

        /// <summary>Shows the notice for a couple of seconds.</summary>
        public void Show() => _shownAt = Time.unscaledTime;

        private void Update()
        {
            float age = Time.unscaledTime - _shownAt;
            float alpha = age < 0f ? 0f
                : age < FadeIn ? age / FadeIn
                : age < FadeIn + Hold ? 1f
                : age < FadeIn + Hold + FadeOut ? 1f - (age - FadeIn - Hold) / FadeOut
                : 0f;
            _group.alpha = alpha;
            if (alpha <= 0f) return;
            int dots = 1 + Mathf.FloorToInt(age / 0.35f) % 3;
            _label.text = GameLocalization.Pair("ĐANG LƯU", "SAVING") + new string('.', dots).PadRight(3);
        }
    }
}
