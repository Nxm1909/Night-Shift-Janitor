using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>Displays one save snapshot; selection remains owned by MenuScreenController.</summary>
    public sealed class SaveSlotCardView : MonoBehaviour
    {
        [SerializeField] private Button button;
        [SerializeField] private Image cardImage;
        [SerializeField] private Image selectedOverlay;
        [SerializeField] private Text titleText;
        [SerializeField] private Text detailText;
        [SerializeField] private Text badgeText;

        public Button Button => button;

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
            if (selectedOverlay != null) selectedOverlay.enabled = selected;
            if (cardImage != null && selectedOverlay == null)
                cardImage.sprite = selected ? GetSelectedSprite() : GetNormalSprite();
        }

        private Sprite GetSelectedSprite() => GetComponentInParent<MenuScreenView>()?.SaveCardSelected;
        private Sprite GetNormalSprite() => GetComponentInParent<MenuScreenView>()?.SaveCardNormal;
    }
}
