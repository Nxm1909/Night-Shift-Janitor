using System;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// Player-facing gameplay switches from the Settings menu (Gameplay page), stored in PlayerPrefs.
    /// </summary>
    public static class GameplayOptions
    {
        public const string SnatcherKey = "NSJ.Settings.Snatcher";

        /// <summary>Whether the Snatcher joins the night hunt.</summary>
        public static bool SnatcherEnabled => PlayerPrefs.GetInt(SnatcherKey, 1) != 0;

        /// <summary>Raised after <see cref="Apply"/> stores new values.</summary>
        public static event Action Changed;

        public static void Apply(bool snatcher)
        {
            bool changed = snatcher != SnatcherEnabled;
            PlayerPrefs.SetInt(SnatcherKey, snatcher ? 1 : 0);
            if (changed) Changed?.Invoke();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Changed = null;
    }
}
