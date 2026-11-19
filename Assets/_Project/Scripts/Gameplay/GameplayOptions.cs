using System;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// Player-facing gameplay switches from the Settings menu (Controls page), stored in PlayerPrefs.
    /// </summary>
    public static class GameplayOptions
    {
        public const string WebcamBlinkKey = "NSJ.Settings.WebcamBlink";
        public const string SnatcherKey = "NSJ.Settings.Snatcher";

        /// <summary>Webcam eye-closure detection (DL blink bridge). Off: only the B key closes the eyes.</summary>
        public static bool WebcamBlinkEnabled => PlayerPrefs.GetInt(WebcamBlinkKey, 1) != 0;

        /// <summary>Whether the Snatcher joins the night hunt.</summary>
        public static bool SnatcherEnabled => PlayerPrefs.GetInt(SnatcherKey, 1) != 0;

        /// <summary>Raised after <see cref="Apply"/> stores new values.</summary>
        public static event Action Changed;

        public static void Apply(bool webcamBlink, bool snatcher)
        {
            bool changed = webcamBlink != WebcamBlinkEnabled || snatcher != SnatcherEnabled;
            PlayerPrefs.SetInt(WebcamBlinkKey, webcamBlink ? 1 : 0);
            PlayerPrefs.SetInt(SnatcherKey, snatcher ? 1 : 0);
            if (changed) Changed?.Invoke();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Changed = null;
    }
}
