#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Profiling;
using NightShiftJanitor.Core;
using NightShiftJanitor.Rendering;

public static class LightingSceneSetup
{
    public static void Configure()
    {
        AnalyzeProfiler("Before");
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity", OpenSceneMode.Single);
        var floor = scene.GetRootGameObjects().Single(g => g.name == "tenth_floor_psx_textured_v5");
        var player = UnityEngine.Object.FindFirstObjectByType<PlayerController>();
        var sky = UnityEngine.Object.FindFirstObjectByType<SkyRenderer>();
        var sun = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Single(l => l.type == LightType.Directional);
        var camera = player.GetComponentsInChildren<Camera>(true).Single(c => c.name == "Main Camera");
        var systems = scene.GetRootGameObjects().Single(g => g.name == "------SYSTEMS------");
        var mode = systems.GetComponent<LightingModeController>();
        if (!mode) mode = systems.AddComponent<LightingModeController>();
        var serialized = new SerializedObject(mode);
        serialized.FindProperty("player").objectReferenceValue = player.transform;
        serialized.FindProperty("gameplayCamera").objectReferenceValue = camera;
        serialized.FindProperty("skyRenderer").objectReferenceValue = sky;
        serialized.FindProperty("sun").objectReferenceValue = sun;
        serialized.FindProperty("indoorRoot").objectReferenceValue = floor.transform;
        var outdoors = scene.GetRootGameObjects().Where(g => g.name == "IUH_Campus_Ground_PSX_v2_Dark" || g.name == "Map_X10").ToArray();
        var outdoorRoots = serialized.FindProperty("outdoorRoots");
        outdoorRoots.arraySize = outdoors.Length;
        for (int index = 0; index < outdoors.Length; index++) outdoorRoots.GetArrayElementAtIndex(index).objectReferenceValue = outdoors[index].transform;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        var skySettings = new SerializedObject(sky);
        skySettings.FindProperty("driveEnvironmentLighting").boolValue = true;
        skySettings.FindProperty("environmentUpdateInterval").floatValue = 1f;
        skySettings.FindProperty("outdoorReflectionIntensity").floatValue = 1f;
        skySettings.ApplyModifiedPropertiesWithoutUndo();
        var sunset = AssetDatabase.LoadAssetAtPath<SkyPresetData>("Assets/_Project/Settings/TimeShiftSystem/Skyboxes/SkyPreset_Sunset.asset");
        sun.intensity = sunset.sunIntensity;
        sun.color = sunset.sunColor;
        var angle = sun.transform.eulerAngles; angle.x = sunset.sunRotationX; sun.transform.eulerAngles = angle;
        RenderSettings.ambientMode = AmbientMode.Skybox;
        RenderSettings.ambientIntensity = 1f;
        RenderSettings.ambientLight = sunset.ambientColor;
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
        RenderSettings.reflectionIntensity = 1f;
        EditorUtility.SetDirty(sun);
        PrefabUtility.RecordPrefabInstancePropertyModifications(sun);
        PrefabUtility.RecordPrefabInstancePropertyModifications(sun.transform);

        int removedGi = 0;
        foreach (var r in scene.GetRootGameObjects().Where(g => g != floor).SelectMany(g => g.GetComponentsInChildren<MeshRenderer>(true)))
        {
            var flags = GameObjectUtility.GetStaticEditorFlags(r.gameObject);
            if ((flags & StaticEditorFlags.ContributeGI) != 0)
            {
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, flags & ~StaticEditorFlags.ContributeGI);
                PrefabUtility.RecordPrefabInstancePropertyModifications(r.gameObject);
                removedGi++;
            }
        }
        var lights = floor.GetComponentsInChildren<Light>(true);
        if (lights.Length != 153 || lights.Count(l => l.shadows != LightShadows.None) != 5) throw new Exception("Unexpected ceiling-light shadow configuration");
        foreach (var l in lights)
        {
            l.intensity = 2.25f;
            EditorUtility.SetDirty(l);
            PrefabUtility.RecordPrefabInstancePropertyModifications(l);
        }
        foreach (var bounce in UnityEngine.Object.FindObjectsByType<CeilingBounceLighting>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            // The validated lightmaps now contain the ceiling's bounce lighting; don't generate duplicate runtime fill lights.
            bounce.enabled = false;
            EditorUtility.SetDirty(bounce);
        }
        var probesTransform = floor.transform.Find("Indoor Light Probes");
        var probes = probesTransform ? probesTransform.GetComponent<LightProbeGroup>() : null;
        if (!probes)
        {
            var probesObject = new GameObject("Indoor Light Probes");
            probesObject.transform.SetParent(floor.transform, false);
            probes = probesObject.AddComponent<LightProbeGroup>();
        }
        var positions = new System.Collections.Generic.List<Vector3>();
        Physics.SyncTransforms();
        foreach (var l in lights)
        {
            var origin = l.transform.position + Vector3.down * 0.1f;
            float floorY = Physics.Raycast(origin, Vector3.down, out var hit, 10f, ~0, QueryTriggerInteraction.Ignore) ? hit.point.y : 4.45f;
            foreach (float height in new[] { 0.5f, 1.5f, 2.7f })
            {
                var position = new Vector3(origin.x, floorY + height, origin.z);
                if (position.y >= l.transform.position.y - 0.15f) continue;
                positions.Add(probes.transform.InverseTransformPoint(position));
            }
        }
        probes.probePositions = positions.Distinct().ToArray();
        EditorUtility.SetDirty(probes);
        int probesChanged = 0;
        foreach (var probe in UnityEngine.Object.FindObjectsByType<ReflectionProbe>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (probe.mode == ReflectionProbeMode.Realtime && probe.refreshMode == ReflectionProbeRefreshMode.EveryFrame)
            {
                probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
                EditorUtility.SetDirty(probe);
                PrefabUtility.RecordPrefabInstancePropertyModifications(probe);
                probesChanged++;
            }
        var settings = Lightmapping.lightingSettings;
        settings.lightmapResolution = 20f;
        settings.bakedGI = true;
        EditorUtility.SetDirty(settings);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        File.WriteAllText("Library/LightingSetup.txt", $"Ceiling intensity 0.8 -> 2.25; probe positions {probes.probePositions.Length}; outside GI flags removed {removedGi}; reflection probes changed {probesChanged}; fixed shadow lights 5.\n");
        Debug.Log("LIGHTING_MODE_SCENE_CONFIGURED");
    }

    public static void ConfigureAndBake()
    {
        Configure();
        IndoorShadowBake.Bake();
    }

    public static void AnalyzeBefore() => AnalyzeProfiler("Before");
    public static void AnalyzeAfter() => AnalyzeProfiler("After");
    static void AnalyzeProfiler(string label)
    {
        var filename = Path.GetFullPath($"Library/Lighting{label}Profiler.raw");
        if (!File.Exists(filename)) return;
        Profiler.enabled = false;
        ProfilerDriver.LoadProfile(filename, false);
        var report = new StringBuilder($"Loaded Profiler frames {ProfilerDriver.firstFrameIndex}..{ProfilerDriver.lastFrameIndex}\n");
        var totals = new System.Collections.Generic.Dictionary<string, double>();
        int samples = 0;
        int start = Math.Max(ProfilerDriver.firstFrameIndex, ProfilerDriver.lastFrameIndex - 280);
        for (int frame = start; frame <= ProfilerDriver.lastFrameIndex; frame += 10)
        {
            using (var view = ProfilerDriver.GetRawFrameDataView(frame, 0))
            {
                if (!view.valid) continue;
                samples++;
                for (int i = 0; i < view.sampleCount; i++)
                {
                    double time = view.GetSampleTimeMs(i);
                    int index = i + 1;
                    for (int child = 0; child < view.GetSampleChildrenCount(i); child++)
                    {
                        time -= view.GetSampleTimeMs(index);
                        index += 1 + view.GetSampleChildrenCountRecursive(index);
                    }
                    if (time < 0.005) continue;
                    string name = view.GetSampleName(i);
                    totals[name] = (totals.TryGetValue(name, out var previous) ? previous : 0) + time;
                }
            }
        }
        report.AppendLine("Main-thread self time, sampled frames=" + samples);
        foreach (var pair in totals.OrderByDescending(p => p.Value).Take(35)) report.AppendLine($"{pair.Key}: {pair.Value / Math.Max(1, samples):F4} ms");
        File.WriteAllText($"Library/Lighting{label}ProfilerAnalysis.txt", report.ToString());
    }
}
#endif
