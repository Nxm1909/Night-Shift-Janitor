using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    internal sealed class MenuButtonMotion : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
        ISelectHandler, IDeselectHandler, IPointerDownHandler, ISubmitHandler
    {
        private static readonly Color HoverInk = new Color32(127, 51, 44, 234);
        private static readonly Color SelectedText = new Color32(255, 195, 155, 255);
        private static readonly Color PressInk = new Color32(190, 110, 69, 255);
        private static readonly Color UnderlineInk = new Color32(196, 34, 30, 255);
        private Button _button;
        private RectTransform _label;
        private Image _fill;
        private Text _arrow;
        private Image _underline;
        private Text _labelText;
        private Color _labelColor;
        private Vector3 _labelScale;
        private Vector2 _labelPosition;
        // Panels pre-select a button for keyboard/gamepad; only show that focus once the player actually navigates.
        private static bool _navigating;
        private bool _hovered;
        private bool _focused;
        private bool _selected;
        private float _hover;
        private float _flash;

        internal static MenuButtonMotion Attach(Button button, bool category)
        {
            if (button == null) return null;
            if (button.TryGetComponent(out MenuButtonMotion existing)) return existing;

            var motion = button.gameObject.AddComponent<MenuButtonMotion>();
            motion.Initialize(button, category);
            return motion;
        }

        private void Initialize(Button button, bool category)
        {
            _button = button;
            var label = button.GetComponentInChildren<Text>(true);
            if (label != null)
            {
                _labelText = label;
                _labelColor = label.color;
                _label = label.rectTransform;
                _labelScale = _label.localScale;
                _labelPosition = _label.anchoredPosition;
            }

            button.transition = Selectable.Transition.None;
            if (button.targetGraphic is Image surface)
            {
                surface.sprite = null;
                surface.overrideSprite = null;
                surface.type = Image.Type.Simple;
                surface.canvasRenderer.SetColor(Color.white);
                surface.color = Color.clear;
            }

            if (category && label != null)
            {
                // The root Image supplies the click area; the decorative Surface does not receive raycasts.
                var hitArea = button.GetComponent<Image>();
                if (hitArea != null)
                {
                    hitArea.enabled = true;
                    hitArea.color = Color.clear;
                    hitArea.raycastTarget = true;
                }
                foreach (var image in button.GetComponentsInChildren<Image>(true))
                    if (image != hitArea && image != button.targetGraphic) image.enabled = false;

                // The arrow hugs the left edge of the label, so it works for inset settings tabs and flush main-menu rows.
                var indicator = new GameObject("Hover arrow", typeof(RectTransform), typeof(Text));
                indicator.transform.SetParent(button.transform, false);
                _arrow = indicator.GetComponent<Text>();
                _arrow.font = label.font;
                _arrow.fontSize = label.fontSize;
                _arrow.text = ">";
                _arrow.alignment = TextAnchor.MiddleRight;
                _arrow.horizontalOverflow = HorizontalWrapMode.Overflow;
                _arrow.verticalOverflow = VerticalWrapMode.Overflow;
                _arrow.raycastTarget = false;
                float labelLeft = _label.anchorMin.x * ((RectTransform)button.transform).rect.width + _label.offsetMin.x;
                _arrow.rectTransform.anchorMax = new Vector2(0f, 1f);
                _arrow.rectTransform.anchorMin = Vector2.zero;
                _arrow.rectTransform.offsetMin = new Vector2(labelLeft - 72f, 0f);
                _arrow.rectTransform.offsetMax = new Vector2(labelLeft - 8f, 0f);

                _underline = CreateInk("Hover underline", _label, Vector2.zero, Vector2.zero);
            }
            else
            {
                _fill = CreateInk("Hover fill", button.transform, Vector2.zero, Vector2.one);
                if (_label != null && _label.parent == _fill.transform.parent)
                    _fill.transform.SetSiblingIndex(_label.GetSiblingIndex());
                else
                    _fill.transform.SetAsFirstSibling();
            }
            Draw();
        }

        private static Image CreateInk(string name, Transform parent, Vector2 min, Vector2 max)
        {
            var item = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            item.transform.SetParent(parent, false);
            var rect = (RectTransform)item.transform;
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.pivot = new Vector2(0f, .5f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var image = item.GetComponent<Image>();
            image.raycastTarget = false;
            return image;
        }

        internal void SetSelectedCategory(bool selected)
        {
            _selected = selected;
            Draw();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetNavigation() => _navigating = false;

        public void OnPointerEnter(PointerEventData eventData)
        {
            _hovered = true;
            _navigating = false;
        }
        public void OnPointerExit(PointerEventData eventData) => _hovered = false;
        public void OnSelect(BaseEventData eventData)
        {
            if (eventData is AxisEventData) _navigating = true;
            _focused = eventData is not PointerEventData;
        }
        public void OnDeselect(BaseEventData eventData) => _focused = false;
        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && _button.IsInteractable()) _flash = 1f;
        }
        public void OnSubmit(BaseEventData eventData)
        {
            _navigating = true;
            if (_button.IsInteractable()) _flash = 1f;
        }

        private void Update()
        {
            float delta = Time.unscaledDeltaTime;
            bool active = _button.IsInteractable() && (_hovered || (_focused && _navigating));
            float target = active ? 1f : 0f;
            float next = Mathf.MoveTowards(_hover, target, delta / (active ? .15f : .19f));
            float flash = Mathf.MoveTowards(_flash, 0f, delta / .20f);
            if (next == _hover && flash == _flash) return;
            _hover = next;
            _flash = flash;
            Draw();
        }

        private void OnDisable()
        {
            _hovered = _focused = false;
            _hover = _flash = 0f;
            Draw();
        }

        private void Draw()
        {
            float ease = 1f - (1f - _hover) * (1f - _hover);
            if (_arrow != null)
            {
                _arrow.fontSize = _labelText.fontSize;
                _arrow.color = new Color(1f, .65f, .43f, Mathf.Max(ease, _flash));
                _labelText.color = Color.Lerp(_selected ? SelectedText : _labelColor, PressInk, _flash);
            }
            if (_underline != null) DrawUnderline(ease);
            if (_fill != null)
            {
                Color ink = Color.Lerp(HoverInk, PressInk, _flash);
                ink.a *= Mathf.Max(ease, _flash);
                _fill.color = ink;
                _fill.rectTransform.localScale = new Vector3(Mathf.Lerp(.94f, 1f, ease), 1f, 1f);
            }
            if (_label == null) return;
            _label.localScale = _labelScale * (1f + .025f * ease - .012f * _flash);
            _label.anchoredPosition = _labelPosition + Vector2.right * (4f * ease);
        }

        private void DrawUnderline(float ease)
        {
            float reveal = Mathf.Max(ease, _flash);
            _underline.enabled = reveal > .001f;
            if (!_underline.enabled) return;

            // Measure the rendered glyph run so the rule sits just under the baseline and matches the text width.
            Rect area = _label.rect;
            int size = _labelText.resizeTextForBestFit && _labelText.cachedTextGenerator.characterCountVisible > 0
                ? _labelText.cachedTextGenerator.fontSizeUsedForBestFit
                : _labelText.fontSize;
            float width = Mathf.Min(_labelText.preferredWidth, area.width + 64f);
            float scale = _labelText.font != null && _labelText.font.fontSize > 0 ? (float)size / _labelText.font.fontSize : 1f;
            float baseline = area.center.y - size * .5f;
            var lines = _labelText.cachedTextGenerator.lines;
            if (_labelText.font != null && lines.Count > 0)
                baseline = lines[0].topY / _labelText.pixelsPerUnit - _labelText.font.ascent * scale;
            float x = _labelText.alignment switch
            {
                TextAnchor.UpperCenter or TextAnchor.MiddleCenter or TextAnchor.LowerCenter => area.center.x - width * .5f,
                TextAnchor.UpperRight or TextAnchor.MiddleRight or TextAnchor.LowerRight => area.xMax - width,
                _ => area.xMin,
            };
            float thickness = Mathf.Max(3f, Mathf.Round(size * .07f));
            Vector2 pivot = _label.pivot;
            RectTransform rule = _underline.rectTransform;
            rule.anchorMin = rule.anchorMax = pivot;
            rule.pivot = new Vector2(0f, 1f);
            rule.sizeDelta = new Vector2(width, thickness);
            rule.anchoredPosition = new Vector2(x, baseline - Mathf.Round(size * .2f));
            rule.localScale = new Vector3(reveal, 1f, 1f);

            Color ink = Color.Lerp(UnderlineInk, PressInk, _flash);
            ink.a *= reveal;
            _underline.color = ink;
        }
    }
}
