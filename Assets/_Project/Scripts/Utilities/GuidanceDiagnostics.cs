#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Save;

public static class GuidanceDiagnostics
{
    const string Key="NSJ.GuidanceDiagnostics";
    static Camera camera; static RenderTexture target; static int frame, lastFrame=-1; static double start;
    static EditorWindow gameView;
    static int stressFrame;
    static GameObject stressObject;
    static Material maskMaterial;
    static NightShiftJanitor.Rendering.GuidanceOutlineRendererFeature outlineFeature;
    static float maximumCyanCoverage;
    static object Field(object obj,string name)=>obj.GetType().GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(obj);
    [InitializeOnLoadMethod] static void Init()
    {
        EditorApplication.update+=Tick;
        EditorApplication.playModeStateChanged+=s=>{
            if(s==PlayModeStateChange.EnteredPlayMode) start=EditorApplication.timeSinceStartup;
            if(s==PlayModeStateChange.EnteredEditMode && SessionState.GetString(Key,"")!="")
            {SessionState.SetString(Key,"");EditorApplication.delayCall+=()=>EditorApplication.Exit(0);}
        };
    }
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)] static void ProtectSaves()
    {
        if(SessionState.GetString(Key,"")!="") typeof(SaveManager).GetField("saveService",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,new MemorySaves());
    }
    sealed class MemorySaves:ISaveService
    {
        readonly Dictionary<string,string> data=new();
        public void Save(string id,string json)=>data[id]=json;
        public string Load(string id)=>data.TryGetValue(id,out var v)?v:null;
        public string[] ListSaveIds()=>data.Keys.ToArray();public bool Exists(string id)=>data.ContainsKey(id);
        public long GetLastWriteTimeUtcTicks(string id)=>DateTime.UtcNow.Ticks;public void Delete(string id)=>data.Remove(id);
    }
    public static void Before()=>Run("Before"); public static void After()=>Run("After");
    public static void PuddleRevision()=>Run("PuddleRevision");
    static void Run(string label)
    {
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        SessionState.SetString(Key,label); frame=0;
        var b=new StringBuilder();
        foreach(var task in UnityEngine.Object.FindObjectsByType<TaskInteractable>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            if(task.Objective==ObjectiveId.SweepTrash)
            {
                var renderers=task.GetComponentsInChildren<Renderer>(true);
                foreach(var r in renderers) b.AppendLine($"SWEEP {task.name}/{r.name} bounds={r.bounds} localScale={r.transform.localScale}");
                if(task.TryGetComponent<Collider>(out var col))b.AppendLine($"SWEEP COLLIDER {task.name} {col.bounds}");
            }
        File.WriteAllText("Library/Guidance"+label+"Inspection.txt",b.ToString());
        gameView=EditorWindow.GetWindow(typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView"));
        EditorApplication.isPlaying=true;
    }
    static void Tick()
    {
        string label=SessionState.GetString(Key,"");if(label==""||!EditorApplication.isPlaying||EditorApplication.isCompiling)return;
        EditorApplication.QueuePlayerLoopUpdate();if(gameView)gameView.Repaint();if(EditorApplication.timeSinceStartup-start<5)return;
        try
        {
            if(camera==null)
            {
                var bootstrap=UnityEngine.Object.FindFirstObjectByType<DayBootstrapper>();
                typeof(DayBootstrapper).GetMethod("EnterGameplay",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(bootstrap,new object[]{false});
                var stains=(List<TaskInteractable>)Field(bootstrap,"_classroomStains");
                var player=UnityEngine.Object.FindFirstObjectByType<NightShiftJanitor.Core.PlayerController>();
                player.enabled=false;
                player.GetComponent<NightShiftJanitor.Core.PlayerLook>().enabled=false;
                var gameplayCamera=player.GetComponentsInChildren<Camera>(true).First(c=>c.name=="Main Camera");
                camera=new GameObject("Guidance diagnostic camera").AddComponent<Camera>();
                camera.CopyFrom(gameplayCamera);gameplayCamera.enabled=false;
                camera.GetUniversalAdditionalCameraData().renderPostProcessing=true;
                foreach(var s in UnityEngine.Object.FindObjectsByType<LightSwitchInteract>(FindObjectsSortMode.None))s.SetLights(true);
                var b=new StringBuilder();
                foreach(var stain in stains)
                {
                    stain.gameObject.SetActive(true);var r=stain.GetComponentInChildren<SpriteRenderer>();
                    b.AppendLine($"STAIN {stain.name} sprite={r.sprite.name} material={r.sharedMaterial.name} shader={r.sharedMaterial.shader.name} color={r.color} bounds={r.bounds} collider={stain.GetComponent<BoxCollider>().size} guidance={stain.GetComponent<GuidanceTarget>()!=null} localScale={r.transform.localScale:F4} localRotation={r.transform.localEulerAngles:F2}");
                }
                var focus=stains[0].transform.position;
                var body=player.GetComponent<CharacterController>();body.enabled=false;player.transform.position=focus+new Vector3(0,.7f,1.8f);body.enabled=true;
                camera.transform.position=focus+new Vector3(0,2.8f,2.5f);camera.transform.rotation=Quaternion.LookRotation(focus-camera.transform.position);
                NightShiftJanitor.Core.LightingModeController.NotifyTeleported(player.transform);
                target=new RenderTexture(1280,720,24);camera.targetTexture=target;camera.enabled=true;
                File.WriteAllText("Library/Guidance"+label+"Runtime.txt",b.ToString());
            }
            if(lastFrame==Time.frameCount)return;lastFrame=Time.frameCount;if(++frame<90)return;
            if(stressFrame>0)
            {
                CaptureStress();
                return;
            }
            var old=RenderTexture.active;RenderTexture.active=target;var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,target.width,target.height),0,0);image.Apply();File.WriteAllBytes("Library/Guidance"+label+"Water.png",image.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(image);RenderTexture.active=old;
            if(label=="After") BeginStress();
            else {camera.targetTexture=null;EditorApplication.isPlaying=false;}
        }
        catch(Exception e){File.WriteAllText("Library/GuidanceDiagnosticsError.txt",e.ToString());SessionState.SetString(Key,"");EditorApplication.Exit(1);}
    }
    static void BeginStress()
    {
        foreach(var guidance in UnityEngine.Object.FindObjectsByType<DayGuidance>(FindObjectsSortMode.None))guidance.enabled=false;
        foreach(var t in GuidanceTarget.Targets)t.SetHighlighted(false);
        var renderer=AssetDatabase.LoadAssetAtPath<UniversalRendererData>("Assets/Settings/PC_Renderer.asset");
        outlineFeature=renderer.rendererFeatures.OfType<NightShiftJanitor.Rendering.GuidanceOutlineRendererFeature>().Single();
        maskMaterial=new Material(Shader.Find("NightShiftJanitor/GuidanceSilhouetteMask"));
        camera.cullingMask=1<<30;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;
        camera.transform.SetPositionAndRotation(Vector3.zero,Quaternion.identity);camera.farClipPlane=10;
        CreateStressObject();stressFrame=1;
        File.WriteAllText("Library/GuidanceLoadResizeStress.txt","");
    }
    static void CreateStressObject()
    {
        stressObject=GameObject.CreatePrimitive(PrimitiveType.Cube);stressObject.layer=30;
        stressObject.transform.position=Vector3.forward*3;stressObject.transform.rotation=Quaternion.Euler(20,30,10);
        stressObject.AddComponent<GuidanceTarget>().Configure(GuidanceRole.Note,maskMaterial,stressObject.GetComponentsInChildren<MeshFilter>());
        stressObject.GetComponent<GuidanceTarget>().SetHighlighted(true);
    }
    static void CaptureStress()
    {
        var old=RenderTexture.active;RenderTexture.active=target;
        var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
        image.ReadPixels(new Rect(0,0,target.width,target.height),0,0);image.Apply();
        var pixels=image.GetPixels32();int cyan=pixels.Count(p=>p.g>100 && p.b>70 && p.r<p.g*.7f);
        float coverage=cyan/(float)pixels.Length;maximumCyanCoverage=Mathf.Max(maximumCyanCoverage,coverage);
        File.AppendAllText("Library/GuidanceLoadResizeStress.txt",$"frame={stressFrame} resolution={target.width}x{target.height} cyanCoverage={coverage:P3}\n");
        if(stressFrame==10)File.WriteAllBytes("Library/GuidanceWholeObjectPreview.png",image.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(image);RenderTexture.active=old;
        if(++stressFrame>80)
        {
            File.AppendAllText("Library/GuidanceLoadResizeStress.txt",$"MAX={maximumCyanCoverage:P3}; objects recreated=8; feature rebuilds=10; resolution changes=5\n");
            if(maximumCyanCoverage>.04f)throw new InvalidOperationException("Unexpected broad cyan coverage during guidance reload test.");
            camera.targetTexture=null;EditorApplication.isPlaying=false;return;
        }
        if(stressFrame%10==0){UnityEngine.Object.DestroyImmediate(stressObject);CreateStressObject();}
        if(stressFrame%8==0)outlineFeature.Create();
        if(stressFrame%15==0)
        {
            int width=target.width==1280?640:1280;camera.targetTexture=null;target.Release();UnityEngine.Object.DestroyImmediate(target);
            target=new RenderTexture(width,width*9/16,24);camera.targetTexture=target;
        }
    }
}
#endif
