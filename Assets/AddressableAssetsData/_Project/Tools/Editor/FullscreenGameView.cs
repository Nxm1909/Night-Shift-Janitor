using System;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.EditorTools
{
    /// <summary>Editor-only, independent borderless Game View. Does not change the Editor layout.</summary>
    [InitializeOnLoad]
    public static class FullscreenGameView
    {
        private const string WindowName = "NSJ.FullscreenGameView";
        private static EditorWindow _window;
        private static IntPtr _handle;
        private static bool _exitKeyHeld;
        public static bool IsOpen => _window != null;

        static FullscreenGameView()
        {
            EditorApplication.update += Update;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingPlayMode) Close();
            };
            AssemblyReloadEvents.beforeAssemblyReload += Close;
            EditorApplication.quitting += Close;
            // Recover a popup left behind after a reload with disabled domain reload.
            foreach (var window in Resources.FindObjectsOfTypeAll<EditorWindow>())
                if (window.name == WindowName) window.Close();
        }

        [MenuItem("Tools/Night Shift Janitor/Fullscreen Game View %#F11")]
        public static void Toggle()
        {
            if (IsOpen) { Close(); return; }
            var type = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            var toolbar = type?.GetProperty("showToolbar", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (type == null || toolbar == null)
            {
                Debug.LogError("This Unity version does not expose a toolbar-free Game View.");
                return;
            }
            try
            {
                _window = (EditorWindow)ScriptableObject.CreateInstance(type);
                _window.name = WindowName;
                _window.titleContent = new GUIContent(WindowName);
                _window.autoRepaintOnSceneChange = true;
                toolbar.SetValue(_window, false);
                var gizmos = type.GetProperty("showGizmos", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                gizmos?.SetValue(_window, false);
                // Free Aspect follows the monitor and hides the resolution/scale toolbar.
                type.GetProperty("selectedSizeIndex", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.SetValue(_window, 0);
                _window.minSize = Vector2.zero;
                _window.maxSize = new Vector2(16384, 16384);
                var resolution = Screen.currentResolution;
                _window.position = new Rect(0, 0, resolution.width / EditorGUIUtility.pixelsPerPoint, resolution.height / EditorGUIUtility.pixelsPerPoint);
                _window.ShowPopup();
                _window.Focus();
#if UNITY_EDITOR_WIN
                // Popup has no title bar. Cover the complete monitor (not its work area), above taskbar.
                _handle = GetActiveWindow();
                GetWindowThreadProcessId(_handle, out uint processId);
                if (_handle == IntPtr.Zero || processId != (uint)System.Diagnostics.Process.GetCurrentProcess().Id)
                    throw new InvalidOperationException("Could not identify the Unity fullscreen popup.");
                var info = new MonitorInfo { size = Marshal.SizeOf<MonitorInfo>() };
                if (!GetMonitorInfo(MonitorFromWindow(_handle, 2), ref info))
                    throw new InvalidOperationException("Could not read the popup's monitor bounds.");
                var bounds = info.monitor;
                if (!SetWindowPos(_handle, new IntPtr(-1), bounds.left, bounds.top, bounds.right - bounds.left, bounds.bottom - bounds.top, 0x0040))
                    throw new InvalidOperationException("Could not make Game View borderless fullscreen.");
                _exitKeyHeld = (GetAsyncKeyState(0x7A) & 0x8000) != 0;
#endif
                _window.Repaint();
            }
            catch (Exception exception)
            {
                Close();
                Debug.LogError("Fullscreen Game View: " + exception.GetBaseException().Message);
            }
        }

        public static void Close()
        {
            var window = _window;
            _window = null;
            _handle = IntPtr.Zero;
            if (window != null) window.Close();
        }

        private static void Update()
        {
            if (!IsOpen) return;
#if UNITY_EDITOR_WIN
            // Native polling works even while the game locks the cursor or switches input maps.
            bool pressed = (GetAsyncKeyState(0x7A) & 0x8000) != 0;
            if (pressed && !_exitKeyHeld && GetForegroundWindow() == _handle) Close();
            _exitKeyHeld = pressed;
#endif
        }

#if UNITY_EDITOR_WIN
        [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int size; public NativeRect monitor, work; public uint flags; }
        [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
#endif
    }
}
