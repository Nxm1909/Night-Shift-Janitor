using System;
using UnityEngine;
using TMPro;
using DG.Tweening;
using NightShiftJanitor.Gameplay.Economy;

namespace NightShiftJanitor.UI.Effects
{
    /// <summary>
    /// Hiệu ứng tiền rơi: Hiển thị dòng chữ "+$50" (màu xanh) hoặc "-$50" (màu đỏ) ở phía trên ví,
    /// rơi nhanh dần xuống chạm vào ví -> Kích hoạt hiệu ứng nảy to đàn hồi cho ví!
    /// </summary>
    public class FloatingMoneyDropEffect : MonoBehaviour
    {
        [Header("Target References")]
        [Tooltip("Kéo RectTransform của ô hiển thị ví tiền (hoặc icon ví) vào đây")]
        [SerializeField] private RectTransform targetWalletTransform;

        [Tooltip("Ô Text mẫu để clone (nếu để trống script sẽ tự tạo Text độc lập sạch đẹp)")]
        [SerializeField] private TMP_Text popupPrefab;

        [Header("Spawn & Fall Settings")]
        [Tooltip("Độ cao xuất hiện phía trên ví (pixel UI)")]
        [SerializeField] private float spawnOffsetY = 70f;

        [Tooltip("Thời gian rơi từ trên xuống ví (giây)")]
        [SerializeField] private float dropDuration = 0.4f;

        [Tooltip("Kiểu rơi gia tốc theo trọng lực (InQuad: rơi nhanh dần)")]
        [SerializeField] private Ease dropEase = Ease.InQuad;

        [Header("Colors")]
        [SerializeField] private Color addColor = new Color32(242, 242, 238, 255);  // Trắng dịu khi nhận tiền
        [SerializeField] private Color subtractColor = new Color32(224, 71, 58, 255); // Đỏ máu khi bị trừ tiền

        [Header("Landing Impact Settings")]
        [Tooltip("Độ nảy của ví khi tiền rơi chạm đích")]
        [SerializeField] private float walletPunchStrength = 0.35f;
        [SerializeField] private float walletPunchDuration = 0.25f;

        private void Reset()
        {
            targetWalletTransform = GetComponent<RectTransform>();
        }

        private void OnEnable()
        {
            EconomySystem.OnMoneyAdded += HandleMoneyAdded;
            EconomySystem.OnMoneySubtracted += HandleMoneySubtracted;
        }

        private void OnDisable()
        {
            EconomySystem.OnMoneyAdded -= HandleMoneyAdded;
            EconomySystem.OnMoneySubtracted -= HandleMoneySubtracted;
        }

        private void HandleMoneyAdded(int amount, string reason)
        {
            SpawnAndDropFloatingText(amount, true);
        }

        private void HandleMoneySubtracted(int amount, string reason)
        {
            SpawnAndDropFloatingText(amount, false);
        }

        /// <summary>
        /// Tạo chữ tiền nổi và chạy animation rơi xuống ví
        /// </summary>
        public void SpawnAndDropFloatingText(int amount, bool isAddition)
        {
            if (targetWalletTransform == null)
            {
                targetWalletTransform = GetComponent<RectTransform>();
                if (targetWalletTransform == null) return;
            }

            // 1. Tạo GameObject Text nổi độc lập
            TMP_Text popupText = CreatePopupInstance();
            RectTransform popupRect = popupText.rectTransform;
            // Share the wallet text's anchoring so anchoredPosition means the same spot.
            popupRect.anchorMin = targetWalletTransform.anchorMin;
            popupRect.anchorMax = targetWalletTransform.anchorMax;
            popupRect.pivot = targetWalletTransform.pivot;
            popupRect.sizeDelta = targetWalletTransform.sizeDelta;

            popupText.text = (isAddition ? "+" : "-") + HudStyle.Money(amount);
            popupText.color = isAddition ? addColor : subtractColor;

            // 2. Thiết lập vị trí ban đầu (ở trên đầu ví)
            Vector2 endPos;
            Vector2 startPos;
            if (isAddition == true)
            {
                endPos = targetWalletTransform.anchoredPosition;
                startPos = endPos + new Vector2(0f, spawnOffsetY);
            }
            else
            {
                startPos = targetWalletTransform.anchoredPosition;
                endPos = startPos + new Vector2(0f, spawnOffsetY);
            }

            popupRect.anchoredPosition = startPos;
            popupRect.localScale = Vector3.one * 0.6f;
            popupText.alpha = 0f;

            // 3. Tạo chuỗi chuyển động bằng DOTween Sequence
            Sequence dropSequence = DOTween.Sequence();

            // Giai đoạn 1: Xuất hiện nhanh và phóng to nhẹ (Pop In)
            dropSequence.Append(popupText.DOFade(1f, 0.12f));
            dropSequence.Join(popupRect.DOScale(1.1f, 0.12f).SetEase(Ease.OutBack));

            // Giai đoạn 2: Rơi nhanh dần xuống vị trí ví (Fall Down)
            dropSequence.Append(popupRect.DOAnchorPosY(endPos.y, dropDuration).SetEase(dropEase));

            // Giai đoạn 3: Khi CHẠM ĐÍCH (Landing Impact!)
            dropSequence.AppendCallback(() =>
            {
                // Làm cho ví chính nảy to lên đàn hồi
                targetWalletTransform.DOKill();
                targetWalletTransform.localScale = Vector3.one;
                targetWalletTransform.DOPunchScale(Vector3.one * walletPunchStrength, walletPunchDuration, 8, 1f)
                                     .SetUpdate(true);
            });

            // Giai đoạn 4: Chữ biến mất khi hòa vào ví
            dropSequence.Append(popupRect.DOScale(1.3f, 0.08f));
            dropSequence.Join(popupText.DOFade(0f, 0.08f));

            // Dọn dẹp object sau khi hoàn thành
            dropSequence.OnComplete(() =>
            {
                if (popupText != null)
                {
                    Destroy(popupText.gameObject);
                }
            });

            dropSequence.SetUpdate(true);
        }

        private TMP_Text CreatePopupInstance()
        {
            Transform parent = targetWalletTransform.parent != null ? targetWalletTransform.parent : targetWalletTransform;

            if (popupPrefab != null)
            {
                TMP_Text instance = Instantiate(popupPrefab, parent);
                instance.gameObject.SetActive(true);
                return instance;
            }

            // Tạo GameObject Text độc lập sạch 100%, copy Font & Style từ Text ví sang
            GameObject newGo = new GameObject("FloatingMoney_Popup", typeof(RectTransform), typeof(TextMeshProUGUI));
            newGo.transform.SetParent(parent, false);

            TextMeshProUGUI newTmp = newGo.GetComponent<TextMeshProUGUI>();
            TMP_Text sourceText = targetWalletTransform.GetComponent<TMP_Text>();

            if (sourceText != null)
            {
                newTmp.font = sourceText.font;
                newTmp.fontSharedMaterial = sourceText.fontSharedMaterial;
                newTmp.fontSize = sourceText.fontSize * 0.62f;
                newTmp.fontStyle = FontStyles.Normal;
                HudStyle.Outline(newTmp);
                newTmp.alignment = TextAlignmentOptions.BottomRight;
            }
            else
            {
                newTmp.fontSize = 24;
                newTmp.fontStyle = FontStyles.Bold;
                newTmp.alignment = TextAlignmentOptions.Center;
            }

            return newTmp;
        }
    }
}
