using System;
using System.Collections.Generic;
using NightShiftJanitor.AR.Gestures;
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
        /// <summary>Held to turn the map around its centre / tilt it towards the viewer.</summary>
        public HoldButton RotateLeft { get; private set; }
        public HoldButton RotateRight { get; private set; }
        public HoldButton TiltUp { get; private set; }
        public HoldButton TiltDown { get; private set; }
        public event Action ZoomIn, ZoomOut, Replace, Rescan, ToggleHands, ToggleDebug, SaveFrame, PlayAgain, ResetView;
        /// <summary>ĐÈN tapped: flashlight on / off.</summary>
        public event Action ToggleLight;
        /// <summary>Mobile game: bring the hidden code in front of the player.</summary>
        public event Action ShowQrHere;
        /// <summary>After a scan: show the map on the QR code, or on a table the player chooses.</summary>
        public event Action PlaceOnQr, PlaceOnTable;

        Font _font;
        Sprite _circle;
        Text _title, _stats, _hint, _gesture, _result, _handsLabel, _debug, _lightLabel, _rescanLabel, _resultButtonLabel, _huntText;
        GameObject _huntPanel;
        Image _huntFill, _lightButton, _flash;
        RectTransform _arrow;
        float _flashUntil, _flashAlpha;
        Color _flashColour;
        GameObject _scanFrame, _playControls, _resultPanel, _gesturePanel, _debugPanel, _choicePanel, _locatingPanel;
        Text _locatingText;
        Image _locatingFill;
        Image _progressFill;
        GameObject _progress;
        readonly Image[] _bars = new Image[4];
        // The hand skeleton, drawn like the PC hand sigil (glowing bones and joints) over the whole camera image.
        RectTransform _dotLayer;
        SoftLineLayer _bones, _joints;
        readonly Vector2[] _skeletonPoints = new Vector2[GestureFeatures.LandmarkCount];
        RectTransform _safe;
        Rect _appliedSafeArea;
        // Language: fixed labels with both wordings, the state behind the labels that change, and where the title, hint
        // and result came from, so all of them follow a language change (ArText.Changed).
        readonly List<(Text label, string vietnamese, string english)> _bound = new List<(Text, string, string)>();
        bool _embedded;
        bool? _handsOn;
        bool _lightKnown;
        float _battery;
        Func<string> _titleSource, _statsSource, _hintSource, _resultSource;

        /// <summary>Layout size the coordinates below are written for; Expand keeps all of it on screen at any aspect.</summary>
        static readonly Vector2 Design = new Vector2(1920, 1080);
        static readonly Vector2 TopLeft = new Vector2(0, 1), TopRight = new Vector2(1, 1), Left = new Vector2(0, 0.5f),
            Right = new Vector2(1, 0.5f), Bottom = new Vector2(0.5f, 0), Centre = new Vector2(0.5f, 0.5f);

        public void Build()
        {
            ArText.Changed -= RefreshTexts;
            ArText.Changed += RefreshTexts;
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _circle = MakeCircleSprite(64);
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            // Expand: the whole 1920x1080 layout always fits (scaled by the limiting side), so a wide phone does not blow
            // the controls up and a 4:3 tablet does not squeeze them. Groups are pinned to the screen corner / edge they
            // belong to with their design size, so on wider screens they move apart instead of stretching.
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = Design;
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            gameObject.AddComponent<GraphicRaycaster>();
            var root = (RectTransform)transform;
            // everything the player touches stays inside the safe area (notches, punch-hole cameras, rounded corners)
            _safe = Rect("SafeArea", root, Vector2.zero, Vector2.one, Color.clear);
            ApplySafeArea();

            _dotLayer = Rect("Landmarks", root, Vector2.zero, Vector2.one, Color.clear);
            _dotLayer.SetAsFirstSibling();   // the hand overlay maps to the whole camera image, under the controls
            _bones = HandSkeleton.BonesLayer(SkeletonImage("Bones"));
            _joints = HandSkeleton.JointsLayer(SkeletonImage("Joints"));
            _dotLayer.gameObject.SetActive(false);

            var top = Rect("TopBar", _safe, new Vector2(0, 1), Vector2.one, Panel);
            top.pivot = new Vector2(0.5f, 1);
            top.sizeDelta = new Vector2(0, Design.y * 0.1f);
            _title = Label(top, "Title", "", 44, TextAnchor.MiddleLeft, new Vector2(0.02f, 0), new Vector2(0.6f, 1));
            _stats = Label(top, "Stats", "", 44, TextAnchor.MiddleRight, new Vector2(0.55f, 0), new Vector2(0.98f, 1));

            var hintBox = Pin(Rect("Hint", _safe, new Vector2(0.2f, 0.02f), new Vector2(0.8f, 0.13f), Panel), Bottom);
            _hint = Label(hintBox, "Text", "", 40, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);

            _scanFrame = Pin(Rect("ScanFrame", _safe, new Vector2(0.35f, 0.25f), new Vector2(0.65f, 0.8f), Color.clear), Centre).gameObject;
            foreach (var (min, max) in new[] {
                (new Vector2(0, 0.95f), new Vector2(0.3f, 1)), (new Vector2(0, 0.7f), new Vector2(0.03f, 1)),
                (new Vector2(0.7f, 0.95f), new Vector2(1, 1)), (new Vector2(0.97f, 0.7f), new Vector2(1, 1)),
                (new Vector2(0, 0), new Vector2(0.3f, 0.05f)), (new Vector2(0, 0), new Vector2(0.03f, 0.3f)),
                (new Vector2(0.7f, 0), new Vector2(1, 0.05f)), (new Vector2(0.97f, 0), new Vector2(1, 0.3f)) })
                Rect("Corner", (RectTransform)_scanFrame.transform, min, max, Accent);

            _playControls = Rect("PlayControls", _safe, Vector2.zero, Vector2.one, Color.clear).gameObject;
            var controls = (RectTransform)_playControls.transform;
            var stick = Rect("Joystick", controls, Vector2.zero, Vector2.zero, new Color(1, 1, 1, 0.18f), _circle);
            stick.pivot = Vector2.zero;
            stick.sizeDelta = new Vector2(320, 320);
            stick.anchoredPosition = new Vector2(Design.x * 0.03f, Design.y * 0.08f);
            var knob = Rect("Knob", stick, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Color(1, 1, 1, 0.65f), _circle);
            knob.sizeDelta = new Vector2(140, 140);
            Joystick = stick.gameObject.AddComponent<VirtualJoystick>();
            Joystick.Knob = knob;

            var clean = Rect("Clean", controls, new Vector2(1, 0), new Vector2(1, 0), new Color(0.2f, 0.75f, 0.4f, 0.8f), _circle);
            clean.pivot = new Vector2(1, 0);
            clean.sizeDelta = new Vector2(240, 240);
            clean.anchoredPosition = new Vector2(-Design.x * 0.03f, Design.y * 0.08f);
            Label(clean, "Text", "TRỪ TÀ\n(giữ)", "BANISH\n(hold)", 40, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
            CleanButton = clean.gameObject.AddComponent<HoldButton>();

            var light = Rect("Light", controls, new Vector2(1, 0), new Vector2(1, 0), new Color(0.95f, 0.8f, 0.3f, 0.75f), _circle);
            light.pivot = new Vector2(1, 0);
            light.sizeDelta = new Vector2(170, 170);
            light.anchoredPosition = new Vector2(-Design.x * 0.03f - 260f, Design.y * 0.08f);
            _lightButton = light.GetComponent<Image>();
            _lightLabel = Label(light, "Text", "", 34, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
            light.gameObject.AddComponent<Button>().onClick.AddListener(() => ToggleLight?.Invoke());

            Button(controls, "+", "+", new Vector2(0.9f, 0.62f), new Vector2(0.98f, 0.76f), () => ZoomIn?.Invoke(), Right);
            Button(controls, "−", "−", new Vector2(0.9f, 0.46f), new Vector2(0.98f, 0.6f), () => ZoomOut?.Invoke(), Right);
            Button(controls, "Đặt lại map", "Reset map", new Vector2(0.02f, 0.76f), new Vector2(0.2f, 0.87f), () => Replace?.Invoke(), TopLeft);
            // view: turn the map around its centre and tilt it towards the viewer (hold)
            RotateLeft = HoldRect(controls, "Xoay ←", "Turn ←", new Vector2(0.02f, 0.62f), new Vector2(0.11f, 0.73f), Left);
            RotateRight = HoldRect(controls, "Xoay →", "Turn →", new Vector2(0.12f, 0.62f), new Vector2(0.21f, 0.73f), Left);
            TiltUp = HoldRect(controls, "Nghiêng ↑", "Tilt ↑", new Vector2(0.02f, 0.5f), new Vector2(0.11f, 0.61f), Left);
            TiltDown = HoldRect(controls, "Nghiêng ↓", "Tilt ↓", new Vector2(0.12f, 0.5f), new Vector2(0.21f, 0.61f), Left);
            Button(controls, "Góc gốc", "Reset view", new Vector2(0.22f, 0.5f), new Vector2(0.3f, 0.73f), () => ResetView?.Invoke(), Left);
            _rescanLabel = Button(controls, "Quét khu khác", null, new Vector2(0.21f, 0.76f), new Vector2(0.39f, 0.87f), () => Rescan?.Invoke(), TopLeft);
            _handsLabel = Button(controls, "", null, new Vector2(0.62f, 0.76f), new Vector2(0.8f, 0.87f), () => ToggleHands?.Invoke(), TopRight);
            Button(controls, "Chẩn đoán", "Diagnostics", new Vector2(0.81f, 0.76f), new Vector2(0.98f, 0.87f), () => ToggleDebug?.Invoke(), TopRight);

            _gesturePanel = Pin(Rect("Gesture", controls, new Vector2(0.62f, 0.5f), new Vector2(0.88f, 0.75f), Panel), Right).gameObject;
            var gp = (RectTransform)_gesturePanel.transform;
            _gesture = Label(gp, "State", "", 34, TextAnchor.UpperLeft, new Vector2(0.04f, 0.55f), new Vector2(0.96f, 0.96f));
            string[] names = { "không", "mở", "nắm", "chụm" };
            string[] englishNames = { "none", "open", "fist", "pinch" };
            for (int i = 0; i < 4; i++)
            {
                float x0 = 0.04f + i * 0.24f;
                var slot = Rect("Bar" + i, gp, new Vector2(x0, 0.2f), new Vector2(x0 + 0.2f, 0.55f), new Color(1, 1, 1, 0.12f));
                var fill = Rect("Fill", slot, Vector2.zero, Vector2.one, Accent).GetComponent<Image>();
                fill.type = Image.Type.Filled;
                fill.fillMethod = Image.FillMethod.Vertical;
                fill.sprite = MakeWhiteSprite();
                _bars[i] = fill;
                Label(gp, "Name" + i, names[i], englishNames[i], 26, TextAnchor.MiddleCenter, new Vector2(x0, 0.02f), new Vector2(x0 + 0.2f, 0.2f));
            }

            // developer diagnostics, shown with "Chẩn đoán"
            _debugPanel = Pin(Rect("Debug", controls, new Vector2(0.62f, 0.3f), new Vector2(0.88f, 0.49f), Color.clear), Right).gameObject;
            var dp = (RectTransform)_debugPanel.transform;
            var debugBox = Rect("Text", dp, new Vector2(0, 0.42f), Vector2.one, Panel);
            _debug = Label(debugBox, "Text", "", 24, TextAnchor.MiddleLeft, new Vector2(0.04f, 0), new Vector2(0.96f, 1));
            Button(dp, "Lưu khung", "Save frame", new Vector2(0.4f, 0f), new Vector2(1f, 0.36f), () => SaveFrame?.Invoke());
            _debugPanel.SetActive(false);

            _progress = Pin(Rect("CleanProgress", controls, new Vector2(0.35f, 0.15f), new Vector2(0.65f, 0.19f), new Color(1, 1, 1, 0.2f)), Bottom).gameObject;
            _progressFill = Rect("Fill", (RectTransform)_progress.transform, Vector2.zero, Vector2.one, Accent).GetComponent<Image>();
            _progressFill.type = Image.Type.Filled;
            _progressFill.fillMethod = Image.FillMethod.Horizontal;
            _progressFill.sprite = MakeWhiteSprite();

            _resultPanel = Pin(Rect("Result", _safe, new Vector2(0.28f, 0.22f), new Vector2(0.72f, 0.82f), new Color(0.02f, 0.04f, 0.05f, 0.92f)), Centre).gameObject;
            var rp = (RectTransform)_resultPanel.transform;
            _result = Label(rp, "Text", "", 48, TextAnchor.MiddleCenter, new Vector2(0.05f, 0.3f), new Vector2(0.95f, 0.95f));
            _resultButtonLabel = Button(rp, "Quét khu khác", null, new Vector2(0.2f, 0.06f), new Vector2(0.8f, 0.24f), () => PlayAgain?.Invoke());
            _resultPanel.SetActive(false);

            // after a scan: where to show the map
            _choicePanel = Pin(Rect("PlaceChoice", _safe, new Vector2(0.25f, 0.2f), new Vector2(0.75f, 0.85f), new Color(0.02f, 0.04f, 0.05f, 0.9f)), Centre).gameObject;
            var cp = (RectTransform)_choicePanel.transform;
            Label(cp, "Title", "Hiện map ở đâu?", "Where to show the map?", 52, TextAnchor.MiddleCenter, new Vector2(0.05f, 0.8f), new Vector2(0.95f, 0.96f));
            Button(cp, "Trên mã QR\n(map nổi ngay trước mã trên màn hình PC)",
                "On the QR code\n(the map floats in front of the code on the PC screen)", new Vector2(0.08f, 0.5f), new Vector2(0.92f, 0.76f), () => PlaceOnQr?.Invoke());
            Button(cp, "Tự chọn chỗ đặt\n(chạm lên mặt bàn)", "Choose a spot\n(tap a table top)", new Vector2(0.08f, 0.22f), new Vector2(0.92f, 0.46f), () => PlaceOnTable?.Invoke());
            Button(cp, "Quét lại", "Rescan", new Vector2(0.3f, 0.04f), new Vector2(0.7f, 0.17f), () => Rescan?.Invoke());
            _choicePanel.SetActive(false);

            // while the QR code is being located in 3D
            _locatingPanel = Pin(Rect("Locating", _safe, new Vector2(0.2f, 0.15f), new Vector2(0.8f, 0.24f), Color.clear), Bottom).gameObject;
            var lp = (RectTransform)_locatingPanel.transform;
            var bar = Rect("Bar", lp, new Vector2(0f, 0.62f), new Vector2(0.58f, 0.9f), new Color(1, 1, 1, 0.2f));
            _locatingFill = Rect("Fill", bar, Vector2.zero, Vector2.one, Accent).GetComponent<Image>();
            _locatingFill.type = Image.Type.Filled;
            _locatingFill.fillMethod = Image.FillMethod.Horizontal;
            _locatingFill.sprite = MakeWhiteSprite();
            var textBox = Rect("Text", lp, new Vector2(0f, 0f), new Vector2(0.58f, 0.58f), Panel);
            _locatingText = Label(textBox, "Text", "", 30, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
            Button(lp, "Tự chọn chỗ đặt", "Choose a spot", new Vector2(0.61f, 0f), new Vector2(0.8f, 0.9f), () => PlaceOnTable?.Invoke());
            Button(lp, "Quét lại", "Rescan", new Vector2(0.82f, 0f), new Vector2(1f, 0.9f), () => Rescan?.Invoke());
            _locatingPanel.SetActive(false);

            // mobile game: looking for the code hidden in the room
            _huntPanel = Pin(Rect("Hunt", _safe, new Vector2(0.2f, 0.15f), new Vector2(0.8f, 0.24f), Color.clear), Bottom).gameObject;
            var hp = (RectTransform)_huntPanel.transform;
            var huntBar = Rect("Bar", hp, new Vector2(0f, 0.62f), new Vector2(0.58f, 0.9f), new Color(1, 1, 1, 0.2f));
            _huntFill = Rect("Fill", huntBar, Vector2.zero, Vector2.one, Accent).GetComponent<Image>();
            _huntFill.type = Image.Type.Filled;
            _huntFill.fillMethod = Image.FillMethod.Horizontal;
            _huntFill.sprite = MakeWhiteSprite();
            var huntBox = Rect("Text", hp, new Vector2(0f, 0f), new Vector2(0.58f, 0.58f), Panel);
            _huntText = Label(huntBox, "Text", "", 30, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
            Button(hp, "Hiện mã\ntrước mặt", "Show code\nhere", new Vector2(0.61f, 0f), new Vector2(0.8f, 0.9f), () => ShowQrHere?.Invoke());
            Button(hp, "Thoát", "Exit", new Vector2(0.82f, 0f), new Vector2(1f, 0.9f), () => Rescan?.Invoke());
            _huntPanel.SetActive(false);

            _arrow = Rect("Finder Arrow", root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Color(1f, 0.25f, 0.2f, 0.9f), MakeArrowSprite(64));
            _arrow.sizeDelta = new Vector2(120, 120);
            _arrow.GetComponent<Image>().raycastTarget = false;
            _arrow.gameObject.SetActive(false);

            _flash = Rect("Flash", root, Vector2.zero, Vector2.one, Color.clear).GetComponent<Image>();
            _flash.raycastTarget = false;
            _flash.gameObject.SetActive(false);
            SetMode(false, false, false);
            RefreshTexts();
        }

        /// <summary>Inside the mobile game: leave instead of scanning another zone.</summary>
        public void SetEmbedded(bool embedded)
        {
            _embedded = embedded;
            RefreshStateLabels();
        }

        public void ShowHunt(bool on)
        {
            _huntPanel.SetActive(on);
            if (!on) _arrow.gameObject.SetActive(false);
        }

        public void SetHuntProgress(float progress, string text)
        {
            _huntFill.fillAmount = Mathf.Clamp01(progress);
            _huntText.text = text;
        }

        /// <summary>Arrow near the screen edge pointing where the hidden code is (degrees, 0 = right, 90 = up).</summary>
        public void SetFinderArrow(bool visible, float degrees)
        {
            _arrow.gameObject.SetActive(visible);
            if (!visible) return;
            var root = (RectTransform)transform;
            Vector2 half = root.rect.size * 0.5f - new Vector2(140f, 140f);
            float a = degrees * Mathf.Deg2Rad;
            var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            float scale = Mathf.Min(half.x / Mathf.Max(Mathf.Abs(dir.x), 1e-3f), half.y / Mathf.Max(Mathf.Abs(dir.y), 1e-3f));
            _arrow.anchoredPosition = dir * scale;
            _arrow.localRotation = Quaternion.Euler(0f, 0f, degrees - 90f);
        }

        public void SetLight(bool on, float battery)
        {
            _lightKnown = true;
            _battery = battery;
            RefreshLightLabel();
            _lightButton.color = on ? new Color(1f, 0.88f, 0.35f, 0.95f) : new Color(0.35f, 0.33f, 0.28f, 0.75f);
        }

        /// <summary>A red flash over the whole screen (a scare).</summary>
        public void Flash(Color colour)
        {
            _flashColour = colour;
            _flashAlpha = colour.a;
            _flashUntil = Time.unscaledTime + 0.6f;
            _flash.gameObject.SetActive(true);
        }

        public void ShowPlaceChoice(bool on) => _choicePanel.SetActive(on);

        public void ShowLocating(bool on) => _locatingPanel.SetActive(on);

        public void SetLocatingProgress(float progress, string text)
        {
            _locatingFill.fillAmount = Mathf.Clamp01(progress);
            _locatingText.text = text;
        }

        public void SetMode(bool scanning, bool playing, bool result)
        {
            _scanFrame.SetActive(scanning);
            _playControls.SetActive(playing);
            _resultPanel.SetActive(result);
            _choicePanel.SetActive(false);
            _locatingPanel.SetActive(false);
            _huntPanel.SetActive(false);
            _arrow.gameObject.SetActive(false);
            if (!playing) _dotLayer.gameObject.SetActive(false);
        }

        /// <summary>Fixed text (set again soon by the caller, e.g. every frame).</summary>
        public void SetTitle(string title, string stats)
        {
            _titleSource = _statsSource = null;
            _title.text = title;
            _stats.text = stats;
        }

        /// <summary>Text that stays: resolved now and again when the language changes.</summary>
        public void SetTitle(Func<string> title, Func<string> stats)
        {
            _titleSource = title;
            _statsSource = stats;
            _title.text = title != null ? title() : "";
            _stats.text = stats != null ? stats() : "";
        }

        /// <summary>Fixed text (set again soon by the caller, e.g. every frame).</summary>
        public void SetHint(string hint)
        {
            _hintSource = null;
            _hint.text = hint;
        }

        /// <summary>Text that stays: resolved now and again when the language changes.</summary>
        public void SetHint(Func<string> hint)
        {
            _hintSource = hint;
            _hint.text = hint != null ? hint() : "";
        }

        public void SetHandsEnabled(bool on)
        {
            _handsOn = on;
            RefreshStateLabels();
        }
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

        /// <summary>Result text, resolved now and again when the language changes.</summary>
        public void ShowResult(Func<string> text)
        {
            _resultSource = text;
            _result.text = text != null ? text() : "";
            SetMode(false, false, true);
        }

        /// <summary>Every text on screen again, in the current language.</summary>
        void RefreshTexts()
        {
            if (_title == null) return;
            foreach (var (label, vietnamese, english) in _bound)
                if (label != null) label.text = ArText.T(vietnamese, english);
            RefreshStateLabels();
            RefreshLightLabel();
            if (_titleSource != null) _title.text = _titleSource();
            if (_statsSource != null) _stats.text = _statsSource();
            if (_hintSource != null) _hint.text = _hintSource();
            if (_resultSource != null) _result.text = _resultSource();
        }

        void RefreshStateLabels()
        {
            _rescanLabel.text = _embedded ? ArText.T("Thoát", "Exit") : ArText.T("Quét khu khác", "Scan new area");
            _resultButtonLabel.text = _embedded ? ArText.T("Quay lại game", "Back to game") : ArText.T("Quét khu khác", "Scan new area");
            _handsLabel.text = _handsOn == null ? ""
                : _handsOn.Value ? ArText.T("Cử chỉ tay: BẬT", "Gestures: ON") : ArText.T("Cử chỉ tay: TẮT", "Gestures: OFF");
        }

        void RefreshLightLabel()
        {
            string name = ArText.T("ĐÈN", "LIGHT");
            _lightLabel.text = _lightKnown ? $"{name}\n{Mathf.RoundToInt(_battery * 100f)}%" : name;
        }

        /// <summary>landmarks: normalised camera-image coordinates (x right, y down), drawn full screen as the hand
        /// skeleton of the PC hand sigil.</summary>
        public void SetLandmarks(bool visible, Vector2[] landmarks)
        {
            _dotLayer.gameObject.SetActive(visible && landmarks != null);
            if (!visible || landmarks == null) return;
            Vector2 size = _dotLayer.rect.size;
            float aspect = size.y > 1f ? size.x / size.y : 16f / 9f;
            _bones.Prepare(aspect, size.x);
            _joints.Prepare(aspect, size.x);
            _bones.Clear();
            _joints.Clear();
            for (int i = 0; i < _skeletonPoints.Length; i++)
                _skeletonPoints[i] = new Vector2(landmarks[i].x, 1f - landmarks[i].y);
            HandSkeleton.Draw(_bones, _joints, _skeletonPoints);
            _bones.Flush();
            _joints.Flush();
        }

        RawImage SkeletonImage(string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(RawImage));
            var rect = (RectTransform)go.transform;
            rect.SetParent(_dotLayer, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var image = go.GetComponent<RawImage>();
            image.raycastTarget = false;
            return image;
        }

        void OnDestroy()
        {
            ArText.Changed -= RefreshTexts;
            _bones?.Dispose();
            _joints?.Dispose();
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

        /// <summary>Fixed label in both languages; follows language changes.</summary>
        Text Label(RectTransform parent, string name, string vietnamese, string english, int size, TextAnchor anchor, Vector2 min, Vector2 max)
        {
            var label = Label(parent, name, ArText.T(vietnamese, english), size, anchor, min, max);
            _bound.Add((label, vietnamese, english));
            return label;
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

        /// <param name="english">English wording; null when the caller sets the label itself (it then changes with state)</param>
        /// <param name="pin">screen corner / edge to pin a top-level control to (design size kept), or null to stretch with the parent</param>
        Text Button(RectTransform parent, string vietnamese, string english, Vector2 min, Vector2 max, Action onClick, Vector2? pin = null)
        {
            var rect = Rect("Button " + vietnamese, parent, min, max, new Color(0.1f, 0.14f, 0.17f, 0.85f));
            if (pin.HasValue) Pin(rect, pin.Value);
            var button = rect.gameObject.AddComponent<Button>();
            button.onClick.AddListener(() => onClick());
            return english != null
                ? Label(rect, "Text", vietnamese, english, 36, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one)
                : Label(rect, "Text", vietnamese, 36, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
        }

        HoldButton HoldRect(RectTransform parent, string vietnamese, string english, Vector2 min, Vector2 max, Vector2? pin = null)
        {
            var rect = Rect("Hold " + vietnamese, parent, min, max, new Color(0.1f, 0.14f, 0.17f, 0.85f));
            if (pin.HasValue) Pin(rect, pin.Value);
            Label(rect, "Text", vietnamese, english, 32, TextAnchor.MiddleCenter, Vector2.zero, Vector2.one);
            return rect.gameObject.AddComponent<HoldButton>();
        }

        /// <summary>
        /// Turns a rect laid out as fractions of the 1920x1080 design screen into a fixed design-size rect pinned to
        /// <paramref name="corner"/> (0/0.5/1 per axis) at the same distance from it, so it keeps its size and its place
        /// relative to that corner on any screen shape.
        /// </summary>
        static RectTransform Pin(RectTransform rect, Vector2 corner)
        {
            Vector2 min = rect.anchorMin, max = rect.anchorMax;
            var point = new Vector2(Mathf.Lerp(min.x, max.x, corner.x) * Design.x, Mathf.Lerp(min.y, max.y, corner.y) * Design.y);
            rect.anchorMin = rect.anchorMax = rect.pivot = corner;
            rect.sizeDelta = Vector2.Scale(max - min, Design);
            rect.anchoredPosition = point - Vector2.Scale(corner, Design);
            return rect;
        }

        void Update()
        {
            if (_safe != null && Screen.safeArea != _appliedSafeArea) ApplySafeArea();
            if (_flash != null && _flash.gameObject.activeSelf)
            {
                float left = _flashUntil - Time.unscaledTime;
                if (left <= 0f) _flash.gameObject.SetActive(false);
                else _flash.color = new Color(_flashColour.r, _flashColour.g, _flashColour.b, _flashAlpha * left / 0.6f);
            }
        }

        /// <summary>A triangle pointing up.</summary>
        static Sprite MakeArrowSprite(int size)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float v = (y + 0.5f) / size;                // 0 bottom .. 1 tip
                float halfWidth = (1f - v) * 0.5f;
                float u = Mathf.Abs((x + 0.5f) / size - 0.5f);
                float edge = (halfWidth - u) * size;
                texture.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(edge)));
            }
            texture.Apply();
            return Sprite.Create(texture, new UnityEngine.Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        void ApplySafeArea()
        {
            Rect area = Screen.safeArea;
            _appliedSafeArea = area;
            if (Screen.width <= 0 || Screen.height <= 0) return;
            _safe.anchorMin = new Vector2(area.xMin / Screen.width, area.yMin / Screen.height);
            _safe.anchorMax = new Vector2(area.xMax / Screen.width, area.yMax / Screen.height);
            _safe.offsetMin = _safe.offsetMax = Vector2.zero;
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
