using UnityEngine;
using DG.Tweening;
using NightShiftJanitor.Gameplay.Economy;

namespace NightShiftJanitor.UI.Effects
{
    /// <summary>
    /// Hiệu ứng nảy đàn hồi (Punch Scale) khi nhận thêm tiền bằng DOTween.
    /// Gắn trực tiếp lên GameObject chứa Text hoặc Icon tiền.
    /// </summary>
    public class UIPunchScaleDOTween : MonoBehaviour
    {
        [Header("DOTween Settings")]
        [Tooltip("Độ phóng to khi nảy (0.3 = phóng to thêm 30%)")]
        [SerializeField] private float punchStrength = 0.3f;

        [Tooltip("Thời gian của một lần nảy (giây)")]
        [SerializeField] private float duration = 0.25f;

        [Tooltip("Số lần rung đàn hồi")]
        [SerializeField] private int vibrato = 8;

        [Tooltip("Độ nảy đàn hồi (1 = chuẩn)")]
        [SerializeField] private float elasticity = 1f;

        private Vector3 originalScale;
        private Tween punchTween;

        private void Awake()
        {
            originalScale = transform.localScale;
        }

        private void OnEnable()
        {
            EconomySystem.OnMoneyAdded += PlayPunch;
        }

        private void OnDisable()
        {
            EconomySystem.OnMoneyAdded -= PlayPunch;
            punchTween?.Kill();
            transform.localScale = originalScale;
        }

        private void PlayPunch(int amount, string reason)
        {
            // Reset lại scale cũ nếu đang nảy dở
            punchTween?.Kill();
            transform.localScale = originalScale;

            // Kích hoạt hiệu ứng nảy đàn hồi
            punchTween = transform.DOPunchScale(Vector3.one * punchStrength, duration, vibrato, elasticity)
                                  .SetUpdate(true); // Vẫn chạy mượt kể cả khi Pause game (timeScale = 0)
        }
    }
}
