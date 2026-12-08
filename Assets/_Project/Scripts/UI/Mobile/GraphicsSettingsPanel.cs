using System;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Settings &gt; Display &gt; Graphics quality (mobile). The quality preset on top (Very low … Ultra = PC) fills
    /// in every setting below it; changing any single setting turns the preset into "Custom" (or back into a preset
    /// when the values match one). Edits are a draft until APPLY; CANCEL or back drops them.
    /// </summary>
    public sealed class GraphicsSettingsPanel : MonoBehaviour
    {
        private const int SortingOrder = 210;
        private const float RowHeight = 66f, PanelWidth = 1240f;
        private static readonly Color Dim = new Color32(242, 242, 238, 70);

        private static GraphicsSettingsPanel _open;
        public static bool IsOpen => _open != null;

        private int[] _draft;
        private int _preset;
        private Action _onClosed;
        private int _openedFrame;
        private Row _presetRow;
        private readonly List<Row> _rows = new List<Row>();

        private sealed class Row
        {
            public TMP_Text Value, Previous, Next;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _open = null;

        public static void Open(Action onClosed = null)
        {
            if (_open != null) return;
            var root = new GameObject("Graphics Settings", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            DontDestroyOnLoad(root);
            var panel = root.AddComponent<GraphicsSettingsPanel>();
            panel._onClosed = onClosed;
            panel.Build();
            _open = panel;
        }

        private void Build()
        {
            _openedFrame = Time.frameCount;
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;
            MobileTouchHud.ConfigureScaler(GetComponent<CanvasScaler>());
            _draft = GameGraphics.Snapshot();
            _preset = GameGraphics.Preset;

            var scrim = NewImage("Scrim", transform, new Color(0f, 0f, 0f, .86f));
            MobileTouchHud.Stretch(scrim.rectTransform);
            scrim.raycastTarget = true;

            var area = MobileTouchHud.NewRect("Safe Area", transform);
            MobileTouchHud.FitSafeArea(area, Screen.safeArea);
            int rows = GameGraphics.Options.Length;
            float height = 150f + (rows + 1) * RowHeight + 40f + 150f;
            var panel = NewImage("Panel", area, new Color(.03f, .03f, .03f, .94f));
            RectTransform rect = panel.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = new Vector2(PanelWidth, height);
            panel.raycastTarget = true;

            float y = -50f;
            TMP_Text title = Text(rect, MobileTouchHud.L("ĐỒ HỌA", "GRAPHICS"), 44f, new Vector2(0f, y), TextAlignmentOptions.Center, PanelWidth);
            // Hidden: hold the title for 2 s to open the rendering diagnostics (device troubleshooting).
            title.raycastTarget = true;
            title.gameObject.AddComponent<HoldToOpen>().OnHeld = GraphicsDiagnosticsPanel.Open;
            y -= 70f;
            Rule(rect, y);
            y -= 50f;
            _presetRow = AddRow(rect, y, MobileTouchHud.L("MỨC ĐỒ HỌA", "QUALITY PRESET"), true, StepPreset);
            y -= RowHeight + 6f;
            Rule(rect, y + 22f);
            for (int i = 0; i < rows; i++)
            {
                int index = i;
                GameGraphics.OptionInfo option = GameGraphics.Options[i];
                _rows.Add(AddRow(rect, y - 12f, MobileTouchHud.L(option.Vi, option.En), false, step => StepOption(index, step)));
                y -= RowHeight;
            }

            TMP_Text note = Text(rect, MobileTouchHud.L(
                    "Đổi một mục bất kỳ sẽ chuyển mức đồ họa sang Tùy chỉnh.",
                    "Changing any setting switches the preset to Custom."),
                20f, new Vector2(0f, y - 24f), TextAlignmentOptions.Center, PanelWidth - 80f);
            note.color = HudStyle.TextDim;

            float buttons = -height + 60f;
            Button(rect, MobileTouchHud.L("MẶC ĐỊNH", "DEFAULTS"), new Vector2(-380f, buttons), 300f, () => SetPreset(GameGraphics.DefaultPreset));
            Button(rect, MobileTouchHud.L("HỦY", "CANCEL"), new Vector2(0f, buttons), 300f, Close);
            Button(rect, MobileTouchHud.L("ÁP DỤNG", "APPLY"), new Vector2(380f, buttons), 300f, Apply, true);
            Refresh();
        }

        private void Update()
        {
            if (Time.frameCount > _openedFrame + 1 && Keyboard.current?.escapeKey.wasPressedThisFrame == true) Close();
        }

        // ---- Editing ----------------------------------------------------------------------------------------

        /// <summary>Custom sits after Ultra: from Custom, "&lt;" goes back to Ultra.</summary>
        private void StepPreset(int step)
        {
            int next = _preset == GameGraphics.Custom ? (step < 0 ? GameGraphics.Ultra : GameGraphics.Custom) : _preset + step;
            if (next < GameGraphics.VeryLow || next > GameGraphics.Ultra) return;
            SetPreset(next);
        }

        private void SetPreset(int preset)
        {
            _preset = preset;
            _draft = GameGraphics.PresetValues(preset);
            Refresh();
        }

        private void StepOption(int index, int step)
        {
            int count = GameGraphics.Options[index].Choices.Length;
            int next = _draft[index] + step;
            if (next < 0 || next >= count) return;
            _draft[index] = next;
            _preset = GameGraphics.MatchPreset(_draft);   // any change away from a preset reads "Custom"
            Refresh();
        }

        private void Refresh()
        {
            bool custom = _preset == GameGraphics.Custom;
            SetRow(_presetRow, GameGraphics.PresetName(_preset), custom || _preset > GameGraphics.VeryLow,
                !custom && _preset < GameGraphics.Ultra);
            for (int i = 0; i < _rows.Count; i++)
            {
                GameGraphics.Choice choice = GameGraphics.Options[i].Choices[_draft[i]];
                SetRow(_rows[i], MobileTouchHud.L(choice.Vi, choice.En), _draft[i] > 0,
                    _draft[i] < GameGraphics.Options[i].Choices.Length - 1);
            }
        }

        private static void SetRow(Row row, string value, bool canGoBack, bool canGoOn)
        {
            row.Value.text = value.ToUpperInvariant();
            row.Previous.color = canGoBack ? MobileTouchHud.RingActive : Dim;
            row.Next.color = canGoOn ? MobileTouchHud.RingActive : Dim;
        }

        private void Apply()
        {
            GameGraphics.Save(_draft);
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

        // ---- Widgets ----------------------------------------------------------------------------------------

        private Row AddRow(RectTransform panel, float y, string label, bool emphasis, Action<int> step)
        {
            if (emphasis)
            {
                var band = NewImage("Preset Band", panel, new Color32(139, 16, 18, 70));
                RectTransform rect = band.rectTransform;
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 1f);
                rect.anchoredPosition = new Vector2(0f, y + RowHeight * .5f - 4f);
                rect.sizeDelta = new Vector2(PanelWidth - 60f, RowHeight - 6f);
            }
            Text(panel, label, emphasis ? 32f : 28f, new Vector2(-PanelWidth * .5f + 60f, y), TextAlignmentOptions.Left, 640f);
            var row = new Row
            {
                Previous = Arrow(panel, "<", new Vector2(PanelWidth * .5f - 470f, y), () => step(-1)),
                Value = Text(panel, string.Empty, emphasis ? 30f : 28f, new Vector2(PanelWidth * .5f - 290f, y),
                    TextAlignmentOptions.Center, 300f),
                Next = Arrow(panel, ">", new Vector2(PanelWidth * .5f - 110f, y), () => step(1)),
            };
            return row;
        }

        private static void Rule(RectTransform panel, float y)
        {
            var rule = NewImage("Rule", panel, new Color32(242, 242, 238, 60));
            RectTransform rect = rule.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, y);
            rect.sizeDelta = new Vector2(PanelWidth - 80f, 2f);
        }

        private static TMP_Text Arrow(RectTransform panel, string glyph, Vector2 position, Action onClick)
        {
            // A wide, finger-sized hit area around a small arrow.
            var hit = NewImage("Arrow " + glyph, panel, new Color32(242, 242, 238, 16));
            hit.raycastTarget = true;
            RectTransform rect = hit.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1f);
            rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(96f, RowHeight - 10f);
            var button = hit.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = hit;
            ColorBlock colors = button.colors;
            colors.pressedColor = new Color32(139, 16, 18, 255);
            colors.fadeDuration = 0f;
            button.colors = colors;
            button.onClick.AddListener(() => onClick());
            return MobileTouchHud.NewLabel(rect, glyph, 34f);   // dimmed by SetRow at the ends of the range
        }

        private static Image NewImage(string name, Transform parent, Color color)
        {
            var rect = MobileTouchHud.NewRect(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static TMP_Text Text(RectTransform parent, string value, float size, Vector2 position,
            TextAlignmentOptions alignment, float width)
        {
            TMP_Text text = MobileTouchHud.NewLabel(parent, value, size);
            RectTransform rect = text.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1f);
            rect.pivot = new Vector2(alignment == TextAlignmentOptions.Left ? 0f : .5f, .5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(width, 48f);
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
            rect.sizeDelta = new Vector2(width, 62f);
            var button = image.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = image;
            ColorBlock colors = button.colors;
            colors.pressedColor = new Color32(90, 8, 10, 255);
            colors.fadeDuration = 0f;
            button.colors = colors;
            button.onClick.AddListener(() => onClick());
            MobileTouchHud.NewLabel(rect, label, 28f);
        }
    }
}
