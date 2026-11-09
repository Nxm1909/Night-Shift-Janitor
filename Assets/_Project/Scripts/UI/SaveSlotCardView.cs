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

        public void SetSelected(bool selected)
        {
            _isSelected = selected;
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
