using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.UI;
using NightShiftjanitor.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Writes the horror HUD layout (blood brain, banknote money, task list, clock, hotbar numbers) into the open
/// scene, so the Game view shows the real HUD in Edit mode too. The same layout code also runs in Awake.
/// </summary>
public static class HorrorHudSceneBaker
{
    [MenuItem("Tools/Night Shift Janitor/HUD/Apply Horror HUD To Open Scene")]
    public static void Apply()
    {
        if (EditorApplication.isPlaying)
        {
            Debug.LogWarning("Exit Play mode before baking the HUD into the scene.");
            return;
        }

        int count = 0;
        foreach (var stress in Object.FindObjectsByType<StressHudUI>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        { Undo.RegisterFullObjectHierarchyUndo(stress.gameObject, "Apply horror HUD"); stress.ApplyHorrorLayout(); count++; }
        foreach (var wallet in Object.FindObjectsByType<WalletUI>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        { Undo.RegisterFullObjectHierarchyUndo(wallet.gameObject, "Apply horror HUD"); wallet.ApplyHorrorLayout(); count++; }
        foreach (var mission in Object.FindObjectsByType<MissionHUD>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        { Undo.RegisterFullObjectHierarchyUndo(mission.gameObject, "Apply horror HUD"); mission.ApplyHorrorLayout(); count++; }
        foreach (var timer in Object.FindObjectsByType<ShiftTimerUI>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        { Undo.RegisterFullObjectHierarchyUndo(timer.gameObject, "Apply horror HUD"); timer.ApplyHorrorLayout(); count++; }
        foreach (var slot in Object.FindObjectsByType<SlotUI>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        { Undo.RegisterFullObjectHierarchyUndo(slot.gameObject, "Apply horror HUD"); slot.ApplyKeyLayout(); count++; }
        // HotbarUI hides its grey panel at runtime; hide it in the scene too so Edit mode matches Play mode.
        foreach (var hotbar in Object.FindObjectsByType<HotbarUI>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (hotbar.TryGetComponent(out Image panel)) { Undo.RecordObject(panel, "Apply horror HUD"); panel.enabled = false; }

        for (int i = 0; i < EditorSceneManager.sceneCount; i++)
        {
            var scene = EditorSceneManager.GetSceneAt(i);
            if (!scene.isLoaded) continue;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
        Debug.Log($"Horror HUD applied to {count} HUD components and saved.");
    }
}
