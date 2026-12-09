using UnityEngine;

namespace NightShiftJanitor.Core
{
    /// <summary>
    /// Player preferences from Settings that gameplay code reads (window mode, V-Sync, frame cap, inverted mouse,
    /// camera bob, dialogue text speed). Stored in PlayerPrefs and applied at start-up; the menu edits drafts and
    /// calls the setters on Apply.
    /// </summary>
    public static class GameSettings
    {
        public const string WindowModeKey = "NSJ.Settings.WindowMode";
        public const string VSyncKey = "NSJ.Settings.VSync";
        public const string FrameCapKey = "NSJ.Settings.FrameCap";
        public const string InvertYKey = "NSJ.Settings.InvertY";
        public const string CameraBobKey = "NSJ.Settings.CameraBob";
        public const string TextSpeedKey = "NSJ.Settings.TextSpeed";
        public const string ShowFpsKey = "NSJ.Settings.ShowFps";

        /// <summary>Full screen, borderless window, window.</summary>
        public static readonly FullScreenMode[] WindowModes =
            { FullScreenMode.ExclusiveFullScreen, FullScreenMode.FullScreenWindow, FullScreenMode.Windowed };
        /// <summary>Frame caps offered; 0 means no cap. Ignored while V-Sync is on.</summary>
        public static int[] FrameCaps => MobilePlatform.IsMobile ? MobileFrameCaps : PcFrameCaps;
        private static readonly int[] PcFrameCaps = { 30, 60, 120, 144, 0 };
        /// <summary>Phones pace by the frame rate target (V-Sync is always on there); 60 by default. 0 = unlimited:
        /// as fast as the panel refreshes (up to 144 Hz on the Xiaomi 15T).</summary>
        private static readonly int[] MobileFrameCaps = { 30, 60, 90, 120, 0 };

        /// <summary>The highest refresh rate the display offers (the "unlimited" target on mobile).</summary>
        public static int DisplayMaxRefreshRate
        {
            get
            {
                double best = Screen.currentResolution.refreshRateRatio.value;
                foreach (Resolution resolution in Screen.resolutions)
                    best = System.Math.Max(best, resolution.refreshRateRatio.value);
                return Mathf.Clamp(Mathf.RoundToInt((float)best), 60, 240);
            }
        }

        /// <summary>Frame-rate counter in a corner of the screen (mobile Settings &gt; Display).</summary>
        public static bool ShowFps { get; private set; }
        public const bool DefaultShowFps = false;
        /// <summary>Raised after display settings change (mobile graphics re-applies its tier).</summary>
        public static event System.Action DisplayChanged;
        public const int DefaultWindowMode = 1, DefaultFrameCap = 1, DefaultTextSpeed = 1;
        public const bool DefaultVSync = true, DefaultInvertY = false, DefaultCameraBob = true;

        public static int WindowMode { get; private set; } = DefaultWindowMode;
        public static bool VSync { get; private set; } = DefaultVSync;
        public static int FrameCap { get; private set; } = DefaultFrameCap;
        public static bool InvertY { get; private set; } = DefaultInvertY;
        public static bool CameraBob { get; private set; } = DefaultCameraBob;
        /// <summary>0 slow, 1 normal, 2 fast.</summary>
        public static int TextSpeed { get; private set; } = DefaultTextSpeed;
        public static float TextSpeedMultiplier => TextSpeed switch { 0 => .7f, 2 => 1.6f, _ => 1f };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Load()
        {
            WindowMode = Mathf.Clamp(PlayerPrefs.GetInt(WindowModeKey, DefaultWindowMode), 0, WindowModes.Length - 1);
            VSync = PlayerPrefs.GetInt(VSyncKey, DefaultVSync ? 1 : 0) != 0;
            FrameCap = Mathf.Clamp(PlayerPrefs.GetInt(FrameCapKey, DefaultFrameCap), 0, FrameCaps.Length - 1);
            InvertY = PlayerPrefs.GetInt(InvertYKey, DefaultInvertY ? 1 : 0) != 0;
            CameraBob = PlayerPrefs.GetInt(CameraBobKey, DefaultCameraBob ? 1 : 0) != 0;
            TextSpeed = Mathf.Clamp(PlayerPrefs.GetInt(TextSpeedKey, DefaultTextSpeed), 0, 2);
            ShowFps = PlayerPrefs.GetInt(ShowFpsKey, DefaultShowFps ? 1 : 0) != 0;
            ApplyDisplay();
        }

        public static void SetShowFps(bool show)
        {
            ShowFps = show;
            PlayerPrefs.SetInt(ShowFpsKey, show ? 1 : 0);
        }

        public static void SetDisplay(int windowMode, bool vSync, int frameCap)
        {
            WindowMode = Mathf.Clamp(windowMode, 0, WindowModes.Length - 1);
            VSync = vSync;
            FrameCap = Mathf.Clamp(frameCap, 0, FrameCaps.Length - 1);
            PlayerPrefs.SetInt(WindowModeKey, WindowMode);
            PlayerPrefs.SetInt(VSyncKey, VSync ? 1 : 0);
            PlayerPrefs.SetInt(FrameCapKey, FrameCap);
            ApplyDisplay();
        }

        public static void SetGameplay(bool invertY, bool cameraBob, int textSpeed)
        {
            InvertY = invertY;
            CameraBob = cameraBob;
            TextSpeed = Mathf.Clamp(textSpeed, 0, 2);
            PlayerPrefs.SetInt(InvertYKey, InvertY ? 1 : 0);
            PlayerPrefs.SetInt(CameraBobKey, CameraBob ? 1 : 0);
            PlayerPrefs.SetInt(TextSpeedKey, TextSpeed);
        }

        /// <summary>The frame rate the player picked on mobile; "unlimited" asks for the panel's top refresh rate,
        /// since Android never renders faster than the display.</summary>
        public static int MobileFrameTarget
        {
            get
            {
                int cap = FrameCaps[Mathf.Clamp(FrameCap, 0, FrameCaps.Length - 1)];
                return cap > 0 ? cap : DisplayMaxRefreshRate;
            }
        }

        private static void ApplyDisplay()
        {
            if (MobilePlatform.IsMobile)
            {
                // Mobile ignores vSyncCount and always presents on the display refresh; the target sets the pace.
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = MobileFrameTarget;
                DisplayChanged?.Invoke();
                return;
            }
            QualitySettings.vSyncCount = VSync ? 1 : 0;
            int cap = FrameCaps[FrameCap];
            Application.targetFrameRate = VSync || cap <= 0 ? -1 : cap;
#if !UNITY_EDITOR
            // The Editor's Game View has no window mode of its own.
            if (Screen.fullScreenMode != WindowModes[WindowMode]) Screen.fullScreenMode = WindowModes[WindowMode];
#endif
            DisplayChanged?.Invoke();
        }
    }
}
