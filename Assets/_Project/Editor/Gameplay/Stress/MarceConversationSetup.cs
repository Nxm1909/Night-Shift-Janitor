using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using NightShiftJanitor.Gameplay.Stress;

public static class MarceConversationSetup
{
    public static void Inspect()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        var encounter=Object.FindFirstObjectByType<MarceClassroomEncounter>();var data=new SerializedObject(encounter);
        var prefab=(GameObject)data.FindProperty("normalMarce").objectReferenceValue;
        foreach(var t in prefab.GetComponentsInChildren<Transform>(true))Debug.Log("MARCE_BONE "+t.name);
        foreach(var animator in prefab.GetComponentsInChildren<Animator>(true))Debug.Log("MARCE_ANIMATOR "+animator.name+" clips="+string.Join(",",animator.runtimeAnimatorController.animationClips.Select(c=>c.name)));
        var zone=(BoxCollider)data.FindProperty("classroomZone").objectReferenceValue;Debug.Log("MARCE_ROOM "+zone.bounds);
        foreach(var door in Object.FindObjectsByType<ClassroomHidingDoor>(FindObjectsSortMode.None))
            if(door.transform.parent.name.Contains("North_B"))Debug.Log("MARCE_DOOR "+door.name+" pos="+door.transform.position);
        Debug.Log("MARCE_SEARCH_CLIP "+data.FindProperty("searchCallSfx").objectReferenceValue);
    }
}
