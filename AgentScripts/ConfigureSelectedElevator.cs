using System;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using NightShiftJanitor.Gameplay.TimeShift;

public static class ConfigureSelectedElevator
{
    static T[] Find<T>() where T:UnityEngine.Object => UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include,FindObjectsSortMode.None);
    static GameObject Root(ElevatorTeleporter e) => e.transform.parent.parent.gameObject;
    static void Assign(UnityEngine.Object obj,string field,UnityEngine.Object value)
    {
        Undo.RecordObject(obj,"Configure selected elevator");
        var data=new SerializedObject(obj); data.FindProperty(field).objectReferenceValue=value; data.ApplyModifiedProperties();
        PrefabUtility.RecordPrefabInstancePropertyModifications(obj);
    }
    static void Target(GameObject obj,GuidanceRole role,Material material)
    {
        var target=obj.GetComponent<GuidanceTarget>()??Undo.AddComponent<GuidanceTarget>(obj);
        Undo.RecordObject(target,"Configure elevator highlight");
        var data=new SerializedObject(target); data.FindProperty("role").enumValueIndex=(int)role;
        data.FindProperty("outlineMaterial").objectReferenceValue=material; data.ApplyModifiedProperties();
        PrefabUtility.RecordPrefabInstancePropertyModifications(target);
    }
    public static string Install()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)throw new Exception("Exit Play Mode first.");
        var source=Find<ElevatorTeleporter>().Single(e=>Root(e).name=="elevator_X0_1 (1)");
        var destination=new SerializedObject(source).FindProperty("destinationElevator").objectReferenceValue as ElevatorTeleporter;
        if(destination==null||destination==source)throw new Exception("Selected elevator needs a distinct destination.");
        var button=Root(source).GetComponentsInChildren<ElevatorButtonInteract>(true).Single();
        var material=Find<GuidanceTarget>().Select(t=>new SerializedObject(t).FindProperty("outlineMaterial").objectReferenceValue as Material).First(m=>m!=null);
        Undo.IncrementCurrentGroup(); Undo.SetCurrentGroupName("Select X0_1 (1) elevator route");
        foreach(var target in Find<GuidanceTarget>().Where(t=>t.Role==GuidanceRole.Elevator||t.Role==GuidanceRole.ElevatorButton))
            if(target.gameObject!=Root(source)&&target.gameObject!=button.gameObject)Undo.DestroyObjectImmediate(target);
        foreach(var e in Find<ElevatorTeleporter>())
        {
            Undo.RecordObject(e,"Enable only selected elevator route"); e.enabled=e==source||e==destination;
            PrefabUtility.RecordPrefabInstancePropertyModifications(e);
        }
        foreach(var b in Find<ElevatorButtonInteract>())
        {
            var owner=Find<ElevatorTeleporter>().SingleOrDefault(e=>b.transform.IsChildOf(Root(e).transform));
            Undo.RecordObject(b,"Enable only selected elevator buttons"); b.enabled=owner==source||owner==destination;
            PrefabUtility.RecordPrefabInstancePropertyModifications(b);
            if(b.enabled)Assign(b,"elevator",owner);
        }
        Assign(destination,"destinationElevator",source);
        Target(Root(source),GuidanceRole.Elevator,material); Target(button.gameObject,GuidanceRole.ElevatorButton,material);
        foreach(var g in Find<DayGuidance>())Assign(g,"elevator",source);
        var scene=source.gameObject.scene; EditorSceneManager.MarkSceneDirty(scene);
        if(!EditorSceneManager.SaveScene(scene))throw new Exception("Scene save failed.");
        return Validate();
    }
    public static string Validate()
    {
        var source=Find<ElevatorTeleporter>().Single(e=>Root(e).name=="elevator_X0_1 (1)");
        var destination=new SerializedObject(source).FindProperty("destinationElevator").objectReferenceValue as ElevatorTeleporter;
        if(Find<ElevatorTeleporter>().Any(e=>e.enabled!=(e==source||e==destination)))throw new Exception("Unexpected active route.");
        if(Find<DayGuidance>().Any(g=>new SerializedObject(g).FindProperty("elevator").objectReferenceValue!=source))throw new Exception("Wrong guidance cabin.");
        var targets=Find<GuidanceTarget>().Where(t=>t.Role==GuidanceRole.Elevator||t.Role==GuidanceRole.ElevatorButton).ToArray();
        if(targets.Length!=2||targets.Single(t=>t.Role==GuidanceRole.Elevator).gameObject!=Root(source))throw new Exception("Extra or wrong elevator highlights.");
        foreach(var e in Find<ElevatorTeleporter>().Where(e=>!e.enabled))if(e.CanTravel||e.TryTravel())throw new Exception("Disabled elevator still works.");
        return "PASS: only route "+Root(source).name+" <-> "+Root(destination).name+" enabled; only selected cabin/button highlighted; guidance bound correctly; disabled routes reject travel.";
    }
}
