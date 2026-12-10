using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Shared pieces for the horror menus: the in-game shift note (same sprite and paper material as the
    /// shift notebook) with handwritten rows on its ruled lines, and a red ▶ cursor for menu buttons.
    /// </summary>
    public static class HorrorScreens
    {
        public static readonly Color Ink = new Color32(34, 28, 17, 255);
        public static readonly Color InkDim = new Color32(34, 28, 17, 165);
        public static readonly Color MenuDim = new Color32(242, 242, 238, 205);
        public static readonly Color MenuOff = new Color32(242, 242, 238, 80);
        public const string InkStrikeHex = "#9C1F16";

        // shift_note.png is 512 x 768: first ruled line at y=176, then every 44 px; the margin line sits at x=48.
        private const float NoteWidth = 512f, NoteHeight = 768f, FirstRule = 176f, RulePitch = 44f, MarginX = 48f;

        public readonly struct NoteRow
        {
            public readonly string Left, Right;
            public readonly bool Done, Large;
            public NoteRow(string left, string right, bool done = false, bool large = false)
            { Left = left; Right = right; Done = done; Large = large; }
            public static NoteRow Gap => new NoteRow(null, null);
        }

        /// <summary>Creates (or reuses) a shift-note page under <paramref name="parent"/>.</summary>
        public static RectTransform Note(Transform parent, string name, float width)
        {
            Transform existing = parent.Find(name);
            GameObject go = existing != null ? existing.gameObject : new GameObject(name, typeof(RectTransform), typeof(Image));
            if (existing == null) go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = HudStyle.Sprite("shift_note");
            Material paper = Resources.Load<Material>("UI/Shift Note Paper");
            if (paper != null) image.material = paper;
            image.raycastTarget = false;
            // Parents such as the end-of-day root use layout groups; the note keeps its own size and place.
            if (!go.TryGetComponent(out LayoutElement layout)) layout = go.AddComponent<LayoutElement>();
            layout.ignoreLayout = true;
            var rect = (RectTransform)go.transform;
            rect.sizeDelta = new Vector2(width, width * NoteHeight / NoteWidth);
            return rect;
        }

        /// <summary>A full-screen menu asks for the gameplay HUD to be hidden; see <see cref="HudVisibility"/>.</summary>
        public static void HideGameplayHud(object owner) => HudVisibility.Hide(owner);

        public static void RestoreGameplayHud(object owner) => HudVisibility.Show(owner);

        /// <summary>Writes a title and rows onto the note, each row sitting on one ruled line.</summary>
        public static void FillNote(RectTransform note, string title, IList<NoteRow> rows, float titleSize, float rowSize,
            float rightPadding = 26f)
        {
            float k = note.rect.width > 0f ? note.rect.width / NoteWidth : note.sizeDelta.x / NoteWidth;
            for (int i = note.childCount - 1; i >= 0; i--)
            {
                Transform child = note.GetChild(i);
                if (child.name.StartsWith("NoteText")) Object.Destroy(child.gameObject);
            }

            // Title sits in the blank head of the page, above the first ruled line.
            NoteText(note, "NoteText_Title", title, titleSize, TextAlignmentOptions.Bottom,
                new Vector2(0f, -40f * k), new Vector2(note.sizeDelta.x, 66f * k), Ink);

            for (int i = 0; i < rows.Count; i++)
            {
                NoteRow row = rows[i];
                if (row.Left == null && row.Right == null) continue;
                // Row i writes on ruled line i; text bottoms rest a hair above the line.
                float baseline = (FirstRule + RulePitch * i - 5f) * k;
                float size = row.Large ? rowSize * 1.25f : rowSize;
                float height = RulePitch * k;
                float leftX = (MarginX + 12f) * k;
                float width = note.sizeDelta.x - leftX - rightPadding * k;
                string left = row.Done ? $"<s color={InkStrikeHex}>{row.Left}</s>" : row.Left;
                float leftWidth = string.IsNullOrEmpty(row.Right) ? width : width - 110f * k;
                TMP_Text l = NoteText(note, "NoteText_L" + i, left, size, TextAlignmentOptions.BottomLeft,
                    new Vector2(leftX, -baseline + height), new Vector2(leftWidth, height), row.Done ? InkDim : Ink);
                // Long task names shrink to fit their line instead of running into the count; one still too long
                // at the smallest size (English "Pick up 7 pieces of trash and put them in the trash bin") takes two
                // small lines inside its ruled row rather than spilling over the count.
                l.enableAutoSizing = true;
                l.fontSizeMax = size;
                l.fontSizeMin = size * 0.55f;
                l.textWrappingMode = TextWrappingModes.Normal;
                l.overflowMode = TextOverflowModes.Ellipsis;
                l.lineSpacing = -12f;
                l.rectTransform.pivot = new Vector2(0f, 1f);
                l.rectTransform.anchoredPosition = new Vector2(leftX, -baseline + height);
                if (!string.IsNullOrEmpty(row.Right))
                {
                    TMP_Text r = NoteText(note, "NoteText_R" + i, row.Right, size, TextAlignmentOptions.BottomRight,
                        Vector2.zero, new Vector2(width, height), row.Done ? InkDim : Ink);
                    r.rectTransform.pivot = new Vector2(0f, 1f);
                    r.rectTransform.anchoredPosition = new Vector2(leftX, -baseline + height);
                }
            }
        }

        private static TMP_Text NoteText(RectTransform note, string name, string text, float size,
            TextAlignmentOptions align, Vector2 position, Vector2 box, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(note, false);
            var t = go.GetComponent<TextMeshProUGUI>();
            TMP_FontAsset font = Resources.Load<TMP_FontAsset>("UI/Departure Mono Viet");
            if (font != null) t.font = font;
            Material ink = Resources.Load<Material>("UI/Shift Note Ink");
            if (ink != null) t.fontSharedMaterial = ink;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            var rect = t.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = position;
            rect.sizeDelta = box;
            return t;
        }

        /// <summary>A sprite child, created once and reused.</summary>
        public static Image Sprite(Transform parent, string name, string sprite)
        {
            Transform existing = parent.Find(name);
            GameObject go = existing != null ? existing.gameObject : new GameObject(name, typeof(RectTransform), typeof(Image));
            if (existing == null) go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = HudStyle.Sprite(sprite);
            image.preserveAspect = true;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>A legacy UI Text child (menus use UnityEngine.UI.Text), created once and reused.</summary>
        public static Text Label(Transform parent, string name, Font font, int size, Color color, TextAnchor anchor)
        {
            Transform existing = parent.Find(name);
            GameObject go = existing != null ? existing.gameObject : new GameObject(name, typeof(RectTransform), typeof(Text));
            if (existing == null) go.transform.SetParent(parent, false);
            var text = go.GetComponent<Text>();
            if (font != null) text.font = font;
            text.fontSize = size;
            text.color = color;
            text.alignment = anchor;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.raycastTarget = false;
            return text;
        }

        private static Sprite _leftScrim;

        /// <summary>
        /// Black on the left fading to clear on the right (from 60 % of the image's width), the backdrop of the shop and
        /// hand-sigil screens: the text column reads while the game stays in view on the right.
        /// </summary>
        public static Sprite LeftScrim()
        {
            if (_leftScrim != null) return _leftScrim;
            const int width = 128;
            var texture = new Texture2D(width, 1, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave
            };
            for (int x = 0; x < width; x++)
            {
                float t = x / (width - 1f);
                float alpha = Mathf.Lerp(0.92f, 0f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.6f, 1f, t)));
                texture.SetPixel(x, 0, new Color(1f, 1f, 1f, alpha));
            }
            texture.Apply();
            _leftScrim = UnityEngine.Sprite.Create(texture, new Rect(0, 0, width, 1), new Vector2(0.5f, 0.5f));
            _leftScrim.hideFlags = HideFlags.DontSave;
            return _leftScrim;
        }

        public static void Place(RectTransform rect, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }
    }

    /// <summary>
    /// Hides the gameplay HUD (HUD + TimerUI canvases) while any full-screen menu asks for it, through a
    /// CanvasGroup alpha. Canvas.enabled is left alone because the settings screen and the day bootstrapper
    /// save and restore it themselves; sharing it made their restores overwrite each other and the HUD stayed off.
    /// </summary>
    public static class HudVisibility
    {
        private static readonly HashSet<object> Owners = new HashSet<object>();
        private static readonly HashSet<object> ClockOwners = new HashSet<object>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetOwners()
        {
            Owners.Clear();
            ClockOwners.Clear();
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
        }

        // A reload (e.g. "return to menu" while paused) starts with a visible HUD and no stale requests.
        private static void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            if (mode == UnityEngine.SceneManagement.LoadSceneMode.Single) { Owners.Clear(); ClockOwners.Clear(); }
        }

        public static bool IsHidden => Owners.Count > 0;
        public static bool IsClockHidden => IsHidden || ClockOwners.Count > 0;
        public static void HideClock(object owner) { if (owner != null && ClockOwners.Add(owner)) Apply(); }
        public static void ShowClock(object owner) { if (owner != null && ClockOwners.Remove(owner)) Apply(); }

        public static void Hide(object owner)
        {
            if (owner != null && Owners.Add(owner)) Apply();
        }

        public static void Show(object owner)
        {
            if (owner != null && Owners.Remove(owner)) Apply();
        }

        private static void Apply()
        {
            Canvas[] canvases = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (string name in new[] { "HUD", "TimerUI" })
            {
                bool visible = !IsHidden && (name != "TimerUI" || ClockOwners.Count == 0);
                Canvas hud = System.Array.Find(canvases, c => c != null && c.name == name);
                if (hud == null) continue;
                if (!hud.TryGetComponent(out CanvasGroup group)) group = hud.gameObject.AddComponent<CanvasGroup>();
                group.alpha = visible ? 1f : 0f;
                group.blocksRaycasts = visible;
            }
        }
    }

    /// <summary>
    /// The one menu button look (pause, main menu, settings, load, shop): no filled bar or underline, a red ▶ just
    /// left of the text on the focused or selected item, bright text when focused and dim text otherwise.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HorrorMenuCursor : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private Selectable _selectable;
        private Graphic _label;
        private Image _arrow;
        private bool _hovered;
        private bool _selected;
        private Color _onColor = HudStyle.Text, _offColor = HorrorScreens.MenuDim;

        public static HorrorMenuCursor Attach(Button button, float arrowSize = 30f)
        {
            if (button == null) return null;
            if (!button.TryGetComponent(out HorrorMenuCursor cursor)) cursor = button.gameObject.AddComponent<HorrorMenuCursor>();
            cursor._selectable = button;
            cursor._label = button.GetComponentInChildren<Text>(true);
            if (cursor._label == null) cursor._label = button.GetComponentInChildren<TMP_Text>(true);
            // No tinted bar behind the label: the arrow and the text brightness show focus.
            button.transition = Selectable.Transition.None;
            if (button.TryGetComponent(out Image hitArea))
            {
                hitArea.enabled = true;
                hitArea.color = Color.clear;
                hitArea.raycastTarget = true;
            }
            Image surface = button.transform.Find("Surface")?.GetComponent<Image>();
            if (surface != null) surface.enabled = false;
            if (button.targetGraphic is Image tint && tint != hitArea) tint.enabled = false;
            if (cursor._label == null) return cursor;

            Transform stale = button.transform.Find("HorrorCursor");
            if (stale != null) Destroy(stale.gameObject);
            cursor._arrow = HorrorScreens.Sprite(cursor._label.transform, "HorrorCursor", "cursor_arrow");
            HorrorScreens.Place(cursor._arrow.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-10f, 0f), new Vector2(arrowSize, arrowSize));
            return cursor;
        }

        public void SetColors(Color on, Color off) { _onColor = on; _offColor = off; }

        /// <summary>Keeps the item marked (e.g. the open settings category) even without hover or focus.</summary>
        public void SetSelected(bool selected) => _selected = selected;

        private void LateUpdate()
        {
            if (_selectable == null || _label == null) return;
            bool interactable = _selectable.IsInteractable();
            bool focused = interactable && (_selected || _hovered ||
                (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == gameObject));
            _label.color = !interactable ? HorrorScreens.MenuOff : focused ? _onColor : _offColor;
            if (_arrow == null) return;
            _arrow.enabled = focused;
            if (focused) _arrow.rectTransform.anchoredPosition = new Vector2(TextLeft() - 10f, 0f);
        }

        /// <summary>Left edge of the rendered text inside the label rect, for any horizontal alignment.</summary>
        private float TextLeft()
        {
            float width = _label.rectTransform.rect.width;
            float text = Mathf.Min(((ILayoutElement)_label).preferredWidth, width);
            float align = _label switch
            {
                Text legacy => (int)legacy.alignment % 3 * 0.5f,
                TMP_Text tmp => tmp.horizontalAlignment == HorizontalAlignmentOptions.Right ? 1f
                    : tmp.horizontalAlignment == HorizontalAlignmentOptions.Center ? 0.5f : 0f,
                _ => 0f
            };
            return (width - text) * align;
        }

        private void OnDisable() => _hovered = false;
        public void OnPointerEnter(PointerEventData eventData) => _hovered = true;
        public void OnPointerExit(PointerEventData eventData) => _hovered = false;
    }
}
