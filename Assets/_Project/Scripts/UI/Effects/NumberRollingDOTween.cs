using UnityEngine;
using TMPro;
using DG.Tweening;
using NightShiftJanitor.Gameplay.Economy;

namespace NightShiftJanitor.UI.Effects
{
    /// <summary>
    /// Hiệu ứng số tiền chạy tăng/giảm dần mượt mà bằng DOTween.
    /// Gắn trực tiếp lên GameObject chứa TextMeshProUGUI hoặc TMP_Text.
    /// </summary>
    [RequireComponent(typeof(TMP_Text))]
    public class NumberRollingDOTween : MonoBehaviour
    {
        [Header("Settings")]
        [Tooltip("Thời gian để số chạy từ giá trị cũ đến mới (giây)")]
        [SerializeField] private float rollDuration = 0.4f;

        [Tooltip("Kiểu gia tốc mượt của hoạt ảnh")]
        [SerializeField] private Ease easeType = Ease.OutQuad;

        [Tooltip("Hậu tố đơn vị (ví dụ: '$')")]
        [SerializeField] private string suffix = "$";

        [Tooltip("Tiền tố đơn vị (để trống nếu không dùng)")]
        [SerializeField] private string prefix = "";

        private TMP_Text textComponent;
        private int currentDisplayedValue = 0;
        private Tween rollTween;
        private PlayerDataManager _playerDataManager;

        private void Awake()
        {
            textComponent = GetComponent<TMP_Text>();
        }

        private void OnEnable()
        {
            EconomySystem.OnMoneyChanged += AnimateToNewMoney;
            BindPlayerDataManager();
        }

        private void OnDisable()
        {
            EconomySystem.OnMoneyChanged -= AnimateToNewMoney;
            if (_playerDataManager != null) _playerDataManager.DataChanged -= RefreshFromSave;
            rollTween?.Kill();
        }

        private void Start()
        {
            BindPlayerDataManager();
            if (EconomySystem.Instance != null)
            {
                currentDisplayedValue = EconomySystem.Instance.CurrentMoney;
                textComponent.text = $"{prefix}{currentDisplayedValue:N0}{suffix}";
            }
        }

        private void AnimateToNewMoney(int targetValue)
        {
            rollTween?.Kill();

            // Interpolate từ giá trị hiện tại đến giá trị mới
            rollTween = DOTween.To(() => currentDisplayedValue, x =>
            {
                currentDisplayedValue = x;
                textComponent.text = $"{prefix}{currentDisplayedValue:N0}{suffix}";
            }, targetValue, rollDuration)
            .SetEase(easeType)
            .SetUpdate(true);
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
            if (EconomySystem.Instance == null || textComponent == null) return;
            rollTween?.Kill();
            currentDisplayedValue = EconomySystem.Instance.CurrentMoney;
            textComponent.text = $"{prefix}{currentDisplayedValue:N0}{suffix}";
        }
    }
}
