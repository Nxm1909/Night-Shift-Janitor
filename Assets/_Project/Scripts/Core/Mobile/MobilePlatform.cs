using UnityEngine;

namespace NightShiftJanitor.Core
{
    /// <summary>
    /// Whether this run is the touch (mobile) version of the game. The Android game build profile defines
    /// NSJ_MOBILE; in the Editor the touch HUD can also be simulated with the mouse
    /// (Tools > Night Shift Janitor > Mobile > Simulate Touch In Editor). The separate AR app never counts as mobile.
    /// </summary>
    public static class MobilePlatform
    {
        public const string SimulatePrefKey = "NSJ.Mobile.SimulateInEditor";
        private const string ArAppIdentifier = "com.nightshiftjanitor.ar";

        private static bool? _isMobile;

        /// <summary>Touch controls, phone-sized UI and the mobile graphics tier.</summary>
        public static bool IsMobile => _isMobile ??= Detect();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _isMobile = null;

        private static bool Detect()
        {
#if NSJ_MOBILE
            return true;
#elif UNITY_EDITOR
            return UnityEditor.EditorPrefs.GetBool(SimulatePrefKey, false);
#else
            return Application.isMobilePlatform && Application.identifier != ArAppIdentifier;
#endif
        }
    }
}
