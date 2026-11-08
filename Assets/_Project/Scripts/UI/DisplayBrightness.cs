using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.UI
{
    /// <summary>Display preference applied after scene lighting; does not change gameplay light states.</summary>
    public sealed class DisplayBrightness : MonoBehaviour
    {
        public const string PreferenceKey = "NSJ.Settings.Brightness";
        public static float Current { get; private set; } = 50f;
        private static DisplayBrightness _instance;
        private VolumeProfile _profile;
        private ColorAdjustments _color;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { _instance = null; Current = 50f; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            if (_instance != null) return;
            var root = new GameObject("Display Brightness");
            DontDestroyOnLoad(root);
            _instance = root.AddComponent<DisplayBrightness>();
            _instance._profile = ScriptableObject.CreateInstance<VolumeProfile>();
            _instance._color = _instance._profile.Add<ColorAdjustments>(true);
            var volume = root.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 100;
            volume.sharedProfile = _instance._profile;
            Set(PlayerPrefs.GetFloat(PreferenceKey, 50f));
        }

        public static void Set(float value)
        {
            if (_instance == null) Initialize();
            Current = Mathf.Clamp(value, 0f, 100f);
            _instance._color.postExposure.Override((Current - 50f) / 33.33333f);
        }

        private void OnDestroy()
        {
            if (_profile != null) Destroy(_profile);
            if (_instance == this) _instance = null;
        }
    }
}
