#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class IndoorShadowBake
{
    const string ScenePath = "Assets/Scenes/MainScene.unity";
    const string FloorName = "tenth_floor_psx_textured_v5";
    const string BakeFolder = "Assets/_Project/Settings/MainSceneLighting";
    static string ObjectPath(Transform t) => t.parent ? ObjectPath(t.parent) + "/" + t.name : t.name;
    static void SetShadowResolution(Light light)
    {
        // Match URP's Light Inspector: the C# enum setter rejects custom integer resolutions.
        var serialized = new SerializedObject(light);
        serialized.FindProperty("m_Shadows.m_Resolution").intValue = 256;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    public static void Audit()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var floor = scene.GetRootGameObjects().Single(g => g.name == FloorName);
        var report = new StringBuilder();
        report.AppendLine("Graphics device: " + SystemInfo.graphicsDeviceType + " " + SystemInfo.graphicsDeviceName);
        foreach (var t in UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (t.name.IndexOf("spawn", StringComparison.OrdinalIgnoreCase) >= 0 || t.name.IndexOf("anchor", StringComparison.OrdinalIgnoreCase) >= 0 || t.name.Contains("PlayerHolder") || t.name.Contains("Elevator"))
                report.AppendLine($"ANCHOR {ObjectPath(t)} | {t.position:F3}");
        foreach (var l in floor.GetComponentsInChildren<Light>(true))
            report.AppendLine($"LIGHT {ObjectPath(l.transform)} | {l.transform.position:F3}");
        foreach (var r in floor.GetComponentsInChildren<MeshRenderer>(true))
            if (r.sharedMaterials.Any(m => m && (m.name.Contains("Unique") || m.name.Contains("Ceiling") || m.name.Contains("Lamp"))) || r.name.Contains("cupboard"))
                report.AppendLine($"MESH {ObjectPath(r.transform)} | static={GameObjectUtility.GetStaticEditorFlags(r.gameObject)} | uv2={r.GetComponent<MeshFilter>()?.sharedMesh?.uv2.Length} | {r.bounds}");
        foreach (var m in typeof(Lightmapping).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).Where(m => m.Name.IndexOf("path", StringComparison.OrdinalIgnoreCase) >= 0 || m.Name.Contains("LightingData")))
            report.AppendLine("API " + m);
        File.WriteAllText("Library/IndoorShadowAudit.txt", report.ToString());
        Debug.Log("INDOOR_SHADOW_AUDIT_OK");
    }

    // Bake-only light shadows must be enabled during generation, then disabled after their shadows are stored.
    [MenuItem("Tools/Lighting/Bake Floor 10 Shadows")]
    public static void Bake()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var importer = (ModelImporter)AssetImporter.GetAtPath("Assets/_Project/Prefabs/Buildings/tenthfloor/tenth_floor_psx_textured_v5.fbx");
        if (!importer.generateSecondaryUV)
        {
            importer.generateSecondaryUV = true;
            importer.SaveAndReimport();
        }
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var floor = scene.GetRootGameObjects().Single(g => g.name == FloorName);
        var lights = floor.GetComponentsInChildren<Light>(true);
        if (lights.Length != 153) throw new Exception("Unexpected indoor light count");
        if (!lights.Any(l => l.lightmapBakeType == LightmapBakeType.Baked))
        {
            Debug.Log("Ceiling lights use realtime switches. Ceiling-light baking is disabled to preserve their on/off behavior.");
            return;
        }
        // Preserve the current five shadow lights across rebakes; do not select a sixth candidate again.
        var selected = lights.Where(l => l.shadows != LightShadows.None && l.lightmapBakeType != LightmapBakeType.Baked).ToArray();
        if (selected.Length != 5) throw new Exception("Expected the existing five shadow lights");
        var report = new StringBuilder("REALTIME_SHADOW_LIGHTS\n");
        foreach (var l in lights)
        {
            bool realtime = selected.Contains(l);
            l.lightmapBakeType = realtime ? LightmapBakeType.Mixed : LightmapBakeType.Baked;
            // Bake with occlusion enabled; the baked-only lights are set to No Shadows after generation.
            l.shadows = LightShadows.Soft;
            if (realtime)
            {
                var data = l.GetComponent<UniversalAdditionalLightData>();
                if (!data) data = l.gameObject.AddComponent<UniversalAdditionalLightData>();
                var serialized = new SerializedObject(data);
                serialized.FindProperty("m_AdditionalLightsShadowResolutionTier").intValue = -1;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                // URP stores custom additional-light resolution in Light.shadowResolution, not shadowCustomResolution.
                SetShadowResolution(l);
                PrefabUtility.RecordPrefabInstancePropertyModifications(data);
                report.AppendLine(ObjectPath(l.transform));
            }
            EditorUtility.SetDirty(l);
            PrefabUtility.RecordPrefabInstancePropertyModifications(l);
        }

        int staticCount = 0;
        foreach (var r in floor.GetComponentsInChildren<MeshRenderer>(true))
        {
            var n = r.name.ToLowerInvariant();
            bool structure = n.Contains("floor") || n.Contains("ceiling") || n.Contains("wall") || n.Contains("shelf") || n.Contains("shelves") || n.Contains("cupboard") || n.Contains("cabinet")
                || r.sharedMaterials.Any(m => m && (m.name.Contains("Unique_Wall") || m.name.Contains("Unique_Green_Floor") || m.name.Contains("Ceiling_Grid") || m.name.StartsWith("T10_CeilingPanel_")));
            if (structure && !n.Contains("fan") && !n.Contains("door") && !r.GetComponentInParent<Rigidbody>() && !r.GetComponentInParent<Animator>())
            {
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, (StaticEditorFlags)(-1));
                r.receiveGI = ReceiveGI.Lightmaps;
                PrefabUtility.RecordPrefabInstancePropertyModifications(r.gameObject);
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                staticCount++;
            }
        }
        var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
        var pipelineSettings = new SerializedObject(pipeline);
        pipelineSettings.FindProperty("m_AdditionalLightsRenderingMode").intValue = 1;
        pipelineSettings.FindProperty("m_AdditionalLightsPerObjectLimit").intValue = 4;
        pipelineSettings.FindProperty("m_AdditionalLightShadowsSupported").boolValue = true;
        pipelineSettings.FindProperty("m_AdditionalLightsShadowmapResolution").intValue = 2048;
        pipelineSettings.FindProperty("m_ShadowDistance").floatValue = 20f;
        pipelineSettings.ApplyModifiedPropertiesWithoutUndo();
        var renderer = new SerializedObject(AssetDatabase.LoadAssetAtPath<UniversalRendererData>("Assets/Settings/PC_Renderer.asset"));
        renderer.FindProperty("m_RenderingMode").intValue = (int)RenderingMode.ForwardPlus;
        renderer.ApplyModifiedPropertiesWithoutUndo();

        if (!AssetDatabase.IsValidFolder(BakeFolder)) AssetDatabase.CreateFolder("Assets/_Project/Settings", "MainSceneLighting");
        var settings = AssetDatabase.LoadAssetAtPath<LightingSettings>(BakeFolder + "/IndoorLightingSettings.asset");
        if (!settings)
        {
            settings = new LightingSettings();
            AssetDatabase.CreateAsset(settings, BakeFolder + "/IndoorLightingSettings.asset");
        }
        settings.bakedGI = true;
        settings.realtimeGI = false;
        settings.lightmapper = LightingSettings.Lightmapper.ProgressiveGPU;
        settings.mixedBakeMode = MixedLightingMode.Shadowmask;
        settings.lightmapResolution = 20f;
        settings.lightmapMaxSize = 2048;
        settings.directSampleCount = 64;
        settings.indirectSampleCount = 128;
        settings.environmentSampleCount = 64;
        settings.maxBounces = 2;
        Lightmapping.lightingSettings = settings;
        if (!Lightmapping.lightingDataAsset || !AssetDatabase.GetAssetPath(Lightmapping.lightingDataAsset).StartsWith("Assets/_Project/"))
        {
            var data = new LightingDataAsset(scene);
            AssetDatabase.CreateAsset(data, BakeFolder + "/IndoorLightingData.asset");
            Lightmapping.lightingDataAsset = data;
        }
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();

        var disabled = scene.GetRootGameObjects().Where(g => g != floor && g.activeSelf).ToArray();
        foreach (var g in disabled) g.SetActive(false);
        // Bake against the indoor environment, regardless of the current sunset-to-night sky state.
        var originalAmbientMode = RenderSettings.ambientMode;
        var originalAmbient = RenderSettings.ambientLight;
        var originalAmbientIntensity = RenderSettings.ambientIntensity;
        var originalReflectionMode = RenderSettings.defaultReflectionMode;
        var originalReflection = RenderSettings.reflectionIntensity;
        var originalSkybox = RenderSettings.skybox;
        var sun = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Light>(true)).FirstOrDefault(l => l.type == LightType.Directional);
        float originalSun = sun ? sun.intensity : 0f;
        if (sun) sun.intensity = 0f;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.14f, 0.15f, 0.18f);
        RenderSettings.ambientIntensity = 1f;
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
        RenderSettings.reflectionIntensity = 0.03f;
        RenderSettings.skybox = null;
        bool baked = false;
        try
        {
            Debug.Log("INDOOR_BAKE_STARTED");
            baked = Lightmapping.Bake();
        }
        finally
        {
            foreach (var g in disabled) g.SetActive(true);
            RenderSettings.ambientMode = originalAmbientMode;
            RenderSettings.ambientLight = originalAmbient;
            RenderSettings.ambientIntensity = originalAmbientIntensity;
            RenderSettings.defaultReflectionMode = originalReflectionMode;
            RenderSettings.reflectionIntensity = originalReflection;
            RenderSettings.skybox = originalSkybox;
            if (sun) sun.intensity = originalSun;
        }
        if (!baked || LightmapSettings.lightmaps.Length == 0) throw new Exception("Indoor lighting bake did not produce lightmaps");
        foreach (var l in lights.Where(l => !selected.Contains(l)))
        {
            l.shadows = LightShadows.None;
            EditorUtility.SetDirty(l);
            PrefabUtility.RecordPrefabInstancePropertyModifications(l);
        }
        // Keep every generated lighting artifact under the project-owned root.
        var assets = AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(Lightmapping.lightingDataAsset), true)
            .Where(p => p.StartsWith("Assets/Scenes/MainScene/") && (p.EndsWith(".exr") || p.EndsWith(".png") || p.EndsWith("LightingData.asset"))).ToArray();
        foreach (var asset in assets)
        {
            var error = AssetDatabase.MoveAsset(asset, BakeFolder + "/" + Path.GetFileName(asset));
            if (!string.IsNullOrEmpty(error)) throw new Exception(error);
        }
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        report.AppendLine($"Realtime shadow lights: {selected.Length}; baked-only No Shadows lights: {lights.Length - selected.Length}; Static+Contribute GI renderers: {staticCount}; lightmaps: {LightmapSettings.lightmaps.Length}");
        File.WriteAllText("Library/IndoorShadowResult.txt", report.ToString());
        Debug.Log("INDOOR_BAKE_COMPLETED");
        FinalizeAndVerify();
    }

    public static void FinalizeAndVerify()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var floor = scene.GetRootGameObjects().Single(g => g.name == FloorName);
        var lights = floor.GetComponentsInChildren<Light>(true);
        var outputs = new StringBuilder();
        foreach (var l in lights.Where(l => l.lightmapBakeType == LightmapBakeType.Mixed))
        {
            SetShadowResolution(l);
            l.shadowCustomResolution = -1;
            EditorUtility.SetDirty(l);
            PrefabUtility.RecordPrefabInstancePropertyModifications(l);
            outputs.AppendLine($"{ObjectPath(l.transform)} | bakedOutput={l.bakingOutput.lightmapBakeType} | baked={l.bakingOutput.isBaked} | channel={l.bakingOutput.occlusionMaskChannel}");
            // Shadowmask has four channels. Keep any lights the baker converted fully to baked out of the runtime budget.
            if (l.bakingOutput.isBaked && l.bakingOutput.lightmapBakeType == LightmapBakeType.Baked)
            {
                l.lightmapBakeType = LightmapBakeType.Baked;
                l.shadows = LightShadows.None;
                EditorUtility.SetDirty(l);
                PrefabUtility.RecordPrefabInstancePropertyModifications(l);
            }
        }
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        var active = lights.Where(l => l.shadows != LightShadows.None && l.lightmapBakeType != LightmapBakeType.Baked).ToArray();
        File.AppendAllText("Library/IndoorShadowResult.txt", "\nBAKED OUTPUTS\n" + outputs + "\nFINAL REALTIME SHADOW LIGHTS\n" + string.Join("\n", active.Select(l => ObjectPath(l.transform))) + $"\nFinal realtime shadow count: {active.Length}\n");
        VerifyAndRender();
    }

    public static void VerifyAndRender()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var floor = scene.GetRootGameObjects().Single(g => g.name == FloorName);
        var lights = floor.GetComponentsInChildren<Light>(true);
        int shadowCount = lights.Count(l => l.shadows != LightShadows.None && l.lightmapBakeType != LightmapBakeType.Baked);
        if (shadowCount < 4 || shadowCount > 6
            || lights.Count(l => l.shadows == LightShadows.None && l.lightmapBakeType == LightmapBakeType.Baked) != 153 - shadowCount
            || LightmapSettings.lightmaps.Length == 0) throw new Exception("Saved indoor lighting verification failed");
        var lightmapped = floor.GetComponentsInChildren<MeshRenderer>(true).Count(r => r.lightmapIndex >= 0 && r.lightmapIndex < LightmapSettings.lightmaps.Length);
        File.AppendAllText("Library/IndoorShadowResult.txt", $"Lightmapped renderers after reload: {lightmapped}; lightmaps: {LightmapSettings.lightmaps.Length}\n");
        Debug.Log("INDOOR_FRESH_RENDER_CHECK_BEGIN");
        var warnings = new System.Collections.Generic.List<string>();
        Application.LogCallback callback = (message, stack, type) => { if (type == LogType.Warning || type == LogType.Error || type == LogType.Exception) warnings.Add(message); };
        Application.logMessageReceived += callback;
        var cameraObject = new GameObject("Temporary indoor shadow verification camera");
        var camera = cameraObject.AddComponent<Camera>();
        camera.enabled = false;
        camera.fieldOfView = 75f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 100f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        var additional = cameraObject.AddComponent<UniversalAdditionalCameraData>();
        additional.renderShadows = true;
        var target = new RenderTexture(960, 540, 24);
        camera.targetTexture = target;
        var positions = new[] { new Vector3(-604.8f, 6.1f, -172f), new Vector3(-588f, 6.1f, -172f), new Vector3(-565f, 6.1f, -210.4f), new Vector3(-605f, 6.1f, -237f) };
        var looks = new[] { Vector3.back, Vector3.back, Vector3.left, Vector3.forward };
        try
        {
            for (int index = 0; index < positions.Length; index++)
            {
                camera.transform.SetPositionAndRotation(positions[index], Quaternion.LookRotation(looks[index]));
                for (int frame = 0; frame < 3; frame++) camera.Render();
                RenderTexture.active = target;
                var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                File.WriteAllBytes($"Library/IndoorShadowView{index}.png", image.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(image);
            }
        }
        finally
        {
            RenderTexture.active = null;
            camera.targetTexture = null;
            target.Release();
            UnityEngine.Object.DestroyImmediate(target);
            UnityEngine.Object.DestroyImmediate(cameraObject);
            Application.logMessageReceived -= callback;
        }
        File.WriteAllText("Library/IndoorShadowRenderWarnings.txt", string.Join("\n\n", warnings.Distinct()));
        Debug.Log("INDOOR_SHADOW_VERIFY_RENDER_OK");
    }
}
#endif
