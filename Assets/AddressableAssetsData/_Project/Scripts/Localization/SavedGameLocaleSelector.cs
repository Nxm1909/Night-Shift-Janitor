using System;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;

namespace NightShiftJanitor.Localization
{
    [Serializable]
    public sealed class SavedGameLocaleSelector : IStartupLocaleSelector
    {
        public Locale GetStartupLocale(ILocalesProvider availableLocales) =>
            availableLocales.GetLocale(PlayerPrefs.GetInt(GameLocalization.PreferenceKey, 0) == 1 ? "en" : "vi");
    }
}
