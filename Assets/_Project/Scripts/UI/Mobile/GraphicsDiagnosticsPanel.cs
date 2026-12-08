using System;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Rendering;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Hidden rendering diagnostics for the device build (hold the GRAPHICS title for 2 s): switch each full-screen
    /// pass, URP post-processing and Stop-NaN on or off live, to find which one causes an artefact on a given GPU.
    /// Nothing here is saved; the game restores the normal settings on the next launch. Shows the graphics API too.
    /// </summary>
    public sealed class GraphicsDiagnosticsPanel : MonoBehaviour
    {
        private static GraphicsDiagnosticsPanel _open;
        private readonly List<(TMP_Text value, Func<bool?> read)> _rows = new List<(TMP_Text, Func<bool?>)>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _open = null;

        public static void Open()
        {
            if (_open != null) return;
            var root = new GameObject("Graphics Diagnostics", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster), typeof(UnwarpedScreenOverlay));
            DontDestroyOnLoad(root);
            _open = root.AddComponent<GraphicsDiagnosticsPanel>();
            _open.Build();
        }

        private void Build()
        {
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 230;
            MobileTouchHud.ConfigureScaler(GetComponent<CanvasScaler>());

            var panel = MobileTouchHud.NewRect("Panel", transform);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0f, .5f);
            panel.anchoredPosition = new Vector2(40f, 0f);
            panel.sizeDelta = new Vector2(760f, 860f);
            var background = panel.gameObject.AddComponent<Image>();
            background.color = new Color(0f, 0f, 0f, .9f);

            float y = -40f;
            Label(panel, "CHẨN ĐOÁN ĐỒ HỌA  ·  " + SystemInfo.graphicsDeviceType + "  ·  " + SystemInfo.graphicsDeviceName, 22f, y);
            y -= 60f;
            foreach (string feature in MobileGraphics.DiagnosticFeatures)
            {
                string name = feature;
                AddRow(panel, ref y, name, () => MobileGraphics.FeatureActive(name),
                    () => MobileGraphics.SetFeatureActive(name, MobileGraphics.FeatureActive(name) != true));
            }
            AddRow(panel, ref y, "URP post-processing (bloom, tonemap)", () => MobileGraphics.DiagnosticPostProcessing,
                () => MobileGraphics.SetPostProcessing(!MobileGraphics.DiagnosticPostProcessing));
            AddRow(panel, ref y, "Stop NaN", () => MobileGraphics.DiagnosticStopNaN,
                () => MobileGraphics.SetStopNaN(!MobileGraphics.DiagnosticStopNaN));
            y -= 20f;
            Label(panel, "Chạm một dòng để bật/tắt. Không lưu lại.", 20f, y).color = HudStyle.TextDim;
            Button(panel, "ĐÓNG", new Vector2(380f, -800f), Close);
            Refresh();
        }

        private void AddRow(RectTransform panel, ref float y, string name, Func<bool?> read, Action toggle)
        {
            var row = MobileTouchHud.NewRect(name, panel);
            row.anchorMin = row.anchorMax = new Vector2(0f, 1f);
            row.pivot = new Vector2(0f, .5f);
            row.anchoredPosition = new Vector2(30f, y);
            row.sizeDelta = new Vector2(700f, 62f);
            var hit = row.gameObject.AddComponent<Image>();
            hit.color = new Color32(242, 242, 238, 18);
            var button = row.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = hit;
            button.onClick.AddListener(() => { toggle(); Refresh(); });
            TMP_Text label = MobileTouchHud.NewLabel(row, name, 24f);
            label.alignment = TextAlignmentOptions.Left;
            label.rectTransform.offsetMin = new Vector2(16f, 0f);
            TMP_Text value = MobileTouchHud.NewLabel(row, string.Empty, 24f);
            value.alignment = TextAlignmentOptions.Right;
            value.rectTransform.offsetMax = new Vector2(-16f, 0f);
            _rows.Add((value, read));
            y -= 70f;
        }

        private void Refresh()
        {
            foreach (var (value, read) in _rows)
            {
                bool? state = read();
                value.text = state == null ? "—" : state.Value ? "BẬT" : "TẮT";
                value.color = state == false ? HudStyle.BloodLine : HudStyle.Text;
            }
        }

        private static TMP_Text Label(RectTransform panel, string text, float size, float y)
        {
            TMP_Text label = MobileTouchHud.NewLabel(panel, text, size);
            RectTransform rect = label.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, .5f);
            rect.anchoredPosition = new Vector2(30f, y);
            rect.sizeDelta = new Vector2(700f, 40f);
            label.alignment = TextAlignmentOptions.Left;
            label.textWrappingMode = TextWrappingModes.Normal;
            return label;
        }

        private static void Button(RectTransform panel, string text, Vector2 position, Action onClick)
        {
            var rect = MobileTouchHud.NewRect(text, panel);
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(260f, 60f);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = new Color32(139, 16, 18, 235);
            var button = rect.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => onClick());
            MobileTouchHud.NewLabel(rect, text, 26f);
        }

        private void Update()
        {
            if (Keyboard.current?.escapeKey.wasPressedThisFrame == true) Close();
        }

        private void Close()
        {
            if (_open == this) _open = null;
            Destroy(gameObject);
        }
    }

    /// <summary>Calls <see cref="OnHeld"/> once a finger has stayed on this graphic for <see cref="Seconds"/>.</summary>
    internal sealed class HoldToOpen : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        public float Seconds = 2f;
        public Action OnHeld;
        private float _downAt = -1f;

        public void OnPointerDown(PointerEventData eventData) => _downAt = Time.unscaledTime;
        public void OnPointerUp(PointerEventData eventData) => _downAt = -1f;
        public void OnPointerExit(PointerEventData eventData) => _downAt = -1f;

        private void Update()
        {
            if (_downAt < 0f || Time.unscaledTime - _downAt < Seconds) return;
            _downAt = -1f;
            OnHeld?.Invoke();
        }
    }
}
