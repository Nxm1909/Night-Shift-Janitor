using UnityEngine;
using UnityEngine.UI;
using NightShiftJanitor.Gameplay.Economy;
using TMPro;

namespace NightShiftJanitor.UI
{
    /// <summary>Bottom-right money readout: a torn, blood-stained banknote and the amount in đồng.</summary>
    public class WalletUI: MonoBehaviour
    {
        [SerializeField] private TMP_Text moneyText;
        [SerializeField] private Image walletIcon;
        [SerializeField, Min(16f)] private float iconWidth = 72f;
        [SerializeField, Min(0f)] private float iconGap = 14f;

        private PlayerDataManager _playerDataManager;

        private const float RowHeight = 56f;

        private void Awake() => ApplyHorrorLayout();

        /// <summary>Lays out the banknote + amount row. Safe to call again; the Editor bakes it into the scene.</summary>
        public void ApplyHorrorLayout()
        {
            if (walletIcon == null) walletIcon = transform.Find("WalletIcon")?.GetComponent<Image>();
            var root = (RectTransform)transform;
            root.anchorMin = root.anchorMax = new Vector2(1f, 0f);
            root.pivot = new Vector2(1f, 0f);
            root.anchoredPosition = new Vector2(-45f, 39f);
            root.sizeDelta = new Vector2(420f, 70f);

            if (moneyText != null)
            {
                RectTransform label = moneyText.rectTransform;
                label.anchorMin = label.anchorMax = new Vector2(1f, 0f);
                label.pivot = new Vector2(1f, 0f);
                label.anchoredPosition = Vector2.zero;
                label.sizeDelta = new Vector2(320f, RowHeight);
                // Middle alignment so the note and the digits share one centre line.
                moneyText.alignment = TextAlignmentOptions.Right;
                moneyText.enableAutoSizing = false;
                moneyText.fontSize = 39f;
                moneyText.fontStyle = FontStyles.Normal;
                moneyText.color = HudStyle.Text;
                if (!Application.isPlaying) moneyText.text = HudStyle.Money(0);
                HudStyle.Outline(moneyText);
            }

            if (walletIcon != null)
            {
                walletIcon.sprite = HudStyle.Sprite("bill_blood");
                walletIcon.preserveAspect = true;
                walletIcon.raycastTarget = false;
                RectTransform icon = walletIcon.rectTransform;
                icon.anchorMin = icon.anchorMax = new Vector2(1f, 0f);
                icon.pivot = new Vector2(1f, 0.5f);
                float h = walletIcon.sprite != null ? iconWidth * walletIcon.sprite.rect.height / walletIcon.sprite.rect.width : iconWidth;
                icon.sizeDelta = new Vector2(iconWidth, h);
                PlaceIcon();
            }
        }

        // The amount rolls (NumberRollingDOTween), so keep the note just left of whatever is shown this frame.
        private void PlaceIcon()
        {
            if (walletIcon == null || moneyText == null) return;
            float width = moneyText.GetPreferredValues(moneyText.text).x;
            // The bill itself fills the upper ~70% of the sprite (the blood drip hangs below it), so the sprite
            // centre sits lower than the text centre by that offset to put the bill on the digits' centre line.
            float billOffset = walletIcon.rectTransform.rect.height * (0.5f - 48f / 128f);
            walletIcon.rectTransform.anchoredPosition = new Vector2(-(width + iconGap), RowHeight * 0.5f - billOffset);
        }

        private void OnEnable()
        {
            EconomySystem.OnMoneyChanged += UpdateMoneyText;
            BindPlayerDataManager();
        }
        private void OnDisable()
        {
            EconomySystem.OnMoneyChanged -= UpdateMoneyText;
            if (_playerDataManager != null) _playerDataManager.DataChanged -= RefreshFromSave;
        }
        private void Start()
        {
            BindPlayerDataManager();
            if (EconomySystem.Instance != null)
            {
                UpdateMoneyText(EconomySystem.Instance.CurrentMoney);
            }
        }

        private void LateUpdate() => PlaceIcon();

        private void UpdateMoneyText(int currentTotalMoney)
        {
            moneyText.text = HudStyle.Money(currentTotalMoney);
        }

        private void BindPlayerDataManager()
        {
            PlayerDataManager liveManager = PlayerDataManager.Instance;
            if (liveManager == null || liveManager == _playerDataManager) return;
            if (_playerDataManager != null) _playerDataManager.DataChanged -= RefreshFromSave;
            _playerDataManager = liveManager;
            _playerDataManager.DataChanged += RefreshFromSave;
        }

        private void RefreshFromSave(PlayerSaveData _)
        {
            if (EconomySystem.Instance != null) UpdateMoneyText(EconomySystem.Instance.CurrentMoney);
        }
    }
}
