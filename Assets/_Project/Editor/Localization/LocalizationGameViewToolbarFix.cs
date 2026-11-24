using UnityEditor;
using UnityEditor.Localization;

namespace NightShiftJanitor.EditorTools
{
    /// <summary>Avoid the package toolbar accessing EditorStyles during Play Mode domain reload.</summary>
    [InitializeOnLoad]
    public static class LocalizationGameViewToolbarFix
    {
        static LocalizationGameViewToolbarFix()
        {
            LocalizationEditorSettings.ShowLocaleMenuInGameView = false;
        }
    }
}
