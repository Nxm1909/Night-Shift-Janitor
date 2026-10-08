using System;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;

public static class RepairCartAndGuidance
{
    const string CartPath = "Assets/AddressableAssetsData/_Project/Prefabs/WorldItems/JanitorCart.prefab";
    const string NotePath = "Assets/AddressableAssetsData/_Project/Prefabs/Environment/notepad/Notepad_LP.prefab";
    static T[] Find<T>() where T : UnityEngine.Object => UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);
    static void Set(UnityEngine.Object target, string name, UnityEngine.Object value)
    {
        Undo.RecordObject(target, "Repair cart and guidance");
        var data = new SerializedObject(target);
        data.FindProperty(name).objectReferenceValue = value;
        data.ApplyModifiedProperties();
        PrefabUtility.RecordPrefabInstancePropertyModifications(target);
    }
    static void ConfigureCart(GameObject root)
    {
        var cart = root.GetComponent<PushableCart>();
        var data = new SerializedObject(cart);
        data.FindProperty("maxStepHeight").floatValue = .75f;
        data.FindProperty("groundSnapDistance").floatValue = .85f;
        data.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.RecordPrefabInstancePropertyModifications(cart);
        foreach (var slot in root.GetComponentsInChildren<CartToolSlot>(true))
        {
            var tool = new SerializedObject(slot).FindProperty("storedTool").objectReferenceValue as GameObject;
            if (tool == null) continue;
            foreach (var collider in tool.GetComponentsInChildren<Collider>(true))
            {
                collider.isTrigger = true;
                PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
            }
        }
    }
    static void AddTarget(GameObject root, GuidanceRole role, Material material)
    {
        var target = root.GetComponent<GuidanceTarget>() ?? Undo.AddComponent<GuidanceTarget>(root);
        var data = new SerializedObject(target);
        data.FindProperty("role").enumValueIndex = (int)role;
        data.FindProperty("outlineMaterial").objectReferenceValue = material;
        data.ApplyModifiedProperties();
        PrefabUtility.RecordPrefabInstancePropertyModifications(target);
    }
    public static string Install()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new Exception("Exit Play Mode before installing.");
        var scene = EditorSceneManager.GetActiveScene();
        if (!scene.path.EndsWith("SampleScene.unity")) throw new Exception("Unexpected active scene: " + scene.path);
        var elevator = Find<ElevatorTeleporter>().Single(e => e.transform.parent != null && e.transform.parent.parent != null && e.transform.parent.parent.name == "elevator_X0_1");
        var elevatorRoot = elevator.transform.parent.parent.gameObject;
        var button = elevatorRoot.GetComponentsInChildren<ElevatorButtonInteract>(true).Single();
        var notebook = Find<ShiftNotebook>().Single();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(NotePath);
        if (prefab == null) throw new Exception("Notepad prefab missing.");
        var oldTargets = Find<GuidanceTarget>().Where(t => t.Role == GuidanceRole.Elevator || t.Role == GuidanceRole.ElevatorButton).ToArray();
        var material = oldTargets.Select(t => new SerializedObject(t).FindProperty("outlineMaterial").objectReferenceValue as Material).First(m => m != null);
        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Repair janitor cart, elevator guidance and notepad");
        var cartPrefab = PrefabUtility.LoadPrefabContents(CartPath);
        try { ConfigureCart(cartPrefab); PrefabUtility.SaveAsPrefabAsset(cartPrefab, CartPath); }
        finally { PrefabUtility.UnloadPrefabContents(cartPrefab); }
        foreach (var cart in Find<PushableCart>()) ConfigureCart(cart.gameObject);
        foreach (var target in oldTargets)
            if (target.gameObject != elevatorRoot && target.gameObject != button.gameObject) Undo.DestroyObjectImmediate(target);
        AddTarget(elevatorRoot, GuidanceRole.Elevator, material);
        AddTarget(button.gameObject, GuidanceRole.ElevatorButton, material);
        foreach (var guidance in Find<DayGuidance>()) Set(guidance, "elevator", elevator);
        var visual = notebook.transform.Find("Mission Notepad Visual");
        if (visual == null)
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, notebook.transform);
            Undo.RegisterCreatedObjectUndo(instance, "Add notepad visual");
            instance.name = "Mission Notepad Visual";
            visual = instance.transform;
            visual.localPosition = Vector3.zero;
            visual.localRotation = Quaternion.Euler(90, 0, 0);
            PrefabUtility.RecordPrefabInstancePropertyModifications(visual);
        }
        foreach (var child in visual.GetComponentsInChildren<Transform>(true))
        {
            child.gameObject.layer = notebook.gameObject.layer;
            PrefabUtility.RecordPrefabInstancePropertyModifications(child.gameObject);
        }
        var oldRenderer = notebook.GetComponent<MeshRenderer>();
        var oldMesh = notebook.GetComponent<MeshFilter>();
        if (oldRenderer != null) Undo.DestroyObjectImmediate(oldRenderer);
        if (oldMesh != null) Undo.DestroyObjectImmediate(oldMesh);
        // Fit the existing interaction collider without replacing the mission object or its references.
        var filters = visual.GetComponentsInChildren<MeshFilter>(true);
        Bounds bounds = default;
        bool initialized = false;
        foreach (var filter in filters)
        {
            if (filter.sharedMesh == null) continue;
            var b = filter.sharedMesh.bounds;
            for (int x=-1; x<=1; x+=2) for (int y=-1; y<=1; y+=2) for (int z=-1; z<=1; z+=2)
            {
                var point = notebook.transform.InverseTransformPoint(filter.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3(x,y,z))));
                if (!initialized) { bounds = new Bounds(point, Vector3.zero); initialized = true; } else bounds.Encapsulate(point);
            }
        }
        if (!initialized) throw new Exception("Notepad has no mesh.");
        var box = notebook.GetComponent<BoxCollider>();
        Undo.RecordObject(box, "Fit notepad interaction collider");
        box.center = bounds.center;
        box.size = new Vector3(Mathf.Max(.08f,bounds.size.x), Mathf.Max(.04f,bounds.size.y), Mathf.Max(.08f,bounds.size.z));
        EditorUtility.SetDirty(box);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new Exception("Scene save failed.");
        Debug.Log("CART_GUIDANCE_REPAIR_INSTALLED: " + Validate());
        return Validate();
    }
    public static string Validate()
    {
        var notebook = Find<ShiftNotebook>().Single();
        var data = new SerializedObject(Find<DayGuidance>().Single());
        var elevator = (ElevatorTeleporter)data.FindProperty("elevator").objectReferenceValue;
        var cart = new SerializedObject(Find<PushableCart>().Single());
        return "Elevator=" + elevator.transform.parent.parent.name + "; highlights=" + string.Join(",",Find<GuidanceTarget>().Where(t=>t.Role==GuidanceRole.Elevator||t.Role==GuidanceRole.ElevatorButton).Select(t=>t.name+":"+t.Role)) + "; step=" + cart.FindProperty("maxStepHeight").floatValue + "; notepad=" + (notebook.transform.Find("Mission Notepad Visual") != null) + "; cubeRemoved=" + (notebook.GetComponent<MeshRenderer>() == null) + "; pickupTriggers=" + Find<CartToolSlot>().All(s=> { var tool=new SerializedObject(s).FindProperty("storedTool").objectReferenceValue as GameObject; return tool==null||tool.GetComponentsInChildren<Collider>(true).All(c=>c.isTrigger); });
    }
}
