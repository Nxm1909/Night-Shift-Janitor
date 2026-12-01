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
using UnityEngine.Rendering.Universal;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Save;
using System.Collections.Generic;

public static class JumpscareDiagnostics
{
    const string RunKey = "NSJ.JumpscareDiagnostics";
    static SmillyFirstEntryEncounter encounter;
    static Camera camera;
    static GameObject monster;
    static RenderTexture target;
    static int stage = -1, frame, previousFrame = -1;
    static double started;
    static EditorWindow gameView;
    static readonly string[] stages = {"FixedClassroom", "FixedCorridor", "FixedNearWall", "Ended"};
    static object Field(object obj, string name) => obj.GetType().GetField(name, BindingFlags.Instance|BindingFlags.NonPublic).GetValue(obj);
    static object Call(object obj, string name, params object[] args) => obj.GetType().GetMethod(name, BindingFlags.Instance|BindingFlags.NonPublic).Invoke(obj,args);
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void ProtectSaves()
    {
        if(SessionState.GetBool(RunKey,false)) typeof(SaveManager).GetField("saveService",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,new MemorySaves());
    }
    sealed class MemorySaves : ISaveService
    {
        readonly Dictionary<string,string> data=new();
        public void Save(string id,string json)=>data[id]=json;
        public string Load(string id)=>data.TryGetValue(id,out var value)?value:null;
        public string[] ListSaveIds()=>data.Keys.ToArray();
        public bool Exists(string id)=>data.ContainsKey(id);
        public long GetLastWriteTimeUtcTicks(string id)=>DateTime.UtcNow.Ticks;
        public void Delete(string id)=>data.Remove(id);
    }
    [InitializeOnLoadMethod]
    static void RegisterRun()
    {
        EditorApplication.update += Tick;
        EditorApplication.playModeStateChanged += s => {
            if(s==PlayModeStateChange.EnteredPlayMode) started=EditorApplication.timeSinceStartup;
            if(s==PlayModeStateChange.EnteredEditMode && SessionState.GetBool(RunKey,false))
            {SessionState.SetBool(RunKey,false); EditorApplication.delayCall+=()=>EditorApplication.Exit(0);}
        };
    }
    public static void Capture()
    {
        Inspect();
        SessionState.SetBool(RunKey,true);
        gameView=EditorWindow.GetWindow(typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView"));
        EditorApplication.isPlaying=true;
    }
    static void Tick()
    {
        if(!SessionState.GetBool(RunKey,false)||!EditorApplication.isPlaying||EditorApplication.isCompiling) return;
        EditorApplication.QueuePlayerLoopUpdate(); if(gameView) gameView.Repaint();
        if(EditorApplication.timeSinceStartup-started<5) return;
        try
        {
            if(stage<0)
            {
                var bootstrap=UnityEngine.Object.FindFirstObjectByType<DayBootstrapper>();
                Call(bootstrap,"EnterGameplay",false);
                encounter=UnityEngine.Object.FindFirstObjectByType<SmillyFirstEntryEncounter>();
                monster=(GameObject)Field(encounter,"smilly");
                camera=(Camera)Field(encounter,"classroomCamera");
                var player=(PlayerController)Field(encounter,"classroomPlayer");
                encounter.enabled=false;
                foreach(var e in UnityEngine.Object.FindObjectsByType<SmillyChaseEncounter>(FindObjectsSortMode.None)) e.enabled=false;
                var room=encounter.GetComponent<BoxCollider>();
                var position=encounter.transform.TransformPoint(room.center);
                position.y=room.bounds.min.y+0.7f;
                var body=player.GetComponent<CharacterController>(); body.enabled=false;
                player.transform.position=position; body.enabled=true; player.enabled=false;
                camera.transform.rotation=Quaternion.LookRotation(Vector3.back);
                LightingModeController.NotifyTeleported(player.transform);
                foreach(var s in UnityEngine.Object.FindObjectsByType<LightSwitchInteract>(FindObjectsSortMode.None)) s.SetLights(false);
                Call(encounter,"CacheClassroom");
                var routine=(System.Collections.IEnumerator)Call(encounter,"PlayCameraScare"); routine.MoveNext();
                camera.enabled=true; target=new RenderTexture(1280,720,24); camera.targetTexture=target;
                QualitySettings.vSyncCount=0;
                stage=0; frame=0;
                InspectRuntime();
            }
            Call(encounter,"FrameScareFace");
            if(previousFrame==Time.frameCount) return;
            previousFrame=Time.frameCount;
            if(++frame<60)return;
            var details=new StringBuilder($"STAGE {stages[stage]} ambient={RenderSettings.ambientLight} sun={(RenderSettings.sun?RenderSettings.sun.intensity:0)}\n");
            foreach(var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if(l.enabled && (l.type==LightType.Directional || Vector3.Distance(l.transform.position,monster.GetComponentInChildren<Renderer>().bounds.center)<l.range+3))
                    details.AppendLine($"LIGHT {PathOf(l.transform)} intensity={l.intensity} color={l.color} range={l.range} mask={(uint)l.GetUniversalAdditionalLightData().renderingLayers} pos={l.transform.position}");
            var block=new MaterialPropertyBlock();monster.GetComponentInChildren<Renderer>().GetPropertyBlock(block);
            details.AppendLine($"PROPERTYBLOCK empty={block.isEmpty} emission={block.GetColor("_EmissionColor")}");
            File.AppendAllText("Library/JumpscareStageLights.txt",details.ToString());
            var old=RenderTexture.active; RenderTexture.active=target;
            var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,target.width,target.height),0,0); image.Apply();
            File.WriteAllBytes("Library/Jumpscare"+stages[stage]+".png",image.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(image); RenderTexture.active=old;
            frame=0;stage++;
            if(stage==1)
            {
                var p=(PlayerController)Field(encounter,"classroomPlayer");
                var body=p.GetComponent<CharacterController>();body.enabled=false;p.transform.position=new Vector3(-604.8f,4.65f,-172);body.enabled=true;
                camera.transform.rotation=Quaternion.LookRotation(Vector3.back);
                LightingModeController.NotifyTeleported(p.transform);
            }
            if(stage==2) camera.transform.rotation=Quaternion.LookRotation(Vector3.left);
            if(stage==3) {Call(encounter,"FinishLightScare");InspectRuntime();}
            if(stage==stages.Length) {camera.targetTexture=null;EditorApplication.isPlaying=false;}
        }
        catch(Exception ex){File.WriteAllText("Library/JumpscareError.txt",ex.ToString());SessionState.SetBool(RunKey,false);EditorApplication.Exit(1);}
    }
    static void InspectRuntime()
    {
        var b=new StringBuilder();
        foreach(var r in monster.GetComponentsInChildren<Renderer>(true))b.AppendLine($"RENDERER {PathOf(r.transform)} mask={r.renderingLayerMask} materials={string.Join(",",r.sharedMaterials.Select(m=>m.name+":"+m.shader.name))}");
        foreach(var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            if(r.sharedMaterials.Any(m=>m&&m.shader.name.Contains("Guidance"))) b.AppendLine($"OUTLINE {PathOf(r.transform)} active={r.gameObject.activeInHierarchy} enabled={r.enabled} bounds={r.bounds}");
        File.WriteAllText("Library/JumpscareRuntime.txt",b.ToString());
    }
    static string PathOf(Transform t) => t.parent ? PathOf(t.parent) + "/" + t.name : t.name;
    public static void Inspect()
    {
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != "Assets/Scenes/MainScene.unity")
            EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        var report = new StringBuilder();
        var encounter = UnityEngine.Object.FindFirstObjectByType<SmillyFirstEntryEncounter>();
        var monster = (GameObject)typeof(SmillyFirstEntryEncounter).GetField("smilly", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(encounter);
        report.AppendLine("MONSTER " + PathOf(monster.transform));
        report.AppendLine("SOURCE " + PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(monster));
        report.AppendLine("OTHER RENDERERS ON SCARE LAYER " + UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include,FindObjectsSortMode.None).Count(r => (r.renderingLayerMask & 32u) != 0));
        foreach (var r in monster.GetComponentsInChildren<Renderer>(true))
        {
            report.AppendLine($"RENDERER {PathOf(r.transform)} {r.GetType().Name} mask={r.renderingLayerMask} enabled={r.enabled} shadow={r.shadowCastingMode}");
            foreach (var m in r.sharedMaterials)
            {
                if (!m) continue;
                report.AppendLine($" MATERIAL {m.name} path={AssetDatabase.GetAssetPath(m)} shader={m.shader.name} keywords={string.Join(",",m.shaderKeywords)}");
                foreach (string prop in new[]{"_BaseColor","_Color","_EmissionColor"})
                    if (m.HasProperty(prop)) report.AppendLine($"  {prop}={m.GetColor(prop)}");
                foreach (string prop in new[]{"_BaseMap","_MainTex"})
                    if(m.HasProperty(prop)) report.AppendLine($"  {prop}={AssetDatabase.GetAssetPath(m.GetTexture(prop))}");
            }
        }
        foreach(var b in monster.GetComponentsInChildren<Behaviour>(true)) report.AppendLine($" CHILD {PathOf(b.transform)} {b.GetType().Name} enabled={b.enabled}");
        foreach(var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if(Vector3.Distance(l.transform.position,monster.transform.position)<18 || l.transform.IsChildOf(monster.transform))
                report.AppendLine($"LIGHT {PathOf(l.transform)} color={l.color} intensity={l.intensity} range={l.range} enabled={l.enabled} mask={(uint)l.GetUniversalAdditionalLightData().renderingLayers}");
        foreach(var v in UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include,FindObjectsSortMode.None))
        {
            report.AppendLine($"VOLUME {PathOf(v.transform)} enabled={v.enabled} weight={v.weight} global={v.isGlobal} profile={AssetDatabase.GetAssetPath(v.sharedProfile)}");
            if(!v.sharedProfile) continue;
            foreach(var c in v.sharedProfile.components)
            {
                report.AppendLine($" {c.GetType().Name} active={c.active}");
                foreach(var f in c.GetType().GetFields(BindingFlags.Instance|BindingFlags.Public))
                    if(f.GetValue(c) is VolumeParameter p) report.AppendLine($"  {f.Name}={p.GetType().GetProperty("value")?.GetValue(p)} override={p.overrideState}");
            }
        }
        File.WriteAllText("Library/JumpscareInspection.txt",report.ToString());
    }
}
#endif
