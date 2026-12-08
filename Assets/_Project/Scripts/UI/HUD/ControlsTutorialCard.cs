using System;
using NightShiftJanitor.Core;
using NightShiftJanitor.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// The basic controls, shown once when a new game fades in after the intro, and again from
    /// Settings &gt; Controls. HUD look (Departure Mono, soft white, key caps), not the shift note.
    /// Closed with the button, Enter, Space or E.
    /// </summary>
    public sealed class ControlsTutorialCard : MonoBehaviour
    {
        private const int SortingOrder = 140;   // above the menu canvas (100), so it also opens from Settings
        private static readonly Color Scrim = new Color(0f, 0f, 0f, .93f);
        private static readonly Color CapFill = new Color32(242, 242, 238, 18);
        private static readonly Color CapEdge = new Color32(242, 242, 238, 200);
        private static readonly Color Rule = new Color32(242, 242, 238, 60);

        private static ControlsTutorialCard _open;
        private Action _onClosed;
        private bool _switchInput;
        private int _openedFrame;
        private CanvasGroup _group;
        private float _fade;

        public static bool IsOpen => _open != null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _open = null;

        /// <param name="switchInput">Switch to the UI controls while open and back to gameplay on close (in play);
        /// false when a menu already owns the input (Settings).</param>
        public static void Show(bool switchInput, Action onClosed = null)
        {
            if (_open != null) { _open._onClosed += onClosed; return; }
            var root = new GameObject("Controls Tutorial", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster), typeof(CanvasGroup));
            DontDestroyOnLoad(root);
            var card = root.AddComponent<ControlsTutorialCard>();
            card._onClosed = onClosed;
            card._switchInput = switchInput;
            card.Build();
            _open = card;
            if (switchInput) PlayerInputs.Instance?.SwitchUIActionMap();
        }

        private void Build()
        {
            _openedFrame = Time.frameCount;
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;
            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
            _group = GetComponent<CanvasGroup>();
            _group.alpha = 0f;

            Image scrim = NewImage("Scrim", transform, Scrim);
            Stretch(scrim.rectTransform);
            scrim.raycastTarget = true;   // nothing behind is clickable while the card is up

            var column = new GameObject("Column", typeof(RectTransform)).GetComponent<RectTransform>();
            column.SetParent(transform, false);
            column.anchorMin = column.anchorMax = column.pivot = new Vector2(.5f, .5f);
            column.sizeDelta = new Vector2(980f, 800f);

            TMP_Text title = NewText("Title", column, GameLocalization.Pair("HƯỚNG DẪN ĐIỀU KHIỂN", "CONTROLS"), 54f,
                TextAlignmentOptions.Left);
            Place(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(980f, 70f));
            Image rule = NewImage("Rule", column, Rule);
            Place(rule.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -84f), new Vector2(980f, 2f));

            var rows = MobilePlatform.IsMobile ? TouchRows() : new (string[] Keys, string Action)[]
            {
                (new[] { "W", "A", "S", "D" }, GameLocalization.Pair("Di chuyển", "Move")),
                (new[] { "SHIFT" }, GameLocalization.Pair("Chạy", "Run")),
                (new[] { "SPACE" }, GameLocalization.Pair("Nhảy", "Jump")),
                (new[] { "C" }, GameLocalization.Pair("Ngồi", "Crouch")),
                (new[] { "E" }, GameLocalization.Pair("Tương tác", "Interact")),
                (new[] { GameLocalization.Pair("CHUỘT TRÁI", "LEFT CLICK") }, GameLocalization.Pair("Bật / tắt đèn pin", "Flashlight on / off")),
                (new[] { "1", "–", "5" }, GameLocalization.Pair("Chọn đồ trên tay", "Pick the item in hand")),
                (new[] { "BACKSPACE" }, GameLocalization.Pair("Bỏ đồ xuống", "Drop the item")),
            };
            const float rowHeight = 62f;
            for (int i = 0; i < rows.Length; i++)
                AddRow(column, -116f - i * rowHeight, rows[i].Keys, rows[i].Action);

            TMP_Text note = NewText("Note", column, MobilePlatform.IsMobile
                ? GameLocalization.Pair("Xem lại hoặc đổi vị trí, kích thước nút trong Cài đặt > Điều khiển.",
                    "Review it, or move and resize the buttons, in Settings > Controls.")
                : GameLocalization.Pair("Xem lại bất cứ lúc nào trong Cài đặt > Điều khiển.",
                    "Open this again any time from Settings > Controls."), 22f, TextAlignmentOptions.Left);
            note.color = HudStyle.TextDim;
            Place(note.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, -116f - rows.Length * rowHeight - 6f),
                new Vector2(980f, 34f));

            var confirm = new GameObject("Confirm", typeof(RectTransform), typeof(Image), typeof(Button));
            confirm.transform.SetParent(column, false);
            var confirmRect = (RectTransform)confirm.transform;
            Place(confirmRect, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(0f, -10f), new Vector2(360f, 70f));
            var surface = confirm.GetComponent<Image>();
            surface.color = Color.white;
            var button = confirm.GetComponent<Button>();
            button.targetGraphic = surface;
            ColorBlock colors = button.colors;
            colors.normalColor = new Color(1f, 1f, 1f, 0f);
            colors.highlightedColor = colors.selectedColor = new Color32(139, 16, 18, 230);
            colors.pressedColor = new Color32(90, 8, 10, 255);
            colors.fadeDuration = 0f;
            button.colors = colors;
            button.onClick.AddListener(Close);
            TMP_Text label = NewText("Label", confirmRect, GameLocalization.Pair("ĐÃ HIỂU", "GOT IT"), 40f,
                TextAlignmentOptions.Center);
            Stretch(label.rectTransform);
            TMP_Text hint = NewText("Hint", column, GameLocalization.Pair("[ENTER] / [E]", "[ENTER] / [E]"), 20f,
                TextAlignmentOptions.Right);
            hint.color = HudStyle.TextDim;
            if (MobilePlatform.IsMobile) hint.text = string.Empty;
            Place(hint.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(0f, -54f), new Vector2(360f, 30f));
            EventSystem.current?.SetSelectedGameObject(confirm);
        }

        /// <summary>The touch HUD's buttons, named as they appear on screen.</summary>
        private static (string[] Keys, string Action)[] TouchRows() => new (string[] Keys, string Action)[]
        {
            (new[] { GameLocalization.Pair("JOYSTICK TRÁI", "LEFT STICK") }, GameLocalization.Pair("Di chuyển", "Move")),
            (new[] { GameLocalization.Pair("VUỐT PHẢI", "DRAG RIGHT") }, GameLocalization.Pair("Nhìn xung quanh", "Look around")),
            (new[] { GameLocalization.Pair("CHẠY", "RUN") }, GameLocalization.Pair("Bật / tắt chạy (tốn thể lực)", "Run on / off (uses stamina)")),
            (new[] { GameLocalization.Pair("NHẢY", "JUMP") }, GameLocalization.Pair("Nhảy", "Jump")),
            (new[] { GameLocalization.Pair("NGỒI", "CROUCH") }, GameLocalization.Pair("Ngồi / đứng dậy", "Crouch / stand up")),
            (new[] { GameLocalization.Pair("TƯƠNG TÁC", "INTERACT") }, GameLocalization.Pair("Tương tác (giữ để dọn dẹp)", "Interact (hold to clean)")),
            (new[] { GameLocalization.Pair("ĐÈN / DÙNG", "LIGHT / USE") }, GameLocalization.Pair("Bật / tắt đèn pin, dùng đồ", "Flashlight on / off, use item")),
            (new[] { GameLocalization.Pair("CHẠM Ô ĐỒ", "TAP A SLOT") }, GameLocalization.Pair("Chọn đồ trên tay", "Pick the item in hand")),
            (new[] { GameLocalization.Pair("BỎ", "DROP") }, GameLocalization.Pair("Bỏ đồ xuống", "Drop the item")),
        };

        private void AddRow(RectTransform column, float y, string[] keys, string action)
        {
            float x = 0f;
            foreach (string key in keys)
            {
                if (key == "–")
                {
                    TMP_Text dash = NewText("Dash", column, "–", 28f, TextAlignmentOptions.Center);
                    Place(dash.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(30f, 48f));
                    x += 38f;
                    continue;
                }
                float width = Mathf.Max(48f, 22f + key.Length * 17f);
                Image cap = NewImage("Key " + key, column, CapFill);
                Place(cap.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(width, 48f));
                // A thin outline as four edges: no sprite asset needed.
                AddEdge(cap.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 2f));
                AddEdge(cap.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 2f));
                AddEdge(cap.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(2f, 0f));
                AddEdge(cap.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(2f, 0f));
                TMP_Text glyph = NewText("Glyph", cap.rectTransform, key, 24f, TextAlignmentOptions.Center);
                Stretch(glyph.rectTransform);
                x += width + 8f;
            }
            TMP_Text text = NewText("Action", column, action, 30f, TextAlignmentOptions.Left);
            Place(text.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(330f, y), new Vector2(650f, 48f));
        }

        private static void AddEdge(RectTransform cap, Vector2 min, Vector2 max, Vector2 thickness)
        {
            Image edge = NewImage("Edge", cap, CapEdge);
            edge.rectTransform.anchorMin = min;
            edge.rectTransform.anchorMax = max;
            edge.rectTransform.pivot = new Vector2(.5f, .5f);
            edge.rectTransform.anchoredPosition = Vector2.zero;
            edge.rectTransform.sizeDelta = thickness;
        }

        private void Update()
        {
            _fade = Mathf.MoveTowards(_fade, 1f, Time.unscaledDeltaTime / .25f);
            _group.alpha = _fade;
            // The key that closed the previous screen must not close this one in the same frame.
            if (Time.frameCount <= _openedFrame + 1) return;
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame ||
                keyboard.spaceKey.wasPressedThisFrame || keyboard.eKey.wasPressedThisFrame))
                Close();
        }

        private void Close()
        {
            if (_open != this) return;
            _open = null;
            if (_switchInput) PlayerInputs.Instance?.SwitchPlayerActionMap();
            Action closed = _onClosed;
            _onClosed = null;
            Destroy(gameObject);
            closed?.Invoke();
        }

        private void OnDestroy()
        {
            if (_open == this) _open = null;
        }

        private static TMP_Text NewText(string name, Transform parent, string value, float size, TextAlignmentOptions alignment)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var text = go.GetComponent<TextMeshProUGUI>();
            TMP_FontAsset font = Resources.Load<TMP_FontAsset>("UI/Departure Mono Viet");
            if (font != null) text.font = font;
            text.text = value;
            text.fontSize = size;
            text.alignment = alignment;
            text.color = HudStyle.Text;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.raycastTarget = false;
            HudStyle.Outline(text, .12f);
            return text;
        }

        private static Image NewImage(string name, Transform parent, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void Place(RectTransform rect, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }
    }
}
