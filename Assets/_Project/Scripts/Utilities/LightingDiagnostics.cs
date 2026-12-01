#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Rendering;
using NightShiftJanitor.Gameplay;

[InitializeOnLoad]
public static class LightingDiagnostics
{
    const string RunKey = "LightingDiagnostics.Run";
    static int stage = -1, frames, lastFrame = -1;
    static double started, dt, batches, casters;
    static Camera camera;
    static PlayerController player;
    static RenderTexture target;
    static EditorWindow gameView;
    static readonly Dictionary<string, double> markers = new Dictionary<string, double>();
    static int markerFrames;
    static readonly string[] stages = { "Outdoors", "Indoors", "IndoorsMirrorOff", "IndoorsBounceOff", "IndoorsPostOff", "OutdoorsNight" };
    static readonly Dictionary<Behaviour, bool> behaviourStates = new Dictionary<Behaviour, bool>();
    static readonly Dictionary<GameObject, bool> rootStates = new Dictionary<GameObject, bool>();
    static readonly FrameTiming[] timings = new FrameTiming[1];
    static double gpu, cpu;
    static int timingSamples;

    static LightingDiagnostics()
    {
        Application.logMessageReceived += (message, stack, type) =>
        {
            string label = SessionState.GetString(RunKey, "");
            if (label != "" && (type == LogType.Warning || type == LogType.Error || type == LogType.Exception))
                File.AppendAllText($"Library/Lighting{label}Warnings.txt", type + ": " + message + "\n");
        };
        EditorApplication.update += Tick;
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetString(RunKey, "") != "") started = EditorApplication.timeSinceStartup;
            if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetString(RunKey, "") != "")
            {
                SessionState.SetString(RunKey, "");
                EditorApplication.delayCall += () => EditorApplication.Exit(0);
            }
        };
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void ProtectSaves()
    {
        if (SessionState.GetString(RunKey, "") == "") return;
        typeof(SaveManager).GetField("saveService", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, new MemorySaves());
    }
    sealed class MemorySaves : ISaveService
    {
        readonly Dictionary<string, string> data = new Dictionary<string, string>();
        public void Save(string id, string json) => data[id] = json;
        public string Load(string id) => data.TryGetValue(id, out var value) ? value : null;
        public string[] ListSaveIds() => data.Keys.ToArray();
        public bool Exists(string id) => data.ContainsKey(id);
        public long GetLastWriteTimeUtcTicks(string id) => DateTime.UtcNow.Ticks;
        public void Delete(string id) => data.Remove(id);
    }
    static string PathOf(Transform t) => t.parent ? PathOf(t.parent) + "/" + t.name : t.name;
    public static void Before() => StartRun("Before");
    public static void After() => StartRun("After");
    public static void Settled() => StartRun("Settled");
    public static void SwitchBefore() => StartRun("SwitchBefore");
    public static void SwitchAfter() => StartRun("SwitchAfter");
    static bool IsSwitchRun => SessionState.GetString(RunKey, "").StartsWith("Switch");
    static string[] StageNames => IsSwitchRun
        ? SessionState.GetString(RunKey, "") == "SwitchBefore"
            ? new[] { "CorridorOn", "ClassroomOn" }
            : new[] { "CorridorOn", "ClassroomOn", "ClassroomOff", "CorridorOff", "AllOff", "ClassroomRestored", "CorridorRestored" }
        : stages;
    static bool IsSettled => SessionState.GetString(RunKey, "") == "Settled";
    static int WarmupFrames => IsSwitchRun ? 180 : IsSettled ? 300 : 90;
    static int SampleFrames => IsSwitchRun ? 300 : IsSettled ? 600 : 180;
    static void StartRun(string label)
    {
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity", OpenSceneMode.Single);
        var report = new StringBuilder();
        report.AppendLine("GPU " + SystemInfo.graphicsDeviceName);
        report.AppendLine("LIGHTMAPS " + LightmapSettings.lightmaps.Length + " DATA " + AssetDatabase.GetAssetPath(Lightmapping.lightingDataAsset));
        foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            report.AppendLine($"CAMERA {PathOf(c.transform)} | enabled={c.enabled}, active={c.gameObject.activeInHierarchy}, target={(c.targetTexture ? c.targetTexture.name + " " + c.targetTexture.width + "x" + c.targetTexture.height : "screen")}, pos={c.transform.position}, forward={c.transform.forward}");
        foreach (var probe in UnityEngine.Object.FindObjectsByType<ReflectionProbe>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            report.AppendLine($"REFLECTION {PathOf(probe.transform)} | {probe.mode} {probe.refreshMode} {probe.resolution} enabled={probe.enabled}");
        foreach (var volume in UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            report.AppendLine($"VOLUME {PathOf(volume.transform)} enabled={volume.enabled} active={volume.gameObject.activeInHierarchy} weight={volume.weight} priority={volume.priority} global={volume.isGlobal} profile={AssetDatabase.GetAssetPath(volume.sharedProfile)}");
            if (!volume.sharedProfile) continue;
            foreach (var component in volume.sharedProfile.components)
            {
                report.AppendLine("  " + component.GetType().Name + " active=" + component.active);
                foreach (var field in component.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                    if (field.GetValue(component) is VolumeParameter parameter)
                        report.AppendLine("    " + field.Name + "=" + parameter.GetType().GetProperty("value")?.GetValue(parameter) + " override=" + parameter.overrideState);
            }
        }
        var roots = scene.GetRootGameObjects();
        foreach (var rootObject in roots)
        {
            int gi = rootObject.GetComponentsInChildren<MeshRenderer>(true).Count(r => (GameObjectUtility.GetStaticEditorFlags(r.gameObject) & StaticEditorFlags.ContributeGI) != 0);
            int bound = rootObject.GetComponentsInChildren<MeshRenderer>(true).Count(r => r.lightmapIndex >= 0 && r.lightmapIndex < LightmapSettings.lightmaps.Length);
            report.AppendLine($"ROOT {rootObject.name}: GI={gi}, lightmapped={bound}, active={rootObject.activeSelf}");
        }
        File.WriteAllText($"Library/Lighting{label}Audit.txt", report.ToString());
        File.WriteAllText($"Library/Lighting{label}Profile.txt", $"Controlled Editor Play Mode, 1280x720 offscreen gameplay camera, VSync off. Switch runs use 180 warm-up and 300 measured frames per view; settled runs 300/600; other runs 90/180.\n");
        File.WriteAllText($"Library/Lighting{label}Warnings.txt", "");
        SessionState.SetString(RunKey, label);
        Profiler.logFile = Path.GetFullPath($"Library/Lighting{label}Profiler.raw");
        Profiler.enableBinaryLog = true;
        Profiler.enabled = true;
        gameView = EditorWindow.GetWindow(typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView"));
        EditorApplication.isPlaying = true;
    }
    static void Tick()
    {
        if (SessionState.GetString(RunKey, "") == "" || !EditorApplication.isPlaying || EditorApplication.isCompiling) return;
        EditorApplication.QueuePlayerLoopUpdate();
        if (gameView) gameView.Repaint();
        if (EditorApplication.timeSinceStartup - started < 5) return;
        try
        {
            if (stage < 0)
            {
                player = UnityEngine.Object.FindFirstObjectByType<PlayerController>();
                var bootstrap = UnityEngine.Object.FindFirstObjectByType<DayBootstrapper>();
                typeof(DayBootstrapper).GetMethod("EnterGameplay", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(bootstrap, new object[] { false });
                player.enabled = false;
                camera = player.GetComponentsInChildren<Camera>(true).First(c => c.name == "Main Camera");
                target = new RenderTexture(1280, 720, 24);
                camera.targetTexture = target;
                camera.enabled = true;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = -1;
                foreach (var b in UnityEngine.Object.FindObjectsByType<Behaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if ((b is Camera c && c != camera) || b is CeilingBounceLighting || b is Volume) behaviourStates[b] = b.enabled;
                foreach (var rootObject in camera.gameObject.scene.GetRootGameObjects())
                    if (rootObject.name == "IUH_Campus_Ground_PSX_v2_Dark") rootStates[rootObject] = rootObject.activeSelf;
                DumpRuntime();
                ChangeStage(0);
            }
            if (lastFrame == Time.frameCount) return;
            lastFrame = Time.frameCount;
            frames++;
            FrameTimingManager.CaptureFrameTimings();
            if (frames > WarmupFrames)
            {
                dt += Time.unscaledDeltaTime;
                batches += Stat("batches");
                casters += Stat("shadowCasters");
                if (FrameTimingManager.GetLatestTimings(1, timings) > 0 && timings[0].gpuFrameTime > 0)
                {
                    gpu += timings[0].gpuFrameTime;
                    cpu += timings[0].cpuFrameTime;
                    timingSamples++;
                }
                if (frames % 10 == 0) ReadProfiler();
            }
            if (frames < WarmupFrames + SampleFrames) return;
            SaveStage();
            if (stage + 1 < (IsSwitchRun ? StageNames.Length : IsSettled ? 2 : SessionState.GetString(RunKey, "") == "After" ? stages.Length : stages.Length - 1)) ChangeStage(stage + 1);
            else
            {
                Profiler.enabled = false;
                Profiler.enableBinaryLog = false;
                camera.targetTexture = null;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
                EditorApplication.isPlaying = false;
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            File.AppendAllText("Library/LightingDiagnosticsErrors.txt", e + "\n");
            SessionState.SetString(RunKey, "");
            EditorApplication.Exit(1);
        }
    }
    static void ChangeStage(int value)
    {
        stage = value; frames = 0; dt = batches = casters = gpu = cpu = 0; timingSamples = markerFrames = 0; markers.Clear();
        foreach (var pair in behaviourStates) if (pair.Key) pair.Key.enabled = pair.Value;
        foreach (var pair in rootStates) if (pair.Key) pair.Key.SetActive(pair.Value);
        bool indoors = IsSwitchRun || stage != 0 && stage != 5;
        var controller = player.GetComponent<CharacterController>();
        bool wasEnabled = controller.enabled;
        controller.enabled = false;
        player.transform.position = indoors ? new Vector3(-604.8f, 4.65f, -172f) : new Vector3(45.3f, 0.9f, 24.14f);
        if (IsSwitchRun && StageNames[stage].StartsWith("Classroom")) player.transform.position = new Vector3(-586.8f, 4.65f, -172f);
        player.transform.rotation = Quaternion.identity;
        controller.enabled = wasEnabled;
        camera.transform.rotation = Quaternion.LookRotation(indoors ? Vector3.back : new Vector3(-1, 0, 0.3f));
        Physics.SyncTransforms();
        LightingModeController.NotifyTeleported(player.transform);
        if (IsSwitchRun)
        {
            var floor = camera.gameObject.scene.GetRootGameObjects().Single(g => g.name == "tenth_floor_psx_textured_v5");
            var switches = floor.GetComponentsInChildren<LightSwitchInteract>(true);
            foreach (var lightSwitch in switches)
            {
                lightSwitch.SetPowerCut(false);
                lightSwitch.SetTemporaryPowerCut(false);
                lightSwitch.SetSmillyBlackout(false);
                lightSwitch.SetLights(true);
            }
            if (StageNames[stage] == "ClassroomOff") switches.Single(s => s.name == "Bottom_B Switch").SetLights(false);
            if (StageNames[stage] == "CorridorOff")
            {
                var main = floor.GetComponentsInChildren<Light>(true).Single(l => l.name == "T10_Corridor_LED_Main Light");
                switches.Single(s => s.ControlsLight(main)).SetLights(false);
            }
            if (StageNames[stage] == "AllOff") foreach (var lightSwitch in switches) lightSwitch.SetLights(false);
        }
        else if (SessionState.GetString(RunKey, "") == "After")
        {
            var sky = UnityEngine.Object.FindFirstObjectByType<SkyRenderer>();
            if (stage == 1) sky.ApplyTimeBlend(SkyPreset.SUNSET, SkyPreset.NIGHT, 0.5f);
            if (stage == 5) sky.ApplyTimeBlend(SkyPreset.SUNSET, SkyPreset.NIGHT, 1f);
        }
        if (!IsSwitchRun && stage == 2)
            foreach (var pair in behaviourStates) if (pair.Key is Camera c && c.targetTexture) c.enabled = false;
        if (!IsSwitchRun && stage == 3)
            foreach (var pair in behaviourStates) if (pair.Key is CeilingBounceLighting b) b.enabled = false;
        if (!IsSwitchRun && stage == 4)
            foreach (var pair in behaviourStates) if (pair.Key is Volume v) v.enabled = false;
        Debug.Log("LIGHTING_PROFILE_STAGE " + StageNames[stage]);
    }
    static double Stat(string property)
    {
        var p = typeof(UnityStats).GetProperty(property, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        return p != null ? Convert.ToDouble(p.GetValue(null)) : -1;
    }
    static void ReadProfiler()
    {
        using (var view = ProfilerDriver.GetRawFrameDataView(ProfilerDriver.lastFrameIndex - 1, 0))
        {
            if (!view.valid) return;
            markerFrames++;
            for (int index = 0; index < view.sampleCount; index++)
            {
                string name = view.GetSampleName(index);
                double ms = view.GetSampleTimeMs(index);
                if (ms < 0.02) continue;
                markers[name] = (markers.TryGetValue(name, out var previous) ? previous : 0) + ms;
            }
        }
    }
    static void SaveStage()
    {
        string label = SessionState.GetString(RunKey, "");
        var output = new StringBuilder($"\n{StageNames[stage]}: FPS={SampleFrames / dt:F2}; frame_ms={dt * 1000 / SampleFrames:F3}; batches={batches / SampleFrames:F1}; shadow_casters={casters / SampleFrames:F1}; CPU_timing_ms={(timingSamples > 0 ? cpu / timingSamples : -1):F3}; GPU_timing_ms={(timingSamples > 0 ? gpu / timingSamples : -1):F3}\n");
        foreach (var pair in markers.OrderByDescending(p => p.Value).Take(24)) output.AppendLine($"  {pair.Key}: {pair.Value / Math.Max(1, markerFrames):F3} ms inclusive");
        var sun = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).First(l => l.type == LightType.Directional);
        output.AppendLine($"  Lighting: sun={sun.intensity:F3}; ambient={RenderSettings.ambientMode} {RenderSettings.ambientLight}; reflections={RenderSettings.defaultReflectionMode} {RenderSettings.reflectionIntensity:F3}; farClip={camera.farClipPlane}; probes={(LightmapSettings.lightProbes ? LightmapSettings.lightProbes.count : 0)}");
        if (IsSwitchRun)
        {
            var floor = camera.gameObject.scene.GetRootGameObjects().Single(g => g.name == "tenth_floor_psx_textured_v5");
            output.AppendLine($"  Ceiling lights ON={floor.GetComponentsInChildren<Light>(true).Count(l => l.isActiveAndEnabled && l.intensity > 0.001f)}; lightmaps={LightmapSettings.lightmaps.Length}");
        }
        File.AppendAllText($"Library/Lighting{label}Profile.txt", output.ToString());
        RenderTexture.active = target;
        var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); image.Apply();
        File.WriteAllBytes($"Library/Lighting{label}{StageNames[stage]}.png", image.EncodeToPNG());
        RenderTexture.active = null;
        UnityEngine.Object.DestroyImmediate(image);
    }
    static void DumpRuntime()
    {
        var text = new StringBuilder("PLAY MODE LIGHTING BINDINGS\n");
        text.AppendLine("Lightmaps=" + LightmapSettings.lightmaps.Length + " probes=" + (LightmapSettings.lightProbes ? LightmapSettings.lightProbes.count : 0));
        foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            text.AppendLine($"CAMERA {PathOf(c.transform)} enabled={c.enabled} active={c.gameObject.activeInHierarchy} target={(c.targetTexture ? c.targetTexture.name + " " + c.targetTexture.width + "x" + c.targetTexture.height : "screen")}");
        foreach (var rootObject in camera.gameObject.scene.GetRootGameObjects())
        {
            int bound = rootObject.GetComponentsInChildren<MeshRenderer>(true).Count(r => r.lightmapIndex >= 0 && r.lightmapIndex < LightmapSettings.lightmaps.Length);
            text.AppendLine($"ROOT {rootObject.name} lightmapped={bound}");
        }
        text.AppendLine("Active lights=" + UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Count(l => l.enabled));
        File.WriteAllText($"Library/Lighting{SessionState.GetString(RunKey, "")}Runtime.txt", text.ToString());
    }
}
#endif
