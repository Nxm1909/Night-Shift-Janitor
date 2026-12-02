#if UNITY_EDITOR
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using System;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class CeilingFixtureDiagnostics
{
    [Serializable] public class Fix { public long id; public string path; public Vector3 before; public Vector3 after; public float worldBefore; public float worldAfter; }
    [Serializable] public class Plan { public Fix[] fixes; }
    static string PathOf(Transform t)=>t.parent?PathOf(t.parent)+"/"+t.name:t.name;
    public static void VerifyAndCapture()
    {
        var scene=EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        var floor=scene.GetRootGameObjects().Single(g=>g.name=="tenth_floor_psx_textured_v5");
        var plan=JsonUtility.FromJson<Plan>(File.ReadAllText("Library/CeilingFixtureFixPlanApplied.json"));
        var transforms=plan.fixes.Select(f=>floor.transform.Find(f.path.Substring(floor.name.Length+1))).ToArray();
        for(int i=0;i<transforms.Length;i++)
            if(Mathf.Abs(transforms[i].position.y-plan.fixes[i].worldAfter)>.001f)throw new Exception("Fixture height verification failed: "+plan.fixes[i].path);
        var report=new StringBuilder($"Corrected fixture meshes={transforms.Length}; all match ceiling height within 1mm.\n");
        foreach(var f in plan.fixes)report.AppendLine($"{f.path}: world Y {f.worldBefore:F4} -> {f.worldAfter:F4}");
        File.WriteAllText("Library/CeilingFixtureVerified.txt",report.ToString());
        var go=new GameObject("Fixture geometry verification camera");var camera=go.AddComponent<Camera>();
        camera.GetUniversalAdditionalCameraData().renderPostProcessing=false;
        camera.fieldOfView=55;camera.nearClipPlane=.05f;camera.farClipPlane=30;
        Vector3 focus=transforms[0].position;
        camera.transform.position=focus+new Vector3(0,-1.5f,3.2f);
        camera.transform.rotation=Quaternion.LookRotation(focus+Vector3.down*.15f-camera.transform.position);
        RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new Color(.25f,.25f,.25f);
        foreach(var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))if(l.type==LightType.Directional)l.intensity=0;
        for(int stage=0;stage<2;stage++)
        {
            for(int i=0;i<transforms.Length;i++)transforms[i].localPosition=stage==0?plan.fixes[i].before:plan.fixes[i].after;
            var rt=new RenderTexture(1280,720,24);rt.Create();
            RenderPipeline.SubmitRenderRequest(camera,new UniversalRenderPipeline.SingleCameraRequest{destination=rt});
            var old=RenderTexture.active;RenderTexture.active=rt;var image=new Texture2D(1280,720,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,1280,720),0,0);image.Apply();
            File.WriteAllBytes("Library/CeilingFixture"+(stage==0?"Before":"After")+".png",image.EncodeToPNG());
            RenderTexture.active=old;UnityEngine.Object.DestroyImmediate(image);rt.Release();UnityEngine.Object.DestroyImmediate(rt);
        }
        // Geometry/environment changes for these captures are intentionally not saved.
    }
    public static void Inspect()
    {
        var scene=EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        var floor=scene.GetRootGameObjects().Single(g=>g.name=="tenth_floor_psx_textured_v5");
        var report=new StringBuilder();
        foreach(var r in floor.GetComponentsInChildren<MeshRenderer>(true))
        {
            if(!r.sharedMaterials.Any(m=>m&&(m.name.StartsWith("T10_CeilingPanel_")||m.name.Contains("roof_class"))))continue;
            var mesh=r.GetComponent<MeshFilter>();
            report.AppendLine($"RENDERER {PathOf(r.transform)} bounds={r.bounds} position={r.transform.position:F4} local={r.transform.localPosition:F4} rotation={r.transform.eulerAngles} scale={r.transform.lossyScale} mesh={(mesh?mesh.sharedMesh.name:"")} localBounds={r.localBounds}");
            var light=r.GetComponentInParent<Light>();
            if(light)report.AppendLine($" LIGHT {PathOf(light.transform)} position={light.transform.position:F4} rotation={light.transform.eulerAngles} local={light.transform.localPosition:F4}");
        }
        File.WriteAllText("Library/CeilingFixtureInspection.txt",report.ToString());
        var fixtures=floor.GetComponentsInChildren<MeshRenderer>(true).Where(r=>r.name=="Fixture" &&
            PathOf(r.transform).Contains("/Classroom Gameplay/") && !PathOf(r.transform).Contains("/Restroom Lighting/")).ToArray();
        float targetHeight=fixtures.Select(r=>r.transform.position.y).OrderBy(y=>y).ElementAt(fixtures.Length/2);
        var fixes=fixtures.Where(r=>targetHeight-r.transform.position.y>.1f).Select(r=>new Fix{
            id=(long)GlobalObjectId.GetGlobalObjectIdSlow(r.transform).targetObjectId,path=PathOf(r.transform),
            before=r.transform.localPosition,after=r.transform.localPosition+r.transform.parent.InverseTransformVector(Vector3.up*(targetHeight-r.transform.position.y)),
            worldBefore=r.transform.position.y,worldAfter=targetHeight
        }).ToArray();
        File.WriteAllText("Library/CeilingFixtureFixPlan.json",JsonUtility.ToJson(new Plan{fixes=fixes},true));
    }
}
#endif
