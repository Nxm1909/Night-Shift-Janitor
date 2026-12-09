using NightShiftJanitor.Core;
using NightShiftJanitor.Rendering;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Settings &gt; Display &gt; Show FPS (mobile): the frame rate averaged over half a second, the frame time and
    /// the current dynamic render scale, small at the top centre in the HUD font. Red below 30 FPS.
    /// Stays visible over menus so the frame rate can be read anywhere.
    /// </summary>
    public sealed class FpsOverlay : MonoBehaviour
    {
        private const float SampleSeconds = .5f;
        private static FpsOverlay _instance;
        private TMP_Text _label;
        private CanvasGroup _group;
        private int _frames;
        private float _elapsed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (!MobilePlatform.IsMobile || _instance != null) return;
            var root = new GameObject("FPS Overlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                typeof(CanvasGroup), typeof(UnwarpedScreenOverlay));
            DontDestroyOnLoad(root);
            _instance = root.AddComponent<FpsOverlay>();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _instance = null;

        private void Awake()
        {
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 170;
            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            _group = GetComponent<CanvasGroup>();
            _group.blocksRaycasts = false;
            _group.interactable = false;

            var go = new GameObject("FPS", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(transform, false);
            var rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, -10f);
            rect.sizeDelta = new Vector2(520f, 34f);
            _label = go.GetComponent<TextMeshProUGUI>();
            if (MobileTouchHud.Font != null) _label.font = MobileTouchHud.Font;
            _label.fontSize = 24f;
            _label.alignment = TextAlignmentOptions.Center;
            _label.color = HudStyle.Text;
            _label.textWrappingMode = TextWrappingModes.NoWrap;
            _label.raycastTarget = false;
            HudStyle.Outline(_label, .16f);
            _label.text = string.Empty;
        }

        /// <summary>Which graphics API the device runs (GLES / VK), to tell driver issues apart.</summary>
        private static string ApiName => SystemInfo.graphicsDeviceType switch
        {
            UnityEngine.Rendering.GraphicsDeviceType.Vulkan => "VK",
            UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3 => "GLES",
            _ => SystemInfo.graphicsDeviceType.ToString(),
        };

        private void Update()
        {
            bool show = GameSettings.ShowFps;
            if (!Mathf.Approximately(_group.alpha, show ? 1f : 0f)) _group.alpha = show ? 1f : 0f;
            if (!show) { _frames = 0; _elapsed = 0f; return; }

            _frames++;
            _elapsed += Time.unscaledDeltaTime;
            if (_elapsed < SampleSeconds) return;
            float fps = _frames / _elapsed;
            float ms = 1000f * _elapsed / _frames;
            _frames = 0;
            _elapsed = 0f;
            _label.color = fps < 29.5f ? HudStyle.BloodLine : HudStyle.Text;
            _label.text = $"{fps:0} FPS  {ms:0.0}ms  {MobileGraphics.RenderScale:0.00}x  {ApiName}";
        }
    }
}
