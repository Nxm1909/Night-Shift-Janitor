using NightShiftJanitor.Core;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// The stamina line above the hotbar. It stays centred and shrinks from both ends towards the middle as stamina
    /// runs out (the fill's anchors narrow around the centre; the image itself is always drawn whole).
    /// </summary>
    public sealed class StaminaBarUI : MonoBehaviour
    {
        [SerializeField] private PlayerMovement movement;
        [SerializeField] private UnityEngine.UI.Image fill;

        private RectTransform _fillRect;
        private float _shown = -1f;

        private void Awake()
        {
            if (fill == null) return;
            fill.fillAmount = 1f;
            _fillRect = fill.rectTransform;
            _fillRect.offsetMin = new Vector2(0f, _fillRect.offsetMin.y);
            _fillRect.offsetMax = new Vector2(0f, _fillRect.offsetMax.y);
        }

        private void Update()
        {
            if (movement == null || _fillRect == null) return;
            float value = Mathf.Clamp01(movement.StaminaNormalized);
            if (Mathf.Approximately(value, _shown)) return;
            _shown = value;
            float half = value * 0.5f;
            _fillRect.anchorMin = new Vector2(0.5f - half, _fillRect.anchorMin.y);
            _fillRect.anchorMax = new Vector2(0.5f + half, _fillRect.anchorMax.y);
            fill.enabled = value > 0.001f;
        }
    }
}
