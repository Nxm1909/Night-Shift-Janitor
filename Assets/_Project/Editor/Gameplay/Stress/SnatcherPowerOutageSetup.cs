using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.UI;

public static class SnatcherPowerOutageSetup
{
    [MenuItem("Tools/Snatcher/Configure Power Outage")]
    public static void Configure()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        var floor = GameObject.Find("tenth_floor_psx_textured_v5");
        var panelObject = floor.transform.Find("DECOR_Electrical_Cabinet").gameObject;
        var encounter = UnityEngine.Object.FindFirstObjectByType<WeepingAngelEncounter>();
        var encounterSettings = new SerializedObject(encounter);
        var player = (PlayerController)encounterSettings.FindProperty("player").objectReferenceValue;
        var playerCamera = (Camera)encounterSettings.FindProperty("playerCamera").objectReferenceValue;
        var gameRoot = floor.transform.Find("Classroom Gameplay");
        var existing = UnityEngine.Object.FindFirstObjectByType<SnatcherPowerOutage>();
        var eventObject = existing != null ? existing.gameObject : new GameObject("Snatcher Power Outage");
        eventObject.transform.SetParent(gameRoot, false);
        var outage = existing != null ? existing : eventObject.AddComponent<SnatcherPowerOutage>();
        var audio = eventObject.GetComponent<AudioSource>();
        if (audio == null) audio = eventObject.AddComponent<AudioSource>();
        audio.playOnAwake = false; audio.loop = false; audio.spatialBlend = 0f;
        var cabinet = panelObject.GetComponent<ElectricalCabinetRepair>();
        if (cabinet == null) cabinet = panelObject.AddComponent<ElectricalCabinetRepair>();
        int mask = new SerializedObject(player.GetComponent<PlayerInteraction>()).FindProperty("interactableLayer").intValue;
        panelObject.layer = Enumerable.Range(0, 32).First(layer => (mask & (1 << layer)) != 0);
        var guide = panelObject.GetComponent<GuidanceTarget>();
        if (guide == null) guide = panelObject.AddComponent<GuidanceTarget>();
        var guideSettings = new SerializedObject(guide);
        guideSettings.FindProperty("role").enumValueIndex = (int)GuidanceRole.Objective;
        guideSettings.FindProperty("outlineMaterial").objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>(
            AssetDatabase.GUIDToAssetPath("9c08c545b48b9dd4e81136eb959b148a"));
        guideSettings.ApplyModifiedPropertiesWithoutUndo();
        Transform spawn = eventObject.transform.Find("Restroom Snatcher Spawn");
        if (spawn == null) { spawn = new GameObject("Restroom Snatcher Spawn").transform; spawn.SetParent(eventObject.transform); }
        var filter = new NavMeshQueryFilter { agentTypeID = encounter.AgentTypeId, areaMask = NavMesh.AllAreas };
        // This project creates its navigation at runtime, rather than storing a baked scene mesh.
        var navigation = SmillyChaseNavigation.Build(encounter.gameObject);
        if (navigation == null) throw new Exception("Could not build navigation for outage wiring.");
        var navigationInstance = NavMesh.AddNavMeshData(navigation);
        var panelBounds = panelObject.GetComponent<Renderer>().bounds;
        Vector3 repairFloor = panelBounds.center + Vector3.left * 1.4f; repairFloor.y = 4.45f;
        if (!NavMesh.SamplePosition(repairFloor, out var repairNav, 3f, filter)) throw new Exception("No navigation near the electrical cabinet.");
        var path = new NavMeshPath();
        bool found = false;
        foreach (var point in new[] { new Vector3(-621f, 4.45f, -253f), new Vector3(-618f, 4.45f, -251f), new Vector3(-613.5f, 4.45f, -249f) })
        {
            if (!NavMesh.SamplePosition(point, out var hit, 1.4f, filter) || hit.position.z > -246f ||
                !NavMesh.CalculatePath(hit.position, repairNav.position, filter, path) || path.status != NavMeshPathStatus.PathComplete) continue;
            spawn.position = hit.position; found = true; break;
        }
        if (!found) throw new Exception("No reachable Snatcher spawn inside the restroom.");
        var settings = new SerializedObject(outage);
        Set(settings, "snatcher", encounter); Set(settings, "restroomSpawn", spawn); Set(settings, "cabinet", cabinet);
        Set(settings, "player", player); Set(settings, "playerCamera", playerCamera);
        Set(settings, "bootstrapper", UnityEngine.Object.FindFirstObjectByType<DayBootstrapper>());
        Set(settings, "shift", UnityEngine.Object.FindFirstObjectByType<ShiftTimeManager>());
        Set(settings, "director", UnityEngine.Object.FindFirstObjectByType<AbnormalEventDirector>());
        Set(settings, "stress", UnityEngine.Object.FindFirstObjectByType<StressSystem>());
        Set(settings, "nightHunt", UnityEngine.Object.FindFirstObjectByType<SmillyChaseEncounter>());
        Set(settings, "classroomIntroduction", UnityEngine.Object.FindFirstObjectByType<SmillyFirstEntryEncounter>());
        Set(settings, "marceClassroom", UnityEngine.Object.FindFirstObjectByType<MarceClassroomEncounter>());
        Set(settings, "mission", UnityEngine.Object.FindFirstObjectByType<MissionSystem>());
        Set(settings, "hud", UnityEngine.Object.FindFirstObjectByType<MissionHUD>());
        Set(settings, "cabinetGuidance", guide); Set(settings, "powerRoot", floor.transform);
        Set(settings, "appearanceSource", audio);
        Set(settings, "appearanceSfx", AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_Project/Audio/SFX/snatcher_appeared.mp3"));
        SetArray(settings, "powerSwitches", floor.GetComponentsInChildren<LightSwitchInteract>(true));
        SetArray(settings, "fixtureLights", floor.GetComponentsInChildren<Light>(true));
        settings.ApplyModifiedPropertiesWithoutUndo();
        var cabinetSettings = new SerializedObject(cabinet);
        Set(cabinetSettings, "outage", outage); Set(cabinetSettings, "interactionSurface", panelObject.GetComponent<Collider>());
        cabinetSettings.ApplyModifiedPropertiesWithoutUndo();
        EditorSceneManager.MarkSceneDirty(floor.scene);
        EditorSceneManager.SaveScene(floor.scene);
        File.WriteAllText("Library/SnatcherOutageWiring.txt", $"cabinet={panelBounds.center}\nrepairFloor={repairNav.position}\nrestroomSpawn={spawn.position}\nnavPath={path.status}\nswitches={floor.GetComponentsInChildren<LightSwitchInteract>(true).Length}\nlights={floor.GetComponentsInChildren<Light>(true).Length}\nlayer={panelObject.layer}");
        navigationInstance.Remove();
        UnityEngine.Object.DestroyImmediate(navigation);
    }
    private static void Set(SerializedObject settings, string name, UnityEngine.Object value) => settings.FindProperty(name).objectReferenceValue = value;
    private static void SetArray<T>(SerializedObject settings, string name, T[] values) where T : UnityEngine.Object
    {
        var property = settings.FindProperty(name); property.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++) property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }
    [Serializable] private class Entry
    {
        public string path, mesh, components;
        public Vector3 position, center, size;
    }
    [Serializable] private class Inventory { public List<Entry> entries = new(); }
    public static void Inspect()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        var inventory = new Inventory();
        foreach (var item in UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (item.GetComponent<RectTransform>() != null) continue;
            string path = item.name;
            for (var parent = item.parent; parent != null; parent = parent.parent) path = parent.name + "/" + path;
            var renderer = item.GetComponent<Renderer>();
            var filter = item.GetComponent<MeshFilter>();
            inventory.entries.Add(new Entry { path = path, position = item.position,
                mesh = filter != null && filter.sharedMesh != null ? filter.sharedMesh.name : null,
                components = string.Join(",", item.GetComponents<Component>().Where(c => c != null).Select(c => c.GetType().Name)),
                center = renderer != null ? renderer.bounds.center : item.position,
                size = renderer != null ? renderer.bounds.size : Vector3.zero });
        }
        File.WriteAllText("Library/SnatcherSceneInventory.json", JsonUtility.ToJson(inventory, true));
        var audio = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/_Project/Audio/SFX/snatcher_appeared.mp3");
        audio.LoadAudioData();
        var data = new float[audio.samples * audio.channels]; audio.GetData(data, 0);
        var output = new System.Text.StringBuilder($"duration={audio.length}, channels={audio.channels}, frequency={audio.frequency}\n");
        int step = Mathf.Max(1, (int)(audio.frequency * .025f)) * audio.channels;
        for (int offset = 0; offset < data.Length; offset += step)
        {
            float peak = 0f;
            for (int i = offset; i < Mathf.Min(data.Length, offset + step); i++) peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            output.AppendLine(((float)offset / audio.channels / audio.frequency).ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "," + peak.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
        }
        File.WriteAllText("Library/SnatcherAppearanceWaveform.csv", output.ToString());
    }
}
