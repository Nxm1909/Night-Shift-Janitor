using System;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Settings &gt; Controls &gt; Touch layout (mobile): every touch control is shown where it sits now; drag one to
    /// move it, tap it to select it and resize it with − / +, set the overall opacity, then SAVE (or CANCEL /
    /// DEFAULTS). Uses the same 1920x1080 "Expand" canvas and safe area as the HUD, so what is placed here is
    /// exactly where the control appears in play.
    /// </summary>
    public sealed class TouchLayoutEditor : MonoBehaviour
    {
        private const int SortingOrder = 210;   // above the menu (100), cards (140) and the FPS counter (170)
        private const float ScaleStep = .1f, OpacityStep = .1f;

        private static TouchLayoutEditor _open;
        public static bool IsOpen => _open != null;

        private readonly List<LayoutProxy> _proxies = new List<LayoutProxy>();
        private LayoutProxy _selected;
        private RectTransform _area;
        private TMP_Text _sizeValue, _opacityValue, _selectedName;
        private float _opacity;
        private Action _onClosed;
        private int _openedFrame;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _open = null;

        public static void Open(Action onClosed = null)
        {
            if (_open != null) return;
            var root = new GameObject("Touch Layout Editor", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            DontDestroyOnLoad(root);
            var editor = root.AddComponent<TouchLayoutEditor>();
            editor._onClosed = onClosed;
            editor.Build();
            _open = editor;
        }

        private void Build()
        {
            _openedFrame = Time.frameCount;
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;
            MobileTouchHud.ConfigureScaler(GetComponent<CanvasScaler>());

            var scrim = NewImage("Scrim", transform, new Color(0f, 0f, 0f, .78f));
            MobileTouchHud.Stretch(scrim.rectTransform);
            scrim.raycastTarget = true;   // the menu underneath stays untouched

            _area = MobileTouchHud.NewRect("Safe Area", transform);
            MobileTouchHud.FitSafeArea(_area, Screen.safeArea);
            _opacity = TouchLayout.Opacity;

            foreach (TouchLayout.Slot slot in TouchLayout.Slots)
            {
                var rect = MobileTouchHud.NewRect(slot.Id, _area);
                rect.anchorMin = rect.anchorMax = slot.Anchor;
                rect.pivot = new Vector2(.5f, .5f);
                var proxy = rect.gameObject.AddComponent<LayoutProxy>();
                proxy.Build(this, slot, TouchLayout.Position(slot.Id), TouchLayout.Scale(slot.Id));
                _proxies.Add(proxy);
            }

            BuildToolbar();
            Select(_proxies[0]);
            ApplyOpacity();
        }

        private void BuildToolbar()
        {
            var bar = NewImage("Toolbar", _area, new Color(.03f, .03f, .03f, .92f));
            RectTransform rect = bar.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -70f);
            rect.sizeDelta = new Vector2(980f, 300f);
            bar.raycastTarget = true;

            Text(rect, MobileTouchHud.L("TÙY CHỈNH NÚT CẢM ỨNG", "TOUCH LAYOUT"), 34f, new Vector2(0f, -34f), TextAlignmentOptions.Center);
            Text(rect, MobileTouchHud.L("Kéo nút để di chuyển · chạm nút để chọn rồi chỉnh kích thước",
                "Drag a control to move it · tap it to select, then resize"), 20f, new Vector2(0f, -76f),
                TextAlignmentOptions.Center).color = HudStyle.TextDim;

            _selectedName = Text(rect, string.Empty, 24f, new Vector2(-300f, -132f), TextAlignmentOptions.Left, 300f);
            Text(rect, MobileTouchHud.L("KÍCH THƯỚC", "SIZE"), 24f, new Vector2(40f, -132f), TextAlignmentOptions.Right, 220f);
            Button(rect, "−", new Vector2(220f, -132f), 70f, () => Resize(-ScaleStep));
            _sizeValue = Text(rect, string.Empty, 26f, new Vector2(320f, -132f), TextAlignmentOptions.Center, 110f);
            Button(rect, "+", new Vector2(420f, -132f), 70f, () => Resize(ScaleStep));

            Text(rect, MobileTouchHud.L("ĐỘ MỜ", "OPACITY"), 24f, new Vector2(40f, -196f), TextAlignmentOptions.Right, 220f);
            Button(rect, "−", new Vector2(220f, -196f), 70f, () => ChangeOpacity(-OpacityStep));
            _opacityValue = Text(rect, string.Empty, 26f, new Vector2(320f, -196f), TextAlignmentOptions.Center, 110f);
            Button(rect, "+", new Vector2(420f, -196f), 70f, () => ChangeOpacity(OpacityStep));

            Button(rect, MobileTouchHud.L("MẶC ĐỊNH", "DEFAULTS"), new Vector2(-300f, -258f), 250f, ResetDefaults);
            Button(rect, MobileTouchHud.L("HỦY", "CANCEL"), new Vector2(0f, -258f), 250f, Close);
            Button(rect, MobileTouchHud.L("LƯU", "SAVE"), new Vector2(300f, -258f), 250f, Save, true);
        }

        private void Update()
        {
            // Escape / Android back cancels (the frame that opened the editor does not count).
            if (Time.frameCount > _openedFrame + 1 && Keyboard.current?.escapeKey.wasPressedThisFrame == true) Close();
        }

        internal void Select(LayoutProxy proxy)
        {
            _selected = proxy;
            foreach (LayoutProxy p in _proxies) p.SetSelected(p == proxy);
            RefreshTexts();
        }

        private void Resize(float delta)
        {
            if (_selected == null) return;
            _selected.SetScale(Mathf.Clamp(Mathf.Round((_selected.Scale + delta) * 10f) / 10f, TouchLayout.MinScale, TouchLayout.MaxScale));
            RefreshTexts();
        }

        private void ChangeOpacity(float delta)
        {
            _opacity = Mathf.Clamp(Mathf.Round((_opacity + delta) * 10f) / 10f, TouchLayout.MinOpacity, 1f);
            ApplyOpacity();
            RefreshTexts();
        }

        private void ApplyOpacity()
        {
            foreach (LayoutProxy proxy in _proxies) proxy.SetOpacity(_opacity);
        }

        private void RefreshTexts()
        {
            if (_selected != null)
            {
                _selectedName.text = MobileTouchHud.L(_selected.Slot.LabelVi, _selected.Slot.LabelEn).Replace("-\n", "").Replace("\n", " ");
                _sizeValue.text = Mathf.RoundToInt(_selected.Scale * 100f) + "%";
            }
            _opacityValue.text = Mathf.RoundToInt(_opacity * 100f) + "%";
        }

        private void ResetDefaults()
        {
            foreach (LayoutProxy proxy in _proxies)
            {
                proxy.SetPosition(proxy.Slot.Position);
                proxy.SetScale(1f);
            }
            _opacity = 1f;
            ApplyOpacity();
            RefreshTexts();
        }

        private void Save()
        {
            var controls = new List<(string, Vector2, float)>();
            foreach (LayoutProxy proxy in _proxies) controls.Add((proxy.Slot.Id, proxy.Position, proxy.Scale));
            TouchLayout.Save(controls, _opacity);
            Close();
        }

        private void Close()
        {
            if (_open != this) return;
            _open = null;
            Action closed = _onClosed;
            _onClosed = null;
            Destroy(gameObject);
            closed?.Invoke();
        }

        private void OnDestroy()
        {
            if (_open == this) _open = null;
        }

        // ---- Widgets --------------------------------------------------------------------------------------

        private static Image NewImage(string name, Transform parent, Color color)
        {
            var rect = MobileTouchHud.NewRect(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static TMP_Text Text(RectTransform parent, string value, float size, Vector2 position,
            TextAlignmentOptions alignment, float width = 940f)
        {
            TMP_Text text = MobileTouchHud.NewLabel(parent, value, size);
            RectTransform rect = text.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1f);
            rect.pivot = new Vector2(alignment == TextAlignmentOptions.Right ? 1f : alignment == TextAlignmentOptions.Left ? 0f : .5f, .5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(width, 44f);
            text.alignment = alignment;
            return text;
        }

        private static void Button(RectTransform parent, string label, Vector2 position, float width, Action onClick,
            bool primary = false)
        {
            var image = NewImage("Button " + label, parent, primary ? new Color32(139, 16, 18, 235) : new Color32(242, 242, 238, 28));
            image.raycastTarget = true;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1f);
            rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(width, 52f);
            var button = image.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = image;
            ColorBlock colors = button.colors;
            colors.pressedColor = new Color32(90, 8, 10, 255);
            colors.fadeDuration = 0f;
            button.colors = colors;
            button.onClick.AddListener(() => onClick());
            MobileTouchHud.NewLabel(rect, label, 26f);
        }
    }

    /// <summary>A draggable, resizable stand-in for one touch control in the layout editor.</summary>
    internal sealed class LayoutProxy : MonoBehaviour, IPointerDownHandler, IDragHandler, IInitializePotentialDragHandler
    {
        public TouchLayout.Slot Slot { get; private set; }
        public float Scale { get; private set; } = 1f;
        public Vector2 Position => ((RectTransform)transform).anchoredPosition;

        private TouchLayoutEditor _editor;
        private Image _fill, _ring;
        private TMP_Text _label;
        private CanvasGroup _group;

        public void Build(TouchLayoutEditor editor, TouchLayout.Slot slot, Vector2 position, float scale)
        {
            _editor = editor;
            Slot = slot;
            _group = gameObject.AddComponent<CanvasGroup>();
            _fill = gameObject.AddComponent<Image>();
            _fill.sprite = MobileTouchHud.DiscSprite;
            _fill.color = MobileTouchHud.Glass;
            _fill.raycastTarget = true;
            var ring = MobileTouchHud.NewRect("Ring", transform);
            MobileTouchHud.Stretch(ring);
            _ring = ring.gameObject.AddComponent<Image>();
            _ring.sprite = MobileTouchHud.RingSprite;
            _ring.raycastTarget = false;
            _label = MobileTouchHud.NewLabel(transform, MobileTouchHud.L(slot.LabelVi, slot.LabelEn), 24f);
            // Keep the caption inside the disc: Vietnamese names ("DI CHUYỂN") are wider than the English ones.
            _label.enableAutoSizing = true;
            _label.fontSizeMin = 10f;
            SetPosition(position);
            SetScale(scale);
        }

        public void SetScale(float scale)
        {
            Scale = scale;
            ((RectTransform)transform).sizeDelta = Vector2.one * Slot.Size * scale;
            float size = Slot.Size * scale;
            _label.fontSizeMax = Mathf.Clamp(size * .17f, 16f, 40f);
            _label.fontSize = _label.fontSizeMax;
            // A chord well inside the ring; autosize shrinks only the captions that do not fit.
            float inset = size * .14f;
            _label.margin = new Vector4(inset, 0f, inset, 0f);
            SetPosition(Position);   // keep it on screen at its new size
        }

        public void SetPosition(Vector2 position)
        {
            var rect = (RectTransform)transform;
            var parent = (RectTransform)rect.parent;
            Vector2 area = parent.rect.size;
            Vector2 anchorPoint = Vector2.Scale(Slot.Anchor, area);
            Vector2 half = rect.sizeDelta * .5f;
            Vector2 center = anchorPoint + position;
            center.x = Mathf.Clamp(center.x, half.x, Mathf.Max(half.x, area.x - half.x));
            center.y = Mathf.Clamp(center.y, half.y, Mathf.Max(half.y, area.y - half.y));
            rect.anchoredPosition = center - anchorPoint;
        }

        public void SetSelected(bool selected)
        {
            _ring.color = selected ? HudStyle.BloodLine : MobileTouchHud.RingActive;
            _fill.color = selected ? new Color32(139, 16, 18, 120) : MobileTouchHud.Glass;
        }

        public void SetOpacity(float opacity) => _group.alpha = opacity;

        public void OnInitializePotentialDrag(PointerEventData eventData) => eventData.useDragThreshold = false;

        public void OnPointerDown(PointerEventData eventData) => _editor.Select(this);

        public void OnDrag(PointerEventData eventData)
        {
            Canvas canvas = GetComponentInParent<Canvas>();
            float factor = canvas != null ? canvas.scaleFactor : 1f;
            SetPosition(Position + eventData.delta / Mathf.Max(.01f, factor));
        }
    }
}
