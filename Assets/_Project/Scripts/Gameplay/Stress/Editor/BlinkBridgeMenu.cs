using UnityEditor;

/// <summary>Editor toggles for the webcam blink detector that starts with Play mode.</summary>
static class BlinkBridgeMenu
{
    const string Root = "Tools/Night Shift Janitor/Blink Bridge/";
    const string AutoStartPath = Root + "Auto-start Webcam Detector on Play";
    const string PreviewPath = Root + "Show Webcam Preview Window";

    [MenuItem(AutoStartPath)]
    static void ToggleAutoStart() =>
        EditorPrefs.SetBool(BlinkBridgeLauncher.AutoStartPref, !EditorPrefs.GetBool(BlinkBridgeLauncher.AutoStartPref, true));

    [MenuItem(AutoStartPath, true)]
    static bool ValidateAutoStart()
    {
        Menu.SetChecked(AutoStartPath, EditorPrefs.GetBool(BlinkBridgeLauncher.AutoStartPref, true));
        return true;
    }

    [MenuItem(PreviewPath)]
    static void TogglePreview() =>
        EditorPrefs.SetBool(BlinkBridgeLauncher.PreviewPref, !EditorPrefs.GetBool(BlinkBridgeLauncher.PreviewPref, false));

    [MenuItem(PreviewPath, true)]
    static bool ValidatePreview()
    {
        Menu.SetChecked(PreviewPath, EditorPrefs.GetBool(BlinkBridgeLauncher.PreviewPref, false));
        return true;
    }

    [MenuItem(Root + "Open DL Folder")]
    static void OpenFolder() => EditorUtility.RevealInFinder(BlinkBridgeLauncher.BridgeDirectory);
}
