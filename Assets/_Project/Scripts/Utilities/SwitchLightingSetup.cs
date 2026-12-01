#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using NightShiftJanitor.Gameplay;

public static class SwitchLightingSetup
{
    public static void Apply()
    {
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity", OpenSceneMode.Single);
        var floor = scene.GetRootGameObjects().Single(g => g.name == "tenth_floor_psx_textured_v5");
        var lights = floor.GetComponentsInChildren<Light>(true);
        if (lights.Length != 153 || lights.Count(l => l.shadows != LightShadows.None) != 5) throw new Exception("Unexpected ceiling light budget");
        var switches = floor.GetComponentsInChildren<LightSwitchInteract>(true);
        foreach (var s in switches)
            typeof(LightSwitchInteract).GetMethod("ResolveControlledLights", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(s, null);
        if (lights.Any(l => !switches.Any(s => s.ControlsLight(l)))) throw new Exception("A ceiling light has no switch owner");
        var panels = floor.GetComponentsInChildren<MeshRenderer>(true)
            .Where(r => r.sharedMaterials.Any(m => m && m.name.StartsWith("T10_CeilingPanel_"))).ToArray();
        if (panels.Length != 153) throw new Exception("Unexpected ceiling panel count");
        var binding = panels.ToDictionary(r => r, r =>
        {
            var parentLight = r.GetComponentInParent<Light>();
            if (parentLight && lights.Contains(parentLight)) return parentLight;
            var named = lights.FirstOrDefault(l => l.name == r.name + " Light");
            return named ? named : lights.OrderBy(l => (l.transform.position - r.bounds.center).sqrMagnitude).First();
        });
        var report = new StringBuilder();
        foreach (var s in switches)
        {
            var owned = binding.Where(pair => s.ControlsLight(pair.Value)).ToArray();
            var serialized = new SerializedObject(s);
            var renderers = serialized.FindProperty("emissivePanels");
            var sources = serialized.FindProperty("emissivePanelLights");
            renderers.arraySize = sources.arraySize = owned.Length;
            for (int i = 0; i < owned.Length; i++)
            {
                renderers.GetArrayElementAtIndex(i).objectReferenceValue = owned[i].Key;
                sources.GetArrayElementAtIndex(i).objectReferenceValue = owned[i].Value;
            }
            // Physical diffuser meshes stay visible when off; their emission is now controlled instead.
            var visuals = serialized.FindProperty("visualsEnabledWhileOn");
            var remaining = Enumerable.Range(0, visuals.arraySize).Select(i => visuals.GetArrayElementAtIndex(i).objectReferenceValue as GameObject)
                .Where(g => !g || !owned.Any(p => p.Key.gameObject == g)).ToArray();
            visuals.arraySize = remaining.Length;
            for (int i = 0; i < remaining.Length; i++) visuals.GetArrayElementAtIndex(i).objectReferenceValue = remaining[i];
            serialized.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.RecordPrefabInstancePropertyModifications(s);
            report.AppendLine($"SWITCH {s.name}: emissive panels={owned.Length}");
        }
        foreach (var m in panels.SelectMany(r => r.sharedMaterials).Where(m => m && m.name.StartsWith("T10_CeilingPanel_")).Distinct())
        {
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(m);
        }

        // Clearing GI must not reset the established outdoor/indoor mode's authored environment settings.
        var ambientMode = RenderSettings.ambientMode;
        var ambient = RenderSettings.ambientLight;
        float ambientIntensity = RenderSettings.ambientIntensity, reflectionIntensity = RenderSettings.reflectionIntensity;
        var reflectionMode = RenderSettings.defaultReflectionMode;
        var skybox = RenderSettings.skybox;
        var fogColor = RenderSettings.fogColor;
        float fogDensity = RenderSettings.fogDensity;
        var settings = Lightmapping.lightingSettings;
        Lightmapping.ClearLightingDataAsset();
        Lightmapping.Clear();
        Lightmapping.lightingDataAsset = null;
        Lightmapping.lightingSettings = settings;
        LightmapSettings.lightmaps = Array.Empty<LightmapData>();
        RenderSettings.ambientMode = ambientMode;
        RenderSettings.ambientLight = ambient;
        RenderSettings.ambientIntensity = ambientIntensity;
        RenderSettings.defaultReflectionMode = reflectionMode;
        RenderSettings.reflectionIntensity = reflectionIntensity;
        RenderSettings.skybox = skybox;
        RenderSettings.fogColor = fogColor;
        RenderSettings.fogDensity = fogDensity;
        settings.bakedGI = false;
        settings.realtimeGI = false;
        EditorUtility.SetDirty(settings);
        var probeGroup = floor.transform.Find("Indoor Light Probes");
        if (probeGroup) UnityEngine.Object.DestroyImmediate(probeGroup.gameObject);
        foreach (var l in lights)
        {
            if (l.lightmapBakeType == LightmapBakeType.Baked) l.lightmapBakeType = LightmapBakeType.Realtime;
            EditorUtility.SetDirty(l);
            PrefabUtility.RecordPrefabInstancePropertyModifications(l);
        }
        foreach (var r in floor.GetComponentsInChildren<MeshRenderer>(true))
        {
            r.receiveGI = ReceiveGI.LightProbes;
            EditorUtility.SetDirty(r);
            PrefabUtility.RecordPrefabInstancePropertyModifications(r);
        }
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        if (LightmapSettings.lightmaps.Length != 0 || LightmapSettings.lightProbes && LightmapSettings.lightProbes.count != 0)
            throw new Exception("Baked ceiling light data was not completely cleared");
        report.AppendLine($"Lights={lights.Length}; realtime no-shadow={lights.Count(l => l.lightmapBakeType == LightmapBakeType.Realtime && l.shadows == LightShadows.None)}; shadow lights={lights.Count(l => l.shadows != LightShadows.None)}; bound panels={binding.Count}; lightmaps={LightmapSettings.lightmaps.Length}; probes={(LightmapSettings.lightProbes ? LightmapSettings.lightProbes.count : 0)}");
        File.WriteAllText("Library/SwitchLightingSetup.txt", report.ToString());
        Debug.Log("SWITCH_LIGHTING_SETUP_OK");
    }
}
#endif
