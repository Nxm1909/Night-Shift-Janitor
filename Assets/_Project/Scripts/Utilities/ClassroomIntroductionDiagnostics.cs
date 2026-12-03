#if UNITY_EDITOR
using System.IO;
using System.Reflection;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Stress;

public static class ClassroomIntroductionDiagnostics
{
    public static void CaptureScare()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        var encounter = Object.FindFirstObjectByType<SmillyFirstEntryEncounter>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = encounter.GetType();
        type.GetMethod("CacheClassroom", flags).Invoke(encounter, null);
        var model = (GameObject)type.GetField("smilly", flags).GetValue(encounter);
        var camera = (Camera)type.GetField("classroomCamera", flags).GetValue(encounter);
        var room = encounter.GetComponent<BoxCollider>().bounds;
        camera.transform.position = new Vector3(room.center.x, room.min.y + 1.7f, room.center.z);
        camera.transform.rotation = Quaternion.identity;
        camera.fieldOfView = 48f;
        foreach (var light in Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) light.enabled = false;
        model.SetActive(true);
        var animator = model.GetComponentInChildren<Animator>();
        if (animator != null) animator.enabled = false;
        var armType = type.GetNestedType("ScareArm", BindingFlags.NonPublic);
        foreach (string side in new[] { "Left", "Right" })
        {
            var arm = System.Activator.CreateInstance(armType, new object[] { model.transform, side == "Left" ? ".L" : ".R" });
            type.GetField(side == "Left" ? "_leftScareArm" : "_rightScareArm", flags).SetValue(encounter, arm);
        }
        type.GetMethod("BeginScareLighting", flags).Invoke(encounter, null);
        foreach (bool ceiling in new[] { false, true })
        foreach (float distance in new[] { 1.05f, 1.35f, 1.65f })
        {
            type.GetField("_ceilingScare", flags).SetValue(encounter, ceiling);
            type.GetField("_scareDistance", flags).SetValue(encounter, distance);
            type.GetMethod("FrameScareFace", flags).Invoke(encounter, null);
            type.GetMethod("PoseScareHands", flags).Invoke(encounter, new object[] { 1f });
            var rt = new RenderTexture(1280, 720, 24); rt.Create();
            RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = rt });
            var previous = RenderTexture.active; RenderTexture.active = rt;
            var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); image.Apply();
            File.WriteAllBytes("Library/SmillyRevision" + (ceiling ? "Ceiling" : "Front") + distance.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + ".png", image.EncodeToPNG());
            RenderTexture.active = previous; Object.DestroyImmediate(image); rt.Release(); Object.DestroyImmediate(rt);
        }
        // Preview-only posing; never save this scene.
    }

    public static void Capture()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        var encounter=Object.FindFirstObjectByType<SmillyFirstEntryEncounter>();
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var type=encounter.GetType();
        var room=encounter.GetComponent<BoxCollider>();type.GetField("_classroom",flags).SetValue(encounter,room);
        var source=(Camera)type.GetField("classroomCamera",flags).GetValue(encounter);
        var lightSwitch=(LightSwitchInteract)type.GetField("classroomSwitch",flags).GetValue(encounter);
        var camera=new GameObject("Introduction framing preview").AddComponent<Camera>();camera.CopyFrom(source);
        source.enabled=false;camera.GetUniversalAdditionalCameraData().renderPostProcessing=true;
        Vector3 inward=Vector3.ProjectOnPlane(lightSwitch.transform.forward,Vector3.up).normalized;
        if(Vector3.Dot(inward,room.bounds.center-lightSwitch.transform.position)<0)inward=-inward;
        camera.transform.position=lightSwitch.transform.position+inward*2.5f-Vector3.Cross(Vector3.up,inward)*1.2f;
        var position=camera.transform.position;position.y=room.bounds.min.y+1.7f;camera.transform.position=position;
        type.GetField("classroomCamera",flags).SetValue(encounter,camera);
        RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new Color(.03f,.03f,.04f);
        foreach(var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))l.enabled=false;
        var beam=new GameObject("Preview flashlight").AddComponent<Light>();beam.transform.SetParent(camera.transform,false);
        beam.type=LightType.Spot;beam.spotAngle=65;beam.innerSpotAngle=35;beam.range=35;beam.intensity=12;beam.shadows=LightShadows.None;
        var points="";
        foreach(float side in new[]{-1f,1f})
        {
            var point=(Vector3)type.GetMethod("ArrivalLookPoint",flags).Invoke(encounter,new object[]{side});
            camera.transform.LookAt(point);points+=$"side={side} camera={camera.transform.position} target={point}\n";
            var rt=new RenderTexture(1280,720,24);rt.Create();
            RenderPipeline.SubmitRenderRequest(camera,new UniversalRenderPipeline.SingleCameraRequest{destination=rt});
            var previous=RenderTexture.active;RenderTexture.active=rt;var image=new Texture2D(1280,720,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,1280,720),0,0);image.Apply();
            File.WriteAllBytes("Library/ClassroomArrival"+(side<0?"Left":"Right")+".png",image.EncodeToPNG());
            RenderTexture.active=previous;Object.DestroyImmediate(image);rt.Release();Object.DestroyImmediate(rt);
        }
        File.WriteAllText("Library/ClassroomArrivalFraming.txt",points);
        // Preview objects and lighting are never saved to the scene.
    }
}
#endif
