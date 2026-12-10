using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>Displays one save snapshot; selection remains owned by MenuScreenController.</summary>
    public sealed class SaveSlotCardView : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, ISelectHandler, IDeselectHandler
    {
        [SerializeField] private Button button;
        [SerializeField] private Image cardImage;
        [SerializeField] private Image selectedOverlay;
        [SerializeField] private Text titleText;
        [SerializeField] private Text detailText;
        [SerializeField] private Text badgeText;

        private Color _titleNormalColor;
        private Color _detailNormalColor;
        private Color _badgeNormalColor;
        private bool _hasCachedColors;
        private bool _pointerInside;
        private bool _isSelected;

        // Cassette-tape look (load screen): fixed ink on a paper label, white frame + red ▶ when selected.
        private bool _tape;
        private Outline _frame;
        private Image _tapeArrow;
        private CanvasGroup _tapeGroup;
        private static readonly Color TapeBody = new Color32(23, 24, 27, 255);
        private static readonly Color TapePaper = new Color32(214, 207, 187, 255);
        private static readonly Color TapeInk = new Color32(38, 34, 29, 255);
        private static readonly Color TapeInkDim = new Color32(74, 68, 60, 255);
        private static readonly Color TapeRed = new Color32(138, 28, 20, 255);

        public Button Button => button;

        private void Awake() => CacheNormalTextColors();

        public void Set(string title, string badge, string details, bool interactable, bool selected)
        {
            if (titleText != null) titleText.text = title;
            if (badgeText != null) badgeText.text = badge;
            if (detailText != null) detailText.text = details;
            if (button != null) button.interactable = interactable;
            SetSelected(selected);
        }

        /// <summary>
        /// Turns the card into a cassette: labelled spine ("01", "A"...), paper label (title, badge, save time, stats),
        /// two reels. Safe to call again on the same card.
        /// </summary>
        public void ApplyTapeStyle(int index, string stats) => ApplyTapeStyle((index + 1).ToString("00"), stats);

        public void ApplyTapeStyle(string spineLabel, string stats)
        {
            _tape = true;
            if (button != null) button.transition = Selectable.Transition.None;
            if (cardImage != null) { cardImage.sprite = null; cardImage.color = TapeBody; }
            if (selectedOverlay != null) selectedOverlay.enabled = false;
            _frame = GetComponent<Outline>();
            if (_frame != null) { _frame.effectDistance = new Vector2(2f, -2f); _frame.useGraphicAlpha = false; }
            if (!TryGetComponent(out _tapeGroup)) _tapeGroup = gameObject.AddComponent<CanvasGroup>();
            Font font = titleText != null ? titleText.font : null;

            Image spine = HorrorScreens.Sprite(transform, "TapeSpine", "check_done");
            spine.sprite = null;
            spine.preserveAspect = false;
            spine.color = new Color32(34, 35, 40, 255);
            Stretch(spine.rectTransform, new Vector2(0f, 0f), new Vector2(0.045f, 1f));
            spine.transform.SetSiblingIndex(0);
            Text number = HorrorScreens.Label(spine.transform, "TapeNumber", font, 30, new Color32(242, 242, 238, 150), TextAnchor.MiddleCenter);
            Stretch(number.rectTransform, Vector2.zero, Vector2.one);
            number.text = spineLabel;

            Image paper = transform.Find("ReadingSurface")?.GetComponent<Image>();
            if (paper != null)
            {
                // The prefab ships this backing disabled and above the title; show it under the label text.
                paper.enabled = true;
                paper.sprite = null;
                paper.transform.SetSiblingIndex(1);
                paper.color = TapePaper;
                Stretch(paper.rectTransform, new Vector2(0.06f, 0.13f), new Vector2(0.80f, 0.87f));
                paper.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -0.4f);
            }

            StyleText(titleText, new Vector2(0.075f, 0.50f), new Vector2(0.55f, 0.84f), 44, TextAnchor.LowerLeft, TapeInk);
            // Badge at the top edge of the label: the stats below grow upward, and Vietnamese stacked marks
            // ("Căng thẳng") reached the badge's lower marks ("TỰ ĐỘNG LƯU").
            StyleText(badgeText, new Vector2(0.45f, 0.60f), new Vector2(0.785f, 0.865f), 22, TextAnchor.UpperRight, TapeRed);
            StyleText(detailText, new Vector2(0.075f, 0.17f), new Vector2(0.60f, 0.47f), 24, TextAnchor.UpperLeft, TapeInkDim);
            Text statsText = HorrorScreens.Label(transform, "TapeStats", font, 26, TapeInk, TextAnchor.LowerRight);
            Stretch(statsText.rectTransform, new Vector2(0.55f, 0.15f), new Vector2(0.785f, 0.60f));
            statsText.text = stats;
            statsText.lineSpacing = 1f;

            for (int i = 0; i < 2; i++)
            {
                Image reel = HorrorScreens.Sprite(transform, "TapeReel" + i, "reel");
                float x = 0.86f + i * 0.065f;
                Stretch(reel.rectTransform, new Vector2(x - 0.025f, 0.25f), new Vector2(x + 0.025f, 0.75f));
            }

            _tapeArrow = HorrorScreens.Sprite(transform, "TapeCursor", "cursor_arrow");
            HorrorScreens.Place(_tapeArrow.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(30f, 30f));
            RefreshTape();
        }

        private static void Stretch(RectTransform rect, Vector2 min, Vector2 max)
        {
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void StyleText(Text text, Vector2 min, Vector2 max, int size, TextAnchor anchor, Color color)
        {
            if (text == null) return;
            Stretch(text.rectTransform, min, max);
            text.fontSize = size;
            text.alignment = anchor;
            text.color = color;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            foreach (Shadow effect in text.GetComponents<Shadow>()) effect.enabled = false;
        }

        private void RefreshTape()
        {
            bool interactable = button == null || button.interactable;
            bool focused = interactable && (_isSelected || _pointerInside ||
                (button != null && EventSystem.current != null && EventSystem.current.currentSelectedGameObject == button.gameObject));
            if (_frame != null) _frame.effectColor = _isSelected ? new Color32(242, 242, 238, 255) : new Color32(42, 43, 48, 255);
            if (_tapeArrow != null) _tapeArrow.enabled = _isSelected;
            if (_tapeGroup != null) _tapeGroup.alpha = !interactable ? 0.45f : focused || _isSelected ? 1f : 0.8f;
        }

        public void SetSelected(bool selected)
        {
            _isSelected = selected;
            if (_tape)
            {
                if (selected && button != null && button.isActiveAndEnabled && button.interactable) button.Select();
                RefreshTape();
                return;
            }
            if (selectedOverlay != null)
            {
                selectedOverlay.enabled = selected;
                selectedOverlay.color = selected ? new Color32(215, 219, 215, 255) : Color.clear;
            }
            if (cardImage != null && selectedOverlay == null)
                cardImage.sprite = selected ? GetSelectedSprite() : GetNormalSprite();
            if (selected && button != null && button.isActiveAndEnabled && button.interactable)
                button.Select();
            RefreshTextContrast();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            _pointerInside = true;
            RefreshTextContrast();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            _pointerInside = false;
            RefreshTextContrast();
        }

        public void OnSelect(BaseEventData eventData) => RefreshTextContrast();

        public void OnDeselect(BaseEventData eventData) => RefreshTextContrast();

        private void CacheNormalTextColors()
        {
            if (_hasCachedColors) return;
            _titleNormalColor = titleText != null ? titleText.color : Color.white;
            _detailNormalColor = detailText != null ? detailText.color : Color.white;
            _badgeNormalColor = badgeText != null ? badgeText.color : Color.white;
            _hasCachedColors = true;
        }

        private void RefreshTextContrast()
        {
            if (_tape) { RefreshTape(); return; }
            CacheNormalTextColors();
            bool lightSurface = (_pointerInside && (button == null || button.interactable)) ||
                (button != null && EventSystem.current != null &&
                 EventSystem.current.currentSelectedGameObject == button.gameObject);
            Color textColor = lightSurface ? new Color32(8, 8, 8, 255) : Color.clear;
            if (titleText != null) titleText.color = lightSurface ? textColor : _titleNormalColor;
            if (detailText != null) detailText.color = lightSurface ? textColor : _detailNormalColor;
            if (badgeText != null) badgeText.color = lightSurface ? textColor : _badgeNormalColor;
        }

        private Sprite GetSelectedSprite() => GetComponentInParent<MenuScreenView>()?.SaveCardSelected;
        private Sprite GetNormalSprite() => GetComponentInParent<MenuScreenView>()?.SaveCardNormal;
    }
}
