using System;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Localization;
using NightShiftjanitor.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// On-screen controls for the mobile version, in the HUD style (Departure Mono, soft white, dark glass, dried
    /// blood when pressed). Left: floating joystick with RUN above it, pause top-left. Right: the rest of the screen
    /// drags the view; INTERACT (hold to clean), USE (held item, e.g. flashlight), JUMP and DROP sit bottom-right.
    /// Tapping a hotbar slot selects it. Scenes ask for extra buttons through <see cref="TouchControls.Request"/>
    /// (skip, flip the note, peek out of the door...), stacked above the right cluster.
    /// Built in code at start-up; nothing exists on PC.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public sealed class MobileTouchHud : MonoBehaviour
    {
        private const int SortingOrder = 90;   // above the gameplay HUD, under the menu (100) and cards (140)

        internal static readonly Color Glass = new Color(0f, 0f, 0f, .38f);
        internal static readonly Color GlassPressed = new Color32(139, 16, 18, 190);
        internal static readonly Color Ring = new Color32(242, 242, 238, 150);
        internal static readonly Color RingActive = new Color32(242, 242, 238, 235);
        internal static readonly Color Highlight = new Color32(242, 242, 238, 70);

        private static MobileTouchHud _instance;
        private static Sprite _disc, _ring;
        private static TMP_FontAsset _font;

        private Canvas _canvas;
        private RectTransform _safe;
        private CanvasGroup _gameplayGroup, _movementGroup;
        private TouchJoystick _joystick;
        private TouchButton _run, _interact, _use, _jump, _drop, _pause;
        private TMP_Text _useLabel;
        private RectTransform _contextColumn;
        private readonly List<TouchButton> _contextButtons = new List<TouchButton>();
        private readonly List<RectTransform> _controlRects = new List<RectTransform>();
        private SlotUI[] _slots = Array.Empty<SlotUI>();
        private float _nextSlotSearch;
        private float _idleMoveSeconds;
        private Rect _lastSafeArea;
        private PlayerController _player;
        private float _nextCanvasScan;
        private readonly HashSet<int> _adaptedScalers = new HashSet<int>();
        private Image _lookImage;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (!MobilePlatform.IsMobile || _instance != null) return;
            var root = new GameObject("Mobile Touch HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            DontDestroyOnLoad(root);
            root.AddComponent<MobileTouchHud>();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _instance = null;
            _disc = _ring = null;
            _font = null;
        }

        private void Awake()
        {
            _instance = this;
            _canvas = GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = SortingOrder;
            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            Build();
            TouchControls.IsOverControl = IsOverControl;
        }

        private void OnDestroy()
        {
            if (_instance != this) return;
            _instance = null;
            TouchControls.IsOverControl = null;
            TouchControls.ReleaseAll();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) TouchControls.ReleaseAll();
        }

        // ---- Layout -----------------------------------------------------------------------------------------

        private void Build()
        {
            _safe = NewRect("Safe Area", transform);
            Stretch(_safe);

            // The look area fills the screen behind every control.
            var look = NewRect("Look Area", _safe);
            Stretch(look);
            _lookImage = look.gameObject.AddComponent<Image>();
            _lookImage.color = Color.clear;
            var lookArea = look.gameObject.AddComponent<TouchLookArea>();
            lookArea.Tapped = OnLookTap;

            var gameplay = NewRect("Gameplay Controls", _safe);
            Stretch(gameplay);
            _gameplayGroup = gameplay.gameObject.AddComponent<CanvasGroup>();

            var movement = NewRect("Movement", gameplay);
            Stretch(movement);
            _movementGroup = movement.gameObject.AddComponent<CanvasGroup>();

            // Left: the joystick floats inside the lower-left zone and rests at its default spot.
            var zone = NewRect("Joystick Zone", movement);
            zone.anchorMin = new Vector2(0f, 0f);
            zone.anchorMax = new Vector2(.36f, .66f);
            zone.offsetMin = zone.offsetMax = Vector2.zero;
            var zoneImage = zone.gameObject.AddComponent<Image>();
            zoneImage.color = Color.clear;
            _joystick = zone.gameObject.AddComponent<TouchJoystick>();
            _joystick.Build(new Vector2(290f, 340f), 135f);   // rests above the stress brain
            _controlRects.Add(zone);

            _run = NewButton("Run", movement, new Vector2(0f, 0f), new Vector2(110f, 610f), 112f, L("CHẠY", "RUN"), 26f);
            _run.Toggle = true;
            _run.OnToggle = on => TouchControls.SprintToggled = on;

            // Top-right under the clock: the objectives list owns the top-left corner.
            _pause = NewButton("Pause", gameplay, new Vector2(1f, 1f), new Vector2(-90f, -185f), 92f, "II", 34f);
            _pause.OnTap = () => PlayerInputs.Instance?.PressTouchCancel();

            // Right cluster, bottom-right.
            // Right cluster sits above the wallet and the autosave note.
            _interact = NewButton("Interact", gameplay, new Vector2(1f, 0f), new Vector2(-330f, 310f), 190f,
                L("TƯƠNG\nTÁC", "INTER-\nACT"), 30f);
            _interact.OnHold = held => TouchControls.InteractHeld = held;

            _jump = NewButton("Jump", movement, new Vector2(1f, 0f), new Vector2(-125f, 245f), 128f, L("NHẢY", "JUMP"), 26f);
            _jump.OnTap = () => PlayerInputs.Instance?.PressTouchJump();

            _use = NewButton("Use", gameplay, new Vector2(1f, 0f), new Vector2(-150f, 440f), 124f, L("DÙNG", "USE"), 26f);
            _useLabel = _use.Label;
            _use.OnTap = () => PlayerInputs.Instance?.PressTouchAttack();

            _drop = NewButton("Drop", gameplay, new Vector2(1f, 0f), new Vector2(-510f, 215f), 100f, L("BỎ", "DROP"), 24f);
            _drop.OnTap = () => PlayerInputs.Instance?.PressTouchDrop();

            // Context buttons stack upwards above the right cluster, on their own canvas above videos and cards.
            var contextLayer = NewRect("Context Layer", _safe);
            Stretch(contextLayer);
            var contextCanvas = contextLayer.gameObject.AddComponent<Canvas>();
            contextCanvas.overrideSorting = true;
            contextCanvas.sortingOrder = 160;
            contextLayer.gameObject.AddComponent<GraphicRaycaster>();
            _contextColumn = NewRect("Context Buttons", contextLayer);
            _contextColumn.anchorMin = _contextColumn.anchorMax = new Vector2(1f, 0f);
            _contextColumn.pivot = new Vector2(1f, 0f);
            _contextColumn.anchoredPosition = new Vector2(-40f, 560f);
            _contextColumn.sizeDelta = new Vector2(360f, 500f);
        }

        private TouchButton NewButton(string name, Transform parent, Vector2 anchor, Vector2 position, float size,
            string label, float fontSize)
        {
            var rect = NewRect(name, parent);
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(size, size);
            var button = rect.gameObject.AddComponent<TouchButton>();
            button.Build(DiscSprite, RingSprite, label, fontSize);
            _controlRects.Add(rect);
            return button;
        }

        private TouchButton NewContextButton()
        {
            var rect = NewRect("Context", _contextColumn);
            rect.anchorMin = rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(1f, 0f);
            rect.sizeDelta = new Vector2(320f, 84f);
            var button = rect.gameObject.AddComponent<TouchButton>();
            button.Build(null, null, string.Empty, 26f);
            _controlRects.Add(rect);
            return button;
        }

        // ---- Per frame ----------------------------------------------------------------------------------------

        private void Update()
        {
            TouchControls.TrackTaps();
            ApplySafeArea();
            if (Time.unscaledTime >= _nextCanvasScan) AdaptCanvases();
            PlayerInputs inputs = PlayerInputs.Instance;
            if (_player == null && inputs != null) inputs.TryGetComponent(out _player);

            bool inputActive = inputs != null && inputs.GameplayInputActive;
            // Menus, the notebook, the shop and dialogue choices sit under this canvas: never cover them.
            if (_lookImage.raycastTarget != inputActive) _lookImage.raycastTarget = inputActive;
            bool gameplay = inputActive && !HudVisibility.IsHidden && Time.timeScale > 0f;
            SetGroup(_gameplayGroup, gameplay);
            bool canMove = gameplay && (_player == null || !_player.IsScriptedMovementLocked);
            SetGroup(_movementGroup, canMove);
            if (!canMove) _joystick.Release();

            // RUN switches itself off once the player stops walking.
            if (TouchControls.SprintToggled)
            {
                _idleMoveSeconds = TouchControls.Move.sqrMagnitude < .01f ? _idleMoveSeconds + Time.unscaledDeltaTime : 0f;
                if (_idleMoveSeconds > .6f || !canMove) _run.SetToggled(false);
            }
            else _idleMoveSeconds = 0f;

            ItemDataSO held = InventorySystem.Instance != null ? InventorySystem.Instance.ActiveItemOnHand : null;
            SetVisible(_use, held != null);
            SetVisible(_drop, held != null);
            if (held != null && _useLabel != null)
            {
                bool flashlight = held.name.IndexOf("flash", StringComparison.OrdinalIgnoreCase) >= 0;
                string text = flashlight ? L("ĐÈN", "LIGHT") : L("DÙNG", "USE");
                if (_useLabel.text != text) _useLabel.text = text;
            }
            _interact.SetHighlighted(PlayerInteraction.PromptShowing);

            UpdateContextButtons();
            if (Time.unscaledTime >= _nextSlotSearch && (_slots.Length == 0 || _slots[0] == null))
            {
                _nextSlotSearch = Time.unscaledTime + 1f;
                HotbarUI hotbar = FindFirstObjectByType<HotbarUI>();
                _slots = hotbar != null ? hotbar.GetComponentsInChildren<SlotUI>(true) : Array.Empty<SlotUI>();
            }
        }

        private void UpdateContextButtons()
        {
            List<TouchControls.ContextAction> actions = TouchControls.VisibleActions();
            if (Time.timeScale <= 0f) actions.Clear();   // never over the pause menu
            while (_contextButtons.Count < actions.Count) _contextButtons.Add(NewContextButton());
            for (int i = 0; i < _contextButtons.Count; i++)
            {
                TouchButton button = _contextButtons[i];
                bool show = i < actions.Count;
                if (button.gameObject.activeSelf != show)
                {
                    if (!show) button.ForceRelease();
                    button.gameObject.SetActive(show);
                }
                if (!show) continue;
                TouchControls.ContextAction action = actions[i];
                ((RectTransform)button.transform).anchoredPosition = new Vector2(0f, i * 100f);
                if (button.Label.text != action.Label) button.Label.text = action.Label;
                button.Context = action;
            }
        }

        /// <summary>
        /// Every HUD and menu canvas is authored at 1920x1080. "Expand" keeps that whole area on screen at any
        /// aspect: 20:9 phones fit the height (extra room left/right), 16:10 tablets fit the width.
        /// </summary>
        private void AdaptCanvases()
        {
            _nextCanvasScan = Time.unscaledTime + .5f;
            foreach (CanvasScaler scaler in FindObjectsByType<CanvasScaler>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!_adaptedScalers.Add(scaler.GetInstanceID())) continue;
                if (scaler.uiScaleMode != CanvasScaler.ScaleMode.ScaleWithScreenSize) continue;
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            }
        }

        private void ApplySafeArea()
        {
            Rect area = Screen.safeArea;
            if (area == _lastSafeArea || Screen.width <= 0 || Screen.height <= 0) return;
            _lastSafeArea = area;
            _safe.anchorMin = new Vector2(area.xMin / Screen.width, area.yMin / Screen.height);
            _safe.anchorMax = new Vector2(area.xMax / Screen.width, area.yMax / Screen.height);
            _safe.offsetMin = _safe.offsetMax = Vector2.zero;
        }

        private static void SetGroup(CanvasGroup group, bool visible)
        {
            float alpha = visible ? 1f : 0f;
            if (!Mathf.Approximately(group.alpha, alpha)) group.alpha = alpha;
            if (group.blocksRaycasts != visible)
            {
                group.blocksRaycasts = visible;
                group.interactable = visible;
                if (!visible)
                    foreach (var button in group.GetComponentsInChildren<TouchButton>(true)) button.ForceRelease();
            }
        }

        private static void SetVisible(TouchButton button, bool visible)
        {
            if (button.gameObject.activeSelf == visible) return;
            if (!visible) button.ForceRelease();
            button.gameObject.SetActive(visible);
        }

        // ---- Hit tests ------------------------------------------------------------------------------------

        /// <summary>A short tap on the look area: select the hotbar slot under the finger, if any.</summary>
        private void OnLookTap(PointerEventData eventData)
        {
            PlayerInputs inputs = PlayerInputs.Instance;
            if (inputs == null || !inputs.GameplayInputActive) return;
            for (int i = 0; i < _slots.Length; i++)
            {
                SlotUI slot = _slots[i];
                if (slot == null || !slot.isActiveAndEnabled) continue;
                var rect = (RectTransform)slot.transform;
                Canvas canvas = slot.GetComponentInParent<Canvas>();
                Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
                if (RectTransformUtility.RectangleContainsScreenPoint(rect, eventData.position, camera))
                {
                    inputs.PressTouchSlot(i);
                    return;
                }
            }
        }

        /// <summary>Raw screen point (before the CRT pointer mapping) lies on a visible touch control.</summary>
        private bool IsOverControl(Vector2 screenPoint)
        {
            Vector2 point = DisplayCurvature.MapPointer(screenPoint);
            Camera camera = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
            foreach (RectTransform rect in _controlRects)
            {
                if (rect == null || !rect.gameObject.activeInHierarchy) continue;
                CanvasGroup group = rect.GetComponentInParent<CanvasGroup>();
                if (group != null && !group.blocksRaycasts) continue;
                if (RectTransformUtility.RectangleContainsScreenPoint(rect, point, camera)) return true;
            }
            return false;
        }

        // ---- Helpers ------------------------------------------------------------------------------------------

        internal static string L(string vi, string en) => GameLocalization.Pair(vi, en);

        internal static TMP_FontAsset Font => _font != null ? _font : _font = Resources.Load<TMP_FontAsset>("UI/Departure Mono Viet");

        internal static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        internal static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        internal static TMP_Text NewLabel(Transform parent, string text, float size)
        {
            var go = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var label = go.GetComponent<TextMeshProUGUI>();
            if (Font != null) label.font = Font;
            label.text = text;
            label.fontSize = size;
            label.alignment = TextAlignmentOptions.Center;
            label.color = HudStyle.Text;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            label.lineSpacing = -18f;
            label.raycastTarget = false;
            HudStyle.Outline(label, .14f);
            Stretch(label.rectTransform);
            return label;
        }

        internal static Sprite DiscSprite => _disc != null ? _disc : _disc = MakeCircle(false);
        internal static Sprite RingSprite => _ring != null ? _ring : _ring = MakeCircle(true);

        /// <summary>Anti-aliased disc or 3px ring, generated once (no texture asset to import or compress).</summary>
        private static Sprite MakeCircle(bool ring)
        {
            const int size = 256;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            float radius = size * .5f - 1f;
            float thickness = 5f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = x + .5f - size * .5f, dy = y + .5f - size * .5f;
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                float outer = Mathf.Clamp01(radius - distance + .5f);
                float alpha = ring ? outer * Mathf.Clamp01(distance - (radius - thickness) + .5f) : outer;
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(.5f, .5f), 100f);
        }
    }

    /// <summary>A round (or, for context actions, pill) touch button: tap, hold or toggle.</summary>
    internal sealed class TouchButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        public Action OnTap;
        public Action<bool> OnHold;
        public Action<bool> OnToggle;
        public bool Toggle;
        public TouchControls.ContextAction Context;
        public TMP_Text Label { get; private set; }

        private Image _fill, _edge, _glow;
        private int _pointer = int.MinValue;
        private bool _toggled, _highlighted;

        public void Build(Sprite disc, Sprite ring, string label, float fontSize)
        {
            _fill = gameObject.AddComponent<Image>();
            _fill.sprite = disc;
            _fill.color = MobileTouchHud.Glass;
            _fill.raycastTarget = true;
            if (disc != null)
            {
                _glow = NewImage("Glow", disc, MobileTouchHud.Highlight, 1.18f);
                _glow.transform.SetAsFirstSibling();
                _glow.enabled = false;
            }
            if (ring != null) _edge = NewImage("Ring", ring, MobileTouchHud.Ring, 1f);
            else AddPillEdges();
            Label = MobileTouchHud.NewLabel(transform, label, fontSize);
        }

        private Image NewImage(string name, Sprite sprite, Color color, float scale)
        {
            var rect = MobileTouchHud.NewRect(name, transform);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = ((RectTransform)transform).sizeDelta * scale;
            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private void AddPillEdges()
        {
            // Context buttons: the controls-card key cap look, a thin outline as four edges.
            Edge(new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 3f));
            Edge(new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 3f));
            Edge(new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(3f, 0f));
            Edge(new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(3f, 0f));
        }

        private void Edge(Vector2 min, Vector2 max, Vector2 thickness)
        {
            var rect = MobileTouchHud.NewRect("Edge", transform);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = thickness;
            var image = rect.gameObject.AddComponent<Image>();
            image.color = MobileTouchHud.Ring;
            image.raycastTarget = false;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_pointer != int.MinValue) return;
            _pointer = eventData.pointerId;
            Refresh();
            if (Toggle) SetToggled(!_toggled);
            OnHold?.Invoke(true);
            OnTap?.Invoke();
            if (Context != null) TouchControls.SetDown(Context, true);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.pointerId == _pointer) ForceRelease();
        }

        public void ForceRelease()
        {
            if (_pointer == int.MinValue) return;
            _pointer = int.MinValue;
            OnHold?.Invoke(false);
            if (Context != null) TouchControls.SetDown(Context, false);
            Refresh();
        }

        private void OnDisable() => ForceRelease();

        public void SetToggled(bool on)
        {
            if (_toggled == on) return;
            _toggled = on;
            OnToggle?.Invoke(on);
            Refresh();
        }

        public void SetHighlighted(bool on)
        {
            if (_highlighted == on) return;
            _highlighted = on;
            Refresh();
        }

        private void Refresh()
        {
            bool pressed = _pointer != int.MinValue;
            _fill.color = pressed || _toggled ? MobileTouchHud.GlassPressed : MobileTouchHud.Glass;
            Color edge = pressed || _toggled || _highlighted ? MobileTouchHud.RingActive : MobileTouchHud.Ring;
            if (_edge != null) _edge.color = edge;
            if (_glow != null) _glow.enabled = _highlighted && !pressed;
        }
    }

    /// <summary>Floating joystick: the base jumps to where the thumb lands inside its zone, then returns to rest.</summary>
    internal sealed class TouchJoystick : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler,
        IInitializePotentialDragHandler
    {
        private RectTransform _zone, _base, _knob;
        private Vector2 _rest;
        private float _radius;
        private int _pointer = int.MinValue;
        private Image _baseRing;

        public void Build(Vector2 restPosition, float radius)
        {
            _zone = (RectTransform)transform;
            _rest = restPosition;
            _radius = radius;
            _base = MobileTouchHud.NewRect("Base", _zone);
            _base.anchorMin = _base.anchorMax = Vector2.zero;
            _base.pivot = new Vector2(.5f, .5f);
            _base.sizeDelta = Vector2.one * radius * 2f;
            _base.anchoredPosition = restPosition;
            var fill = _base.gameObject.AddComponent<Image>();
            fill.sprite = MobileTouchHud.DiscSprite;
            fill.color = new Color(0f, 0f, 0f, .28f);
            fill.raycastTarget = false;
            var ring = MobileTouchHud.NewRect("Ring", _base);
            MobileTouchHud.Stretch(ring);
            _baseRing = ring.gameObject.AddComponent<Image>();
            _baseRing.sprite = MobileTouchHud.RingSprite;
            _baseRing.color = MobileTouchHud.Ring;
            _baseRing.raycastTarget = false;

            _knob = MobileTouchHud.NewRect("Knob", _base);
            _knob.anchorMin = _knob.anchorMax = _knob.pivot = new Vector2(.5f, .5f);
            _knob.sizeDelta = Vector2.one * radius * .82f;
            var knob = _knob.gameObject.AddComponent<Image>();
            knob.sprite = MobileTouchHud.DiscSprite;
            knob.color = new Color32(242, 242, 238, 95);
            knob.raycastTarget = false;
            var knobRing = MobileTouchHud.NewRect("Ring", _knob);
            MobileTouchHud.Stretch(knobRing);
            var knobEdge = knobRing.gameObject.AddComponent<Image>();
            knobEdge.sprite = MobileTouchHud.RingSprite;
            knobEdge.color = MobileTouchHud.RingActive;
            knobEdge.raycastTarget = false;
        }

        public void OnInitializePotentialDrag(PointerEventData eventData) => eventData.useDragThreshold = false;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_pointer != int.MinValue) return;
            _pointer = eventData.pointerId;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_zone, eventData.position,
                    eventData.pressEventCamera, out Vector2 local))
            {
                // Keep the whole base inside the zone so the thumb has room in every direction.
                Vector2 size = _zone.rect.size;
                Vector2 fromCorner = local - _zone.rect.min;
                fromCorner.x = Mathf.Clamp(fromCorner.x, _radius * .8f, Mathf.Max(_radius * .8f, size.x - _radius * .8f));
                fromCorner.y = Mathf.Clamp(fromCorner.y, _radius * .8f, Mathf.Max(_radius * .8f, size.y - _radius * .8f));
                _base.anchoredPosition = fromCorner;
            }
            _baseRing.color = MobileTouchHud.RingActive;
            OnDrag(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.pointerId != _pointer) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_base, eventData.position,
                    eventData.pressEventCamera, out Vector2 local)) return;
            Vector2 offset = Vector2.ClampMagnitude(local, _radius);
            _knob.anchoredPosition = offset;
            Vector2 value = offset / _radius;
            // Small dead zone, then full range: walking pace follows the thumb like a gamepad stick.
            float magnitude = value.magnitude;
            value = magnitude < .12f ? Vector2.zero : value / magnitude * Mathf.InverseLerp(.12f, 1f, magnitude);
            TouchControls.Move = value;
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.pointerId == _pointer) Release();
        }

        public void Release()
        {
            if (_pointer == int.MinValue && _knob.anchoredPosition == Vector2.zero) return;
            _pointer = int.MinValue;
            TouchControls.Move = Vector2.zero;
            _knob.anchoredPosition = Vector2.zero;
            _base.anchoredPosition = _rest;
            _baseRing.color = MobileTouchHud.Ring;
        }

        private void OnDisable() => Release();
    }

    /// <summary>The empty part of the screen: one finger drags the view; a quick tap is reported for hotbar taps.</summary>
    internal sealed class TouchLookArea : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler,
        IInitializePotentialDragHandler
    {
        public Action<PointerEventData> Tapped;
        private int _pointer = int.MinValue;
        private float _downTime;
        private Vector2 _downPosition;
        private float _travel;

        public void OnInitializePotentialDrag(PointerEventData eventData) => eventData.useDragThreshold = false;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_pointer != int.MinValue) return;
            _pointer = eventData.pointerId;
            _downTime = Time.unscaledTime;
            _downPosition = eventData.position;
            _travel = 0f;
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.pointerId != _pointer) return;
            _travel += eventData.delta.magnitude;
            TouchControls.AddLook(eventData.delta);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.pointerId != _pointer) return;
            _pointer = int.MinValue;
            float tapTravel = 24f * Mathf.Max(1f, Screen.height / 1080f);
            if (Time.unscaledTime - _downTime < .3f && _travel < tapTravel &&
                (eventData.position - _downPosition).magnitude < tapTravel)
                Tapped?.Invoke(eventData);
        }

        private void OnDisable() => _pointer = int.MinValue;
    }
}
