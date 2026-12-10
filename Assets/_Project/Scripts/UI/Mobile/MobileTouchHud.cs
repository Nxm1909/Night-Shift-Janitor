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
    /// blood when pressed). Left: floating joystick with RUN above it. Right: INTERACT (hold to clean), JUMP,
    /// CROUCH, USE (held item, e.g. flashlight) and DROP; pause under the clock. The rest of the screen drags the
    /// view; tapping a hotbar slot selects it. Every control's place and size come from <see cref="TouchLayout"/>,
    /// which the player edits in Settings &gt; Controls. Scenes ask for extra buttons through
    /// <see cref="TouchControls.Request"/> (flip the note, peek out of the door...), stacked on the right.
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
        private TouchButton _run, _crouch, _interact, _use, _jump, _drop, _pause;
        private readonly Dictionary<string, TouchButton> _buttons = new Dictionary<string, TouchButton>();
        private RectTransform _contextColumn;
        private readonly List<TouchButton> _contextButtons = new List<TouchButton>();
        private readonly List<RectTransform> _controlRects = new List<RectTransform>();
        private SlotUI[] _slots = Array.Empty<SlotUI>();
        private float _nextSlotSearch;
        private float _idleMoveSeconds;
        private Rect _lastSafeArea;
        private PlayerController _player;
        private PlayerMovement _movement;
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
            ConfigureScaler(GetComponent<CanvasScaler>());
            Build();
            ApplyLayout();
            TouchLayout.Changed += ApplyLayout;
            GameLocalization.Changed += RefreshLabels;
            TouchControls.IsOverControl = IsOverControl;
        }

        private void OnDestroy()
        {
            TouchLayout.Changed -= ApplyLayout;
            GameLocalization.Changed -= RefreshLabels;
            if (_instance != this) return;
            _instance = null;
            TouchControls.IsOverControl = null;
            TouchControls.ReleaseAll();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) TouchControls.ReleaseAll();
        }

        internal static void ConfigureScaler(CanvasScaler scaler)
        {
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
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
            look.gameObject.AddComponent<TouchLookArea>().Tapped = OnScreenTap;

            var gameplay = NewRect("Gameplay Controls", _safe);
            Stretch(gameplay);
            _gameplayGroup = gameplay.gameObject.AddComponent<CanvasGroup>();

            var movement = NewRect("Movement", gameplay);
            Stretch(movement);
            _movementGroup = movement.gameObject.AddComponent<CanvasGroup>();

            // The joystick floats inside a square around its resting place (2 diameters wide), so it never
            // reaches the hotbar; a quick tap inside it still selects a hotbar slot.
            var zone = NewRect("Joystick Zone", movement);
            zone.gameObject.AddComponent<Image>().color = Color.clear;
            _joystick = zone.gameObject.AddComponent<TouchJoystick>();
            _joystick.Build();
            _joystick.Tapped = OnScreenTap;
            _controlRects.Add(zone);

            _run = NewButton(TouchLayout.Run, movement, 26f);
            _run.Toggle = true;
            _run.OnToggle = on => TouchControls.SprintToggled = on;

            _pause = NewButton(TouchLayout.Pause, gameplay, 34f);
            _pause.OnTap = () => PlayerInputs.Instance?.PressTouchCancel();

            _interact = NewButton(TouchLayout.Interact, gameplay, 30f);
            _interact.OnHold = held => TouchControls.InteractHeld = held;

            _jump = NewButton(TouchLayout.Jump, movement, 26f);
            _jump.OnTap = () => PlayerInputs.Instance?.PressTouchJump();

            // Crouch toggles; the button stays lit while crouched (the game can also stand the player up).
            _crouch = NewButton(TouchLayout.Crouch, movement, 24f);
            _crouch.OnTap = () => PlayerInputs.Instance?.PressTouchCrouch();

            _use = NewButton(TouchLayout.Use, gameplay, 26f);
            _use.OnTap = () => PlayerInputs.Instance?.PressTouchAttack();

            _drop = NewButton(TouchLayout.Drop, gameplay, 24f);
            _drop.OnTap = () => PlayerInputs.Instance?.PressTouchDrop();

            // Context buttons stack upwards on the right, on their own canvas above videos and cards.
            var contextLayer = NewRect("Context Layer", _safe);
            Stretch(contextLayer);
            var contextCanvas = contextLayer.gameObject.AddComponent<Canvas>();
            contextCanvas.overrideSorting = true;
            contextCanvas.sortingOrder = 160;
            contextLayer.gameObject.AddComponent<GraphicRaycaster>();
            _contextColumn = NewRect("Context Buttons", contextLayer);
            _contextColumn.anchorMin = _contextColumn.anchorMax = new Vector2(1f, 0f);
            _contextColumn.pivot = new Vector2(1f, 0f);
            _contextColumn.anchoredPosition = new Vector2(-40f, 640f);
            _contextColumn.sizeDelta = new Vector2(360f, 400f);
        }

        private TouchButton NewButton(string id, Transform parent, float fontSize)
        {
            TouchLayout.Slot slot = TouchLayout.Default(id);
            var rect = NewRect(id, parent);
            rect.anchorMin = rect.anchorMax = slot.Anchor;
            rect.pivot = new Vector2(.5f, .5f);
            var button = rect.gameObject.AddComponent<TouchButton>();
            button.Build(DiscSprite, RingSprite, L(slot.LabelVi, slot.LabelEn), fontSize);
            _controlRects.Add(rect);
            _buttons[id] = button;
            return button;
        }

        /// <summary>
        /// Rewrites every fixed button label from its layout slot when the player switches language (the HUD is built
        /// once at start-up and lives across scenes). USE is skipped: Update names it after the held item every frame.
        /// </summary>
        private void RefreshLabels()
        {
            foreach (var pair in _buttons)
            {
                if (pair.Value == null || pair.Value == _use || pair.Value.Label == null) continue;
                TouchLayout.Slot slot = TouchLayout.Default(pair.Key);
                pair.Value.Label.text = L(slot.LabelVi, slot.LabelEn);
            }
        }

        /// <summary>Puts every control where the saved layout says (also after the layout editor saves).</summary>
        private void ApplyLayout()
        {
            foreach (var pair in _buttons)
            {
                var rect = (RectTransform)pair.Value.transform;
                rect.anchoredPosition = TouchLayout.Position(pair.Key);
                pair.Value.SetScale(TouchLayout.Default(pair.Key).Size, TouchLayout.Scale(pair.Key));
            }
            _joystick.SetLayout(TouchLayout.Position(TouchLayout.Joystick), TouchLayout.Size(TouchLayout.Joystick) * .5f);
            _gameplayGroup.alpha = _gameplayGroup.blocksRaycasts ? TouchLayout.Opacity : 0f;
            _movementGroup.alpha = _movementGroup.blocksRaycasts ? 1f : 0f;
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
            if (_player == null && inputs != null)
            {
                inputs.TryGetComponent(out _player);
                inputs.TryGetComponent(out _movement);
            }

            bool inputActive = inputs != null && inputs.GameplayInputActive && !TouchLayoutEditor.IsOpen;
            // Menus, the notebook, the shop and dialogue choices sit under this canvas: never cover them.
            if (_lookImage.raycastTarget != inputActive) _lookImage.raycastTarget = inputActive;
            bool gameplay = inputActive && !HudVisibility.IsHidden && Time.timeScale > 0f;
            SetGroup(_gameplayGroup, gameplay, TouchLayout.Opacity);
            bool canMove = gameplay && (_player == null || !_player.IsScriptedMovementLocked);
            SetGroup(_movementGroup, canMove, 1f);
            if (!canMove) _joystick.Release();

            // RUN switches itself off once the player stops walking.
            if (TouchControls.SprintToggled)
            {
                _idleMoveSeconds = TouchControls.Move.sqrMagnitude < .01f ? _idleMoveSeconds + Time.unscaledDeltaTime : 0f;
                if (_idleMoveSeconds > .6f || !canMove) _run.SetToggled(false);
            }
            else _idleMoveSeconds = 0f;
            _crouch.SetLit(_movement != null && _movement.IsCrouching);

            ItemDataSO held = InventorySystem.Instance != null ? InventorySystem.Instance.ActiveItemOnHand : null;
            SetVisible(_use, held != null);
            SetVisible(_drop, held != null);
            if (held != null)
            {
                bool flashlight = held.name.IndexOf("flash", StringComparison.OrdinalIgnoreCase) >= 0;
                string text = flashlight ? L("ĐÈN", "LIGHT") : L("DÙNG", "USE");
                if (_use.Label.text != text) _use.Label.text = text;
            }
            _interact.SetHighlighted(PlayerInteraction.PromptShowing);

            UpdateContextButtons();
            if (Time.unscaledTime >= _nextSlotSearch && (_slots.Length == 0 || _slots[0] == null))
            {
                _nextSlotSearch = Time.unscaledTime + 1f;
                HotbarUI hotbar = NightShiftJanitor.Core.SceneLookup.Find<HotbarUI>();
                _slots = hotbar != null ? hotbar.GetComponentsInChildren<SlotUI>(true) : Array.Empty<SlotUI>();
            }
        }

        private void UpdateContextButtons()
        {
            List<TouchControls.ContextAction> actions = TouchControls.VisibleActions();
            if (Time.timeScale <= 0f || TouchLayoutEditor.IsOpen) actions.Clear();   // never over the pause menu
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
            FitSafeArea(_safe, area);
        }

        internal static void FitSafeArea(RectTransform rect, Rect area)
        {
            rect.anchorMin = new Vector2(area.xMin / Screen.width, area.yMin / Screen.height);
            rect.anchorMax = new Vector2(area.xMax / Screen.width, area.yMax / Screen.height);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void SetGroup(CanvasGroup group, bool visible, float opacity)
        {
            float alpha = visible ? opacity : 0f;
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

        /// <summary>A short tap on the empty screen or the joystick zone: select the hotbar slot under it, if any.</summary>
        private void OnScreenTap(PointerEventData eventData)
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
        private bool _toggled, _highlighted, _lit;
        private float _fontSize;

        public void Build(Sprite disc, Sprite ring, string label, float fontSize)
        {
            _fontSize = fontSize;
            _fill = gameObject.AddComponent<Image>();
            _fill.sprite = disc;
            _fill.color = MobileTouchHud.Glass;
            _fill.raycastTarget = true;
            if (disc != null)
            {
                _glow = NewImage("Glow", disc, MobileTouchHud.Highlight, .09f);
                _glow.transform.SetAsFirstSibling();
                _glow.enabled = false;
            }
            if (ring != null) _edge = NewImage("Ring", ring, MobileTouchHud.Ring, 0f);
            else AddPillEdges();
            Label = MobileTouchHud.NewLabel(transform, label, fontSize);
        }

        /// <summary>Diameter = authored size x scale; the label scales with it.</summary>
        public void SetScale(float size, float scale)
        {
            ((RectTransform)transform).sizeDelta = Vector2.one * size * scale;
            Label.fontSize = _fontSize * scale;
        }

        /// <summary>Child image stretched over the button, grown by <paramref name="grow"/> of its size per side.</summary>
        private Image NewImage(string name, Sprite sprite, Color color, float grow)
        {
            var rect = MobileTouchHud.NewRect(name, transform);
            rect.anchorMin = new Vector2(-grow, -grow);
            rect.anchorMax = new Vector2(1f + grow, 1f + grow);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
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

        /// <summary>Shows a state owned by the game (e.g. crouching) without acting on it.</summary>
        public void SetLit(bool on)
        {
            if (_lit == on) return;
            _lit = on;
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
            bool active = pressed || _toggled || _lit;
            _fill.color = active ? MobileTouchHud.GlassPressed : MobileTouchHud.Glass;
            Color edge = active || _highlighted ? MobileTouchHud.RingActive : MobileTouchHud.Ring;
            if (_edge != null) _edge.color = edge;
            if (_glow != null) _glow.enabled = _highlighted && !pressed;
        }
    }

    /// <summary>
    /// Floating joystick: the base jumps to where the thumb lands inside its zone (a square two diameters wide
    /// around the resting place), then returns to rest. A quick tap without dragging is passed on (hotbar).
    /// </summary>
    internal sealed class TouchJoystick : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler,
        IInitializePotentialDragHandler
    {
        public Action<PointerEventData> Tapped;
        private RectTransform _zone, _base, _knob;
        private float _radius = 135f;
        private int _pointer = int.MinValue;
        private Image _baseRing;
        private float _downTime, _travel;

        public void Build()
        {
            _zone = (RectTransform)transform;
            _zone.anchorMin = _zone.anchorMax = Vector2.zero;
            _zone.pivot = new Vector2(.5f, .5f);
            _base = MobileTouchHud.NewRect("Base", _zone);
            _base.anchorMin = _base.anchorMax = _base.pivot = new Vector2(.5f, .5f);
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

        public void SetLayout(Vector2 rest, float radius)
        {
            Release();
            _radius = radius;
            _zone.anchoredPosition = rest;
            _zone.sizeDelta = Vector2.one * radius * 4f;
            _base.sizeDelta = Vector2.one * radius * 2f;
            _base.anchoredPosition = Vector2.zero;
            _knob.sizeDelta = Vector2.one * radius * .82f;
        }

        public void OnInitializePotentialDrag(PointerEventData eventData) => eventData.useDragThreshold = false;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_pointer != int.MinValue) return;
            _pointer = eventData.pointerId;
            _downTime = Time.unscaledTime;
            _travel = 0f;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_zone, eventData.position,
                    eventData.pressEventCamera, out Vector2 local))
            {
                // Keep the whole base inside the zone so the thumb has room in every direction.
                float limit = Mathf.Max(0f, _zone.rect.width * .5f - _radius * .8f);
                _base.anchoredPosition = new Vector2(Mathf.Clamp(local.x, -limit, limit), Mathf.Clamp(local.y, -limit, limit));
            }
            _baseRing.color = MobileTouchHud.RingActive;
            OnDrag(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.pointerId != _pointer) return;
            _travel += eventData.delta.magnitude;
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
            if (eventData.pointerId != _pointer) return;
            bool tap = Time.unscaledTime - _downTime < .3f && _travel < 24f * Mathf.Max(1f, Screen.height / 1080f);
            Release();
            if (tap) Tapped?.Invoke(eventData);
        }

        public void Release()
        {
            if (_base == null || (_pointer == int.MinValue && _knob.anchoredPosition == Vector2.zero)) return;
            _pointer = int.MinValue;
            TouchControls.Move = Vector2.zero;
            _knob.anchoredPosition = Vector2.zero;
            _base.anchoredPosition = Vector2.zero;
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
