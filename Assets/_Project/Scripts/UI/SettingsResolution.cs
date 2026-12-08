using UnityEngine;

namespace NightShiftJanitor.UI
{
    internal static class SettingsResolution
    {
        public static void Set(int width, int height)
        {
            // A phone renders at its native panel; the mobile graphics tier scales the 3D picture instead.
            if (NightShiftJanitor.Core.MobilePlatform.IsMobile) return;
#if UNITY_EDITOR
            // Screen.SetResolution does not resize the Editor's Game View.
            // Keep internal Editor API access isolated and out of player builds.
            try
            {
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var assembly = typeof(UnityEditor.Editor).Assembly;
                var sizesType = assembly.GetType("UnityEditor.GameViewSizes");
                var singleton = typeof(UnityEditor.ScriptableSingleton<>).MakeGenericType(sizesType);
                var sizes = singleton.GetProperty("instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static).GetValue(null);
                var groupType = assembly.GetType("UnityEditor.GameViewSizeGroupType");
                var group = sizesType.GetMethod("GetGroup", flags).Invoke(sizes, new[] { System.Enum.Parse(groupType, "Standalone") });
                var getSize = group.GetType().GetMethod("GetGameViewSize", flags);
                int count = (int)group.GetType().GetMethod("GetTotalCount", flags).Invoke(group, null);
                int index = -1;
                for (int i = 0; i < count; i++)
                {
                    var size = getSize.Invoke(group, new object[] { i });
                    var type = size.GetType();
                    if ((int)type.GetProperty("width", flags).GetValue(size) == width && (int)type.GetProperty("height", flags).GetValue(size) == height)
                    { index = i; break; }
                }
                if (index < 0)
                {
                    var type = assembly.GetType("UnityEditor.GameViewSize");
                    var fixedType = System.Enum.Parse(assembly.GetType("UnityEditor.GameViewSizeType"), "FixedResolution");
                    var size = System.Activator.CreateInstance(type, flags, null, new object[] { fixedType, width, height, "NSJ " + width + "x" + height }, null);
                    group.GetType().GetMethod("AddCustomSize", flags).Invoke(group, new[] { size });
                    index = count;
                }
                var gameViewType = assembly.GetType("UnityEditor.GameView");
                var views = Resources.FindObjectsOfTypeAll(gameViewType);
                if (views.Length == 0) views = new Object[] { UnityEditor.EditorWindow.GetWindow(gameViewType) };
                foreach (var view in views)
                {
                    gameViewType.GetProperty("selectedSizeIndex", flags).SetValue(view, index);
                    ((UnityEditor.EditorWindow)view).Repaint();
                }
                return;
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning("Could not resize Editor Game View: " + exception.GetBaseException().Message);
            }
#endif
            Screen.SetResolution(width, height, Screen.fullScreenMode);
        }
    }
}
