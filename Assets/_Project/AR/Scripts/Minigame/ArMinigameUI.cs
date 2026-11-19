using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NightShiftJanitor.AR
{
    /// <summary>Virtual joystick: value x right / y up, magnitude 0..1.</summary>
    public sealed class VirtualJoystick : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        public RectTransform Knob;
        [Range(0f, 0.5f)] public float DeadZone = 0.12f;
        public Vector2 Value { get; private set; }

        public void OnPointerDown(PointerEventData eventData) => OnDrag(eventData);

        public void OnDrag(PointerEventData eventData)
        {
            var rect = (RectTransform)transform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position, eventData.pressEventCamera, out var local))
                return;
            // The local point is measured from the pivot (bottom-left here), so offset it to the centre of the rect.
            float radius = 0.5f * Mathf.Min(rect.rect.width, rect.rect.height);
            var stick = Vector2.ClampMagnitude((local - rect.rect.center) / radius, 1f);
            if (Knob != null) Knob.anchoredPosition = stick * radius * 0.6f;
            float magnitude = stick.magnitude;
            Value = magnitude <= DeadZone ? Vector2.zero : stick / magnitude * ((magnitude - DeadZone) / (1f - DeadZone));
        }

        public void OnPointerUp(PointerEventData eventData) => Release();

        void OnDisable() => Release();

        void Release()
        {
            Value = Vector2.zero;
            if (Knob != null) Knob.anchoredPosition = Vector2.zero;
        }
    }

    /// <summary>Button that reports whether it is held down.</summary>
    public sealed class HoldButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        public bool Held { get; private set; }
        public void OnPointerDown(PointerEventData eventData) => Held = true;
        public void OnPointerUp(PointerEventData eventData) => Held = false;
        public void OnPointerExit(PointerEventData eventData) => Held = false;
        void OnDisable() => Held = false;
    }

    /// <summary>Phone UI of the AR minigame, built in code (no prefab to keep in sync).</summary>
    public sealed class ArMinigameUI : MonoBehaviour
    {
        static readonly Color Panel = new Color(0.03f, 0.05f, 0.07f, 0.72f);
        static readonly Color Accent = new Color(0.2f, 1f, 0.55f);

        public VirtualJoystick Joystick { get; private set; }
        public HoldButton CleanButton { get; private set; }
        public event Action ZoomIn, ZoomOut, Replace, Rescan, ToggleHands, ToggleDebug, SaveFrame, PlayAgain;

        Font _font;
        Sprite _circle;
        Text _title, _stats, _hint, _gesture, _result, _handsLabel, _debug;
        GameObject _scanFrame, _playControls, _resultPanel, _gesturePanel, _debugPanel;
        Image _progressFill;
        GameObject _progress;
        readonly Image[] _bars = new Image[4];
        readonly RectTransform[] _dots = new RectTransform[21];
        RectTransform _dotLayer;

        public void Build()
        {
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _circle = MakeCircleSprite(64);
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            gameObject.AddComponent<GraphicRaycaster>();
            var root = (RectTransform)transform;

            _dotLayer = Rect("Landmarks", root, Vector2.zero, Vector2.one, Color.clear);
            for (int i = 0; i < _dots.Length; i++)
            {
                var dot = Rect("Dot" + i, _dotLayer, Vector2.zero, Vector2.zero, i == 4 || i == 8 ? Color.yellow : Accent, _circle);
                dot.sizeDelta = new Vector2(18, 18);
                _dots[i] = dot;
            }
            _dotLayer.gameObject.SetActive(false);

            var top = Rect("TopBar", root, new Vector2(0, 0.9f), Vector2.one, Panel);
            _title = Label(top, "Title", "", 44, TextAnchor.MiddleLeft, new Vector2(0.02f, 0), new Vector2(0.6f, 1));
            _stats = Label(top, "Stats", "", 44, TextAnchor.MiddleRight, new Vector2(0.55f, 0), new Vector2(0.98f, 1));

            var hintBox = Rect("Hint", root, new Vector2(0.2f, 0.02f), new Vector2(0.8f, 0.13f), Panel);
            _hint = Label(hintBox, "Text", "", 40, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);

            _scanFrame = Rect("ScanFrame", root, new Vector2(0.35f, 0.25f), new Vector2(0.65f, 0.8f), Color.clear).gameObject;
            foreach (var (min, max) in new[] {
                (new Vector2(0, 0.95f), new Vector2(0.3f, 1)), (new Vector2(0, 0.7f), new Vector2(0.03f, 1)),
                (new Vector2(0.7f, 0.95f), new Vector2(1, 1)), (new Vector2(0.97f, 0.7f), new Vector2(1, 1)),
                (new Vector2(0, 0), new Vector2(0.3f, 0.05f)), (new Vector2(0, 0), new Vector2(0.03f, 0.3f)),
                (new Vector2(0.7f, 0), new Vector2(1, 0.05f)), (new Vector2(0.97f, 0), new Vector2(1, 0.3f)) })
                Rect("Corner", (RectTransform)_scanFrame.transform, min, max, Accent);

            _playControls = Rect("PlayControls", root, Vector2.zero, Vector2.one, Color.clear).gameObject;
            var controls = (RectTransform)_playControls.transform;
            var stick = Rect("Joystick", controls, new Vector2(0.03f, 0.08f), new Vector2(0.03f, 0.08f), new Color(1, 1, 1, 0.18f), _circle);
            stick.pivot = Vector2.zero;
            stick.sizeDelta = new Vector2(320, 320);
            var knob = Rect("Knob", stick, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Color(1, 1, 1, 0.65f), _circle);
            knob.sizeDelta = new Vector2(140, 140);
            Joystick = stick.gameObject.AddComponent<VirtualJoystick>();
            Joystick.Knob = knob;

            var clean = Rect("Clean", controls, new Vector2(0.97f, 0.08f), new Vector2(0.97f, 0.08f), new Color(0.2f, 0.75f, 0.4f, 0.8f), _circle);
            clean.pivot = new Vector2(1, 0);
            clean.sizeDelta = new Vector2(240, 240);
            Label(clean, "Text", "DỌN\n(giữ)", 44, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
            CleanButton = clean.gameObject.AddComponent<HoldButton>();

            Button(controls, "+", new Vector2(0.9f, 0.62f), new Vector2(0.98f, 0.76f), () => ZoomIn?.Invoke());
            Button(controls, "−", new Vector2(0.9f, 0.46f), new Vector2(0.98f, 0.6f), () => ZoomOut?.Invoke());
            Button(controls, "Đặt lại map", new Vector2(0.02f, 0.76f), new Vector2(0.2f, 0.87f), () => Replace?.Invoke());
            Button(controls, "Quét khu khác", new Vector2(0.21f, 0.76f), new Vector2(0.39f, 0.87f), () => Rescan?.Invoke());
            _handsLabel = Button(controls, "", new Vector2(0.62f, 0.76f), new Vector2(0.8f, 0.87f), () => ToggleHands?.Invoke());
            Button(controls, "Điểm khớp", new Vector2(0.81f, 0.76f), new Vector2(0.98f, 0.87f), () => ToggleDebug?.Invoke());

            _gesturePanel = Rect("Gesture", controls, new Vector2(0.62f, 0.5f), new Vector2(0.88f, 0.75f), Panel).gameObject;
            var gp = (RectTransform)_gesturePanel.transform;
            _gesture = Label(gp, "State", "", 34, TextAnchor.UpperLeft, new Vector2(0.04f, 0.55f), new Vector2(0.96f, 0.96f));
            string[] names = { "không", "mở", "nắm", "chụm" };
            for (int i = 0; i < 4; i++)
            {
                float x0 = 0.04f + i * 0.24f;
                var slot = Rect("Bar" + i, gp, new Vector2(x0, 0.2f), new Vector2(x0 + 0.2f, 0.55f), new Color(1, 1, 1, 0.12f));
                var fill = Rect("Fill", slot, Vector2.zero, Vector2.one, Accent).GetComponent<Image>();
                fill.type = Image.Type.Filled;
                fill.fillMethod = Image.FillMethod.Vertical;
                fill.sprite = MakeWhiteSprite();
                _bars[i] = fill;
                Label(gp, "Name" + i, names[i], 26, TextAnchor.MiddleCenter, new Vector2(x0, 0.02f), new Vector2(x0 + 0.2f, 0.2f));
            }

            // developer diagnostics, shown with "Điểm khớp"
            _debugPanel = Rect("Debug", controls, new Vector2(0.62f, 0.3f), new Vector2(0.88f, 0.49f), Color.clear).gameObject;
            var dp = (RectTransform)_debugPanel.transform;
            var debugBox = Rect("Text", dp, new Vector2(0, 0.42f), Vector2.one, Panel);
            _debug = Label(debugBox, "Text", "", 24, TextAnchor.MiddleLeft, new Vector2(0.04f, 0), new Vector2(0.96f, 1));
            Button(dp, "Lưu khung", new Vector2(0.4f, 0f), new Vector2(1f, 0.36f), () => SaveFrame?.Invoke());
            _debugPanel.SetActive(false);

            _progress = Rect("CleanProgress", controls, new Vector2(0.35f, 0.15f), new Vector2(0.65f, 0.19f), new Color(1, 1, 1, 0.2f)).gameObject;
            _progressFill = Rect("Fill", (RectTransform)_progress.transform, Vector2.zero, Vector2.one, Accent).GetComponent<Image>();
            _progressFill.type = Image.Type.Filled;
            _progressFill.fillMethod = Image.FillMethod.Horizontal;
            _progressFill.sprite = MakeWhiteSprite();

            _resultPanel = Rect("Result", root, new Vector2(0.28f, 0.22f), new Vector2(0.72f, 0.82f), new Color(0.02f, 0.04f, 0.05f, 0.92f)).gameObject;
            var rp = (RectTransform)_resultPanel.transform;
            _result = Label(rp, "Text", "", 48, TextAnchor.MiddleCenter, new Vector2(0.05f, 0.3f), new Vector2(0.95f, 0.95f));
            Button(rp, "Quét khu khác", new Vector2(0.2f, 0.06f), new Vector2(0.8f, 0.24f), () => PlayAgain?.Invoke());
            _resultPanel.SetActive(false);
            SetMode(false, false, false);
        }

        public void SetMode(bool scanning, bool playing, bool result)
        {
            _scanFrame.SetActive(scanning);
            _playControls.SetActive(playing);
            _resultPanel.SetActive(result);
            if (!playing) _dotLayer.gameObject.SetActive(false);
        }

        public void SetTitle(string title, string stats)
        {
            _title.text = title;
            _stats.text = stats;
        }

        public void SetHint(string hint) => _hint.text = hint;
        public void SetHandsEnabled(bool on) => _handsLabel.text = on ? "Cử chỉ tay: BẬT" : "Cử chỉ tay: TẮT";
        public void ShowGesturePanel(bool on) => _gesturePanel.SetActive(on);

        public void SetGesture(string state, float[] probabilities)
        {
            _gesture.text = state;
            for (int i = 0; i < _bars.Length; i++) _bars[i].fillAmount = probabilities != null ? probabilities[i] : 0f;
        }

        public void SetDebug(bool visible, string text)
        {
            _debugPanel.SetActive(visible);
            if (visible) _debug.text = text;
        }

        public void SetProgress(float progress)
        {
            _progress.SetActive(progress > 0f);
            _progressFill.fillAmount = progress;
        }

        public void ShowResult(string text)
        {
            _result.text = text;
            SetMode(false, false, true);
        }

        /// <summary>landmarks: normalised camera-image coordinates (x right, y down), drawn full screen.</summary>
        public void SetLandmarks(bool visible, Vector2[] landmarks)
        {
            _dotLayer.gameObject.SetActive(visible);
            if (!visible) return;
            for (int i = 0; i < _dots.Length; i++)
            {
                var p = landmarks[i];
                _dots[i].anchorMin = _dots[i].anchorMax = new Vector2(p.x, 1f - p.y);
                _dots[i].anchoredPosition = Vector2.zero;
            }
        }

        RectTransform Rect(string name, RectTransform parent, Vector2 min, Vector2 max, Color color, Sprite sprite = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var image = go.GetComponent<Image>();
            image.color = color;
            image.sprite = sprite;
            image.raycastTarget = color.a > 0f && name != "Landmarks" && !name.StartsWith("Dot");
            return rect;
        }

        Text Label(RectTransform parent, string name, string text, int size, TextAnchor anchor, Vector2 min, Vector2 max)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var label = go.GetComponent<Text>();
            label.font = _font;
            label.fontSize = size;
            label.alignment = anchor;
            label.color = Color.white;
            label.text = text;
            label.raycastTarget = false;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            return label;
        }

        Text Button(RectTransform parent, string text, Vector2 min, Vector2 max, Action onClick)
        {
            var rect = Rect("Button " + text, parent, min, max, new Color(0.1f, 0.14f, 0.17f, 0.85f));
            var button = rect.gameObject.AddComponent<Button>();
            button.onClick.AddListener(() => onClick());
            return Label(rect, "Text", text, 36, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
        }

        static Sprite MakeCircleSprite(int size)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float r = size * 0.5f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                    texture.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(r - d)));
                }
            texture.Apply();
            return Sprite.Create(texture, new UnityEngine.Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        static Sprite _white;
        static Sprite MakeWhiteSprite()
        {
            if (_white != null) return _white;
            var texture = Texture2D.whiteTexture;
            return _white = Sprite.Create(texture, new UnityEngine.Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f));
        }
    }
}
