using System;
using System.Collections.Generic;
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
        private static HashSet<IntPtr> _existingHandles;
        private static double _openedAt;
        private static double _nextLayoutRefresh;
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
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
#if UNITY_EDITOR_WIN
                _existingHandles = UnityWindows();
#endif
                _window.ShowPopup();
                _window.Focus();
                _openedAt = EditorApplication.timeSinceStartup;
                _nextLayoutRefresh = 0;
#if UNITY_EDITOR_WIN
                // Native window creation/focus is asynchronous. Resolve only the new popup on a later tick.
                _handle = IntPtr.Zero;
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
            _existingHandles = null;
            if (window != null) window.Close();
        }

        private static void Update()
        {
            if (!IsOpen) return;
#if UNITY_EDITOR_WIN
            if (_handle == IntPtr.Zero)
            {
                var created = UnityWindows();
                created.ExceptWith(_existingHandles);
                if (created.Count == 1)
                {
                    foreach (var handle in created) _handle = handle;
                    var info = new MonitorInfo { size = Marshal.SizeOf<MonitorInfo>() };
                    if (!GetMonitorInfo(MonitorFromWindow(_handle, 2), ref info)) { Close(); return; }
                    var bounds = info.monitor;
                    // Full monitor bounds, not work area; no title bar/border, above taskbar.
                    long style = GetWindowLongPtr(_handle, -16).ToInt64();
                    SetWindowLongPtr(_handle, -16, new IntPtr(style & ~0x00CF0000L));
                    if (!SetWindowPos(_handle, new IntPtr(-1), bounds.left, bounds.top,
                        bounds.right - bounds.left, bounds.bottom - bounds.top, 0x0060))
                    { Close(); Debug.LogError("Could not position fullscreen Game View."); return; }
                    _window.Focus();
                }
                else if (EditorApplication.timeSinceStartup - _openedAt > 3)
                { Close(); Debug.LogError("Could not identify the fullscreen popup safely. Main Editor was not resized."); return; }
            }
            // Native polling works even while the game locks the cursor or switches input maps.
            bool pressed = (GetAsyncKeyState(0x7A) & 0x8000) != 0;
            bool modified = (GetAsyncKeyState(0x11) & 0x8000) != 0 ||
                            (GetAsyncKeyState(0x10) & 0x8000) != 0 ||
                            (GetAsyncKeyState(0x12) & 0x8000) != 0;
            // Ctrl+Shift+F11 is owned by the menu shortcut; don't toggle twice on the same key press.
            if (pressed && !modified && !_exitKeyHeld && GetForegroundWindow() == _handle) Close();
            _exitKeyHeld = pressed;
#endif
            if (IsOpen && EditorApplication.timeSinceStartup >= _nextLayoutRefresh)
            {
                _nextLayoutRefresh = EditorApplication.timeSinceStartup + .25;
                try
                {
                    var type = _window.GetType();
                    type.GetProperty("showToolbar", Members)?.SetValue(_window, false);
                    type.GetProperty("selectedSizeIndex", Members)?.SetValue(_window, 0);
                    var lowResolution = type.GetField("m_LowResolutionForAspectRatios", Members);
                    if (lowResolution?.FieldType == typeof(bool[]))
                    {
                        var values = (bool[])lowResolution.GetValue(_window);
                        if (values != null) lowResolution.SetValue(_window, new bool[values.Length]);
                    }
                    else if (lowResolution?.FieldType == typeof(bool)) lowResolution.SetValue(_window, false);
                    type.GetMethod("UpdateZoomAreaAndParent", Members)?.Invoke(_window, null);
                    var scale = type.GetProperty("minScale", Members)?.GetValue(_window);
                    if (scale != null) type.GetMethod("SnapZoom", Members, null, new[] { typeof(float) }, null)?.Invoke(_window, new[] { scale });
                    _window.Repaint();
                }
                catch (Exception exception)
                {
                    Close();
                    Debug.LogError("Fullscreen layout: " + exception.GetBaseException().Message);
                }
            }
        }

#if UNITY_EDITOR_WIN
        [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int size; public NativeRect monitor, work; public uint flags; }
        private delegate bool EnumWindowsCallback(IntPtr window, IntPtr data);
        private static HashSet<IntPtr> UnityWindows()
        {
            var windows = new HashSet<IntPtr>();
            uint ownProcess = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            EnumWindows((window, data) =>
            {
                GetWindowThreadProcessId(window, out uint process);
                if (process == ownProcess && IsWindowVisible(window)) windows.Add(window);
                return true;
            }, IntPtr.Zero);
            return windows;
        }
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr data);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll", EntryPoint="GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
        [DllImport("user32.dll", EntryPoint="SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
#endif
    }
}
