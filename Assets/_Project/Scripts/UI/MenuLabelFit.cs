using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Keeps a one-line menu label on one line in its box, in either language: no wrapping, and the font shrinks
    /// just enough when the text is wider than the label (Vietnamese is usually longer). Refits whenever the text,
    /// the box width or the font size given by the menu styling changes, so it does not matter which code styles
    /// or renames the label last.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Text))]
    public sealed class MenuLabelFit : MonoBehaviour
    {
        private Text _text;
        private int _baseSize;
        private int _appliedSize = -1;
        private string _fittedText;
        private float _fittedWidth = -1f;

        public static void Attach(Text text)
        {
            if (text == null) return;
            if (!text.TryGetComponent(out MenuLabelFit fit)) fit = text.gameObject.AddComponent<MenuLabelFit>();
            fit._text = text;
            fit.Refit(true);
        }

        private void LateUpdate() => Refit(false);

        private void Refit(bool force)
        {
            if (_text == null && !TryGetComponent(out _text)) return;
            // A size this component did not set comes from the menu styling: that is the size to aim for.
            if (_text.fontSize != _appliedSize)
            {
                _baseSize = _text.fontSize;
                force = true;
            }
            float width = _text.rectTransform.rect.width;
            if (!force && ReferenceEquals(_text.text, _fittedText) && Mathf.Abs(width - _fittedWidth) < 0.5f) return;
            _fittedText = _text.text;
            _fittedWidth = width;
            _text.horizontalOverflow = HorizontalWrapMode.Overflow;
            _text.resizeTextForBestFit = false;

            int size = _baseSize;
            if (width > 1f && !string.IsNullOrEmpty(_fittedText) && _text.font != null)
            {
                var settings = _text.GetGenerationSettings(Vector2.zero);
                settings.horizontalOverflow = HorizontalWrapMode.Overflow;
                settings.resizeTextForBestFit = false;
                settings.fontSize = _baseSize;
                float preferred = _text.cachedTextGeneratorForLayout.GetPreferredWidth(_fittedText, settings) / _text.pixelsPerUnit;
                if (preferred > width)
                    size = Mathf.Max(Mathf.Max(10, _baseSize / 2), Mathf.FloorToInt(_baseSize * width / preferred));
            }
            _appliedSize = size;
            if (_text.fontSize != size) _text.fontSize = size;
        }
    }
}
