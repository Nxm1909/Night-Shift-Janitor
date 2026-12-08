using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.Rendering.Universal;
using Object=UnityEngine.Object;

public sealed class CampusOrientationTests
{
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    CampusArrivalCutscene arrival;PlayerController player;GuardPresentation guard;
    static object Get(object obj,string field)=>obj.GetType().GetField(field,Private).GetValue(obj);
    static void Set(object obj,string field,object value)=>obj.GetType().GetField(field,Private).SetValue(obj,value);
    [UnitySetUp] public IEnumerator Start()
    {
        SessionState.SetBool("NSJ.CampusArrivalTests",true);EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        yield return new EnterPlayMode();yield return null;
        var bootstrap=Object.FindFirstObjectByType<DayBootstrapper>();
        typeof(DayBootstrapper).GetMethod("EnterGameplay",Private).Invoke(bootstrap,new object[]{false});
        arrival=Object.FindFirstObjectByType<CampusArrivalCutscene>();player=Object.FindFirstObjectByType<PlayerController>();guard=Object.FindFirstObjectByType<GuardPresentation>();
        if(!arrival.IsPlaying)arrival.Begin();Time.timeScale=5;
    }
    [UnityTearDown] public IEnumerator Stop()
    {Time.captureFramerate=0;Time.timeScale=1;if(Application.isPlaying)yield return new ExitPlayMode();SessionState.SetBool("NSJ.CampusArrivalTests",false);}
    [UnityTest] public IEnumerator GuardKeepsTheSameFacingAcrossIdleWalkRunAndBack()
    {
        arrival.Abort();Time.timeScale=1f;guard.gameObject.SetActive(true);
        Set(guard,"lookAtPlayer",false);guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
        guard.transform.rotation=Quaternion.identity;
        guard.Animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
        var bones=guard.GetComponentsInChildren<Transform>(true);
        var hips=bones.First(t=>t.name=="Hips");var head=bones.First(t=>t.name=="Head");
        var left=bones.First(t=>t.name=="Shoulder.L");var right=bones.First(t=>t.name=="Shoulder.R");
        Vector3 Facing()=>Vector3.ProjectOnPlane(Vector3.Cross(right.position-left.position,head.position-hips.position),Vector3.up).normalized;
        guard.SetWalking(0f);guard.Animator.Play("Idle",0,0f);yield return Frames(4);
        Vector3 reference=Facing();
        foreach(var motion in new[]{("Walk",2.4f),("Run",5.2f),("Walk",2.4f),("Idle",0f)})
        {
            guard.SetWalking(motion.Item2);
            yield return Until(()=>guard.Animator.GetCurrentAnimatorStateInfo(0).IsName(motion.Item1),5);
            for(float elapsed=0;elapsed<1.2f;elapsed+=Time.deltaTime)
            {
                Assert.That(Vector3.Dot(Facing(),reference),Is.GreaterThan(.9f),motion.Item1+" must not flip the body relative to Idle.");
                Assert.That((head.position-hips.position).normalized.y,Is.GreaterThan(.8f),motion.Item1+" must keep the model upright.");
                yield return null;
            }
        }
    }
    [UnityTest] public IEnumerator EscortWalkKeepsArmsRelaxedAndDoesNotSelectRun()
    {
        arrival.Abort();Time.timeScale=1f;guard.gameObject.SetActive(true);
        guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
        guard.Animator.cullingMode=AnimatorCullingMode.AlwaysAnimate;
        guard.SetWalking(4f,allowRun:false);
        yield return Until(()=>guard.Animator.GetCurrentAnimatorStateInfo(0).IsName("Walk"),3);
        var bones=guard.GetComponentsInChildren<Transform>(true);
        var left=bones.Single(t=>t.name=="Hand.L");var right=bones.Single(t=>t.name=="Hand.R");
        var leftStart=left.position;float travel=0;
        for(float elapsed=0;elapsed<1.2f;elapsed+=Time.deltaTime)
        {
            Assert.That(guard.Animator.GetCurrentAnimatorStateInfo(0).IsName("Run"),Is.False);
            foreach(string side in new[]{"L","R"})
            {
                var upper=bones.Single(t=>t.name=="UpperArm."+side);
                var elbow=bones.Single(t=>t.name=="Forearm."+side);
                var hand=bones.Single(t=>t.name=="Hand."+side);
                Assert.That(Vector3.Angle(elbow.position-upper.position,Vector3.down),Is.LessThan(25f));
                Assert.That(hand.position.y,Is.LessThan(elbow.position.y));
            }
            Vector3 shoulders=bones.Single(t=>t.name=="Shoulder.R").position-bones.Single(t=>t.name=="Shoulder.L").position;
            Assert.That(Vector3.Dot(right.position-left.position,shoulders),Is.GreaterThan(0),"The hands stay on their own sides of the torso.");
            travel=Mathf.Max(travel,Vector3.Distance(left.position,leftStart));
            yield return null;
        }
        Assert.That(travel,Is.GreaterThan(.06f),"Relaxed arms swing with the stride instead of staying rigid.");
        guard.SetWalking(0);
    }
    void PrepareBoarding()
    {
        arrival.Abort();var run=PlayerDataManager.Instance.Data.run;
        run.currentDay=1;run.guardOrientationStep=3;run.guardFlashlightGiven=true;run.guardReturnedFromWork=false;
        arrival.TryBegin();Time.timeScale=3f;
        var lift=arrival.EscortElevator;
        PlacePlayer(lift.transform.position+lift.ExitDirection*6f);
        foreach(var button in Object.FindObjectsByType<ElevatorButtonInteract>(FindObjectsSortMode.None))
        {Set(button,"rideSeconds",.2f);Set(button,"transferFadeSeconds",0f);}
    }
    [UnityTest] public IEnumerator GuardRetrievesPlayerWhoWaitsTooLong()
    {
        PrepareBoarding();Set(arrival,"boardingPatienceSeconds",1f);Set(arrival,"boardingMaximumDistance",100f);
        yield return Until(()=>arrival.Stage=="GuardDraggingPlayer",20);
        Assert.That(player.HasScriptedControls,Is.True);
        yield return Until(()=>PlayerDataManager.Instance.Data.run.guardAccompaniedToWork,65);
        Assert.That(player.transform.position.x,Is.LessThan(-500));Assert.That(player.HasScriptedControls,Is.False);
    }
    [UnityTest] public IEnumerator GuardRetrievesPlayerWhoWandersAway()
    {
        PrepareBoarding();Set(arrival,"boardingPatienceSeconds",1000f);Set(arrival,"boardingMaximumDistance",3f);
        yield return Until(()=>guard.Animator.GetCurrentAnimatorStateInfo(0).IsName("Run"),10);
        yield return Until(()=>arrival.Stage=="GuardDraggingPlayer",20);
        yield return Until(()=>PlayerDataManager.Instance.Data.run.guardAccompaniedToWork,65);
        Assert.That(player.transform.position.x,Is.LessThan(-500));
    }
    [UnityTest] public IEnumerator ScriptedWalkingUsesTheNormalEyeSocketAndAnimationFootfalls()
    {
        arrival.Abort();Time.timeScale=1f;player.LockScriptedControls(arrival,true);
        var look=player.GetComponent<PlayerLook>();var movement=player.GetComponent<PlayerMovement>();
        var audio=player.GetComponent<PlayerFootstepAudio>();var animator=(Animator)Get(audio,"_animator");
        var head=animator.GetBoneTransform(HumanBodyBones.Head);
        look.SetScriptedFreeLook(true);
        int first=(int)typeof(PlayerFootstepAudio).GetProperty("PlayedFootsteps",Private).GetValue(audio);
        for(float t=0;t<2.5f;t+=Time.deltaTime)
        {
            movement.ProcessMovement(Vector2.up*.55f,false,false);yield return null;
            Vector3 expected=head.position+player.transform.TransformVector((Vector3)Get(look,"headEyeOffset"))+((Transform)Get(look,"_cameraHolder")).TransformVector((Vector3)Get(look,"_freeLookRestCameraLocalPosition"));
            Assert.That(Vector3.Distance(look.PlayerCamera.position,expected),Is.LessThan(.03f),"Scripted movement must keep the same eye position as manual movement.");
        }
        Assert.That(animator.GetFloat("Speed"),Is.GreaterThan(.1f));
        int steps=(int)typeof(PlayerFootstepAudio).GetProperty("PlayedFootsteps",Private).GetValue(audio);
        Assert.That(steps-first,Is.GreaterThanOrEqualTo(3),"Footfalls must play with zero keyboard movement input.");
        movement.RestoreVelocity(Vector3.zero);player.GetComponent<NightShiftJanitor.Core.Animation.PlayerAnimationPresenter>().StopLocomotion();
        yield return Frames(8);
        Assert.That((int)typeof(PlayerFootstepAudio).GetProperty("PlayedFootsteps",Private).GetValue(audio),Is.EqualTo(steps));
        look.SetScriptedFreeLook(false);player.UnlockScriptedControls(arrival);
    }
    [UnityTest] public IEnumerator RoomLayersFollowMovingCharactersAndIsolateExistingFillLights()
    {
        arrival.Abort();Time.timeScale=1f;
        var map=Object.FindFirstObjectByType<RoomLightingRegions>();
        var region=new SerializedObject(map).FindProperty("regions");
        Bounds room=default;uint mask=0;
        for(int i=0;i<region.arraySize;i++)
        {
            var item=region.GetArrayElementAtIndex(i);
            if(item.FindPropertyRelative("name").stringValue!="Bottom_B")continue;
            room=item.FindPropertyRelative("bounds").boundsValue;mask=item.FindPropertyRelative("mask").uintValue;
        }
        Assert.That(mask,Is.Not.Zero);PlacePlayer(new Vector3(room.center.x,4.44f,room.center.z));
        yield return new WaitForSecondsRealtime(.3f);
        foreach(var skin in player.GetComponentsInChildren<SkinnedMeshRenderer>())
        {Assert.That(skin.renderingLayerMask&mask,Is.EqualTo(mask));Assert.That(skin.renderingLayerMask&2u,Is.Zero);}
        var bounce=Object.FindFirstObjectByType<NightShiftJanitor.Rendering.CeilingBounceLighting>();
        Assert.That(bounce.enabled,Is.False,"Preserve the authored lighting: optional bounce is currently disabled.");
        Assert.That(Object.FindObjectsByType<Light>(FindObjectsInactive.Include,FindObjectsSortMode.None).Count(l=>l.name.EndsWith(" Classroom Fill")),Is.Zero);
        // Exercise the optional path only inside this test, without enabling it in the scene.
        bounce.enabled=true;yield return Frames(2);
        var fills=Object.FindObjectsByType<Light>(FindObjectsInactive.Include,FindObjectsSortMode.None).Where(l=>l.name.EndsWith(" Classroom Fill")).ToArray();
        Assert.That(fills.Length,Is.GreaterThan(0));
        foreach(var fill in fills)Assert.That(fill.renderingLayerMask,Is.GreaterThanOrEqualTo(256u),"Classroom fills must use their source room, not the shared old fill layer.");
        var inventory=player.GetComponent<InventorySystem>();var flashlight=(ItemDataSO)Get(arrival,"flashlight");
        Assert.That(inventory.TryAddItemToHand(flashlight),Is.True);yield return new WaitForSecondsRealtime(.3f);
        Assert.That(unchecked((uint)inventory.ActiveHeldVisual.GetComponentInChildren<NightShiftJanitor.Gameplay.Items.FlashlightHeldVisual>().BeamLight.renderingLayerMask),Is.EqualTo(uint.MaxValue));
        PlacePlayer(new Vector3(-604.84f,4.44f,-175f));yield return new WaitForSecondsRealtime(.3f);
        foreach(var skin in player.GetComponentsInChildren<SkinnedMeshRenderer>())
        {Assert.That(skin.renderingLayerMask&mask,Is.Zero);Assert.That(skin.renderingLayerMask&2u,Is.EqualTo(2u));}
    }
    [UnityTest] public IEnumerator CabinLightingMatchesAcrossStopsAndRejectsOutsideLight()
    {
        arrival.Abort();Time.timeScale=1;
        var lights=Object.FindObjectsByType<Light>(FindObjectsInactive.Include,FindObjectsSortMode.None).Where(l=>l.name=="Cabin Light").ToArray();
        Assert.That(lights.Length,Is.EqualTo(6));
        Assert.That(lights.Select(l=>(uint)l.renderingLayerMask).Distinct().Count(),Is.EqualTo(6),"Adjacent cabins must not add light to one another on mobile.");
        var lift=arrival.EscortElevator;var cabinLight=lights.Single(l=>lift.transform.IsChildOf(l.transform.parent));
        var cabinLayer=(uint)cabinLight.renderingLayerMask;
        PlacePlayer(lift.transform.position);yield return new WaitForSecondsRealtime(.3f);
        foreach(var skin in player.GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            Assert.That(skin.renderingLayerMask&cabinLayer,Is.EqualTo(cabinLayer));
            Assert.That(skin.renderingLayerMask&1u,Is.Zero,"Sunlight must not reach a passenger through a cabin wall excluded from the sun's shadow layers.");
            Assert.That(skin.lightProbeUsage,Is.EqualTo(UnityEngine.Rendering.LightProbeUsage.CustomProvided));
        }
        PlacePlayer(new Vector3(-604.84f,4.44f,-175f));yield return new WaitForSecondsRealtime(.3f);
        foreach(var skin in player.GetComponentsInChildren<SkinnedMeshRenderer>())
        {Assert.That(skin.renderingLayerMask&cabinLayer,Is.Zero);Assert.That(skin.renderingLayerMask&3u,Is.EqualTo(3u));Assert.That(skin.lightProbeUsage,Is.EqualTo(UnityEngine.Rendering.LightProbeUsage.BlendProbes));}
        var origin=new Vector3(0,-1000,0);
        var quad=GameObject.CreatePrimitive(PrimitiveType.Quad);quad.transform.SetPositionAndRotation(origin,Quaternion.Euler(90,0,0));quad.transform.localScale=Vector3.one*4;
        var surface=quad.GetComponent<MeshRenderer>();var material=new Material(Shader.Find("Universal Render Pipeline/Lit"));material.SetColor("_BaseColor",Color.gray);material.SetFloat("_Smoothness",0);surface.sharedMaterial=material;
        var cameraObject=new GameObject("Cabin comparison camera");var camera=cameraObject.AddComponent<Camera>();camera.transform.SetPositionAndRotation(origin+Vector3.up*2.5f,Quaternion.LookRotation(Vector3.down,Vector3.forward));camera.orthographic=true;camera.orthographicSize=1;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;camera.allowHDR=false;camera.nearClipPlane=.1f;camera.farClipPlane=10;
        var rt=new RenderTexture(32,32,24);camera.targetTexture=rt;var image=new Texture2D(32,32,TextureFormat.RGB24,false);
        var lamp=new GameObject("Cabin comparison lamp").AddComponent<Light>();lamp.type=LightType.Point;lamp.shadows=LightShadows.None;
        var rogue=new GameObject("Outside light rejection probe").AddComponent<Light>();rogue.type=LightType.Point;rogue.range=8;rogue.intensity=100;rogue.color=Color.red;rogue.transform.position=origin+Vector3.up;
        var previousProbe=RenderSettings.ambientProbe;var previousAmbient=RenderSettings.ambientLight;
        Color Sample()
        {
            camera.Render();var previous=RenderTexture.active;RenderTexture.active=rt;image.ReadPixels(new Rect(0,0,32,32),0,0);image.Apply();RenderTexture.active=previous;return image.GetPixel(16,16);
        }
        try
        {
            Color baseline=default;
            for(int i=0;i<lights.Length;i++)
            {
                var source=lights[i];var hull=source.transform.parent.GetComponentsInChildren<MeshRenderer>(true).Single(r=>r.name=="elevator");
                Assert.That(hull.lightProbeUsage,Is.EqualTo(UnityEngine.Rendering.LightProbeUsage.CustomProvided),"The environment initializer must not replace the cabin's fixed ambient probe.");
                var block=new MaterialPropertyBlock();hull.GetPropertyBlock(block);surface.SetPropertyBlock(block);surface.lightProbeUsage=UnityEngine.Rendering.LightProbeUsage.CustomProvided;surface.renderingLayerMask=hull.renderingLayerMask;
                lamp.color=source.color;lamp.intensity=source.intensity;lamp.range=source.range;lamp.transform.position=origin+Vector3.up*(source.transform.position.y-hull.bounds.min.y-1.6f);
                lamp.GetUniversalAdditionalLightData().renderingLayers=source.renderingLayerMask;
                rogue.GetUniversalAdditionalLightData().renderingLayers=lights[(i+1)%lights.Length].renderingLayerMask;
                yield return null;var sample=Sample();Assert.That(sample.maxColorComponent,Is.GreaterThan(.02f));
                if(i==0)baseline=sample;else Assert.That(Vector3.Distance(new Vector3(sample.r,sample.g,sample.b),new Vector3(baseline.r,baseline.g,baseline.b)),Is.LessThan(.025f),"Different cabin sizes must produce similar illumination at eye level.");
                var ambient=new UnityEngine.Rendering.SphericalHarmonicsL2();ambient.AddAmbientLight(Color.blue*5);RenderSettings.ambientProbe=ambient;RenderSettings.ambientLight=Color.blue*5;
                rogue.color=Color.green;var changed=Sample();Assert.That(Vector3.Distance(new Vector3(sample.r,sample.g,sample.b),new Vector3(changed.r,changed.g,changed.b)),Is.LessThan(.01f),"Sky ambient and another cabin's light cannot tint the cabin.");
            }
        }
        finally
        {
            RenderSettings.ambientProbe=previousProbe;RenderSettings.ambientLight=previousAmbient;camera.targetTexture=null;
            Object.DestroyImmediate(cameraObject);Object.DestroyImmediate(quad);Object.DestroyImmediate(material);Object.DestroyImmediate(lamp.gameObject);Object.DestroyImmediate(rogue.gameObject);Object.DestroyImmediate(image);Object.DestroyImmediate(rt);
        }
    }
    [UnityTest] public IEnumerator HeldFlashlightPointsForwardWhenLookingAround()
    {
        arrival.Abort();Time.timeScale=1f;
        var item=(ItemDataSO)Get(arrival,"flashlight");var inventory=player.GetComponent<InventorySystem>();
        Assert.That(inventory.TryAddItemToHand(item),Is.True);yield return Frames(3);
        var held=inventory.ActiveHeldVisual.GetComponentInChildren<NightShiftJanitor.Gameplay.Items.FlashlightHeldVisual>();
        var look=player.GetComponent<PlayerLook>();held.SetLit(true);
        foreach(float pitch in new[]{0f,40f,-30f})
        {
            player.transform.Rotate(Vector3.up*60f);look.RestoreCameraPitch(pitch);
            // Main now smooths the beam and holding arm; check the settled aim after five response times.
            yield return new WaitForSecondsRealtime(.6f);
            Assert.That(Vector3.Dot(held.BeamLight.transform.forward,look.PlayerCamera.forward),Is.GreaterThan(.98f),"The lens must face away from the hand along the view, including after a turn.");
        }
        look.RestoreCameraPitch(0f);yield return Frames(2);
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"NSJ_Flashlight_Forward_Grip.png"));yield return Frames(2);
    }

    [UnityTest] public IEnumerator HeldItemsStayUprightOnTheAnimatedWrist()
    {
        arrival.Abort();Time.timeScale=1;
        var inventory=player.GetComponent<InventorySystem>();
        var items=AssetDatabase.FindAssets("t:ItemDataSO",new[]{"Assets/_Project"}).Select(g=>AssetDatabase.LoadAssetAtPath<ItemDataSO>(AssetDatabase.GUIDToAssetPath(g)))
            .Where(i=>i&&i.HeldPrefab&&i.name!="FlashLight").GroupBy(i=>i.HeldPrefab).Select(g=>g.First()).ToArray();
        foreach(var item in items)
        {
            var save=new GameplayInventorySaveData{captured=true,activeSlotIndex=0};
            for(int i=0;i<5;i++)save.slots.Add(new InventoryItemSaveData{itemId=i==0?item.ItemId:null,quantity=i==0?1:0});
            Assert.That(inventory.RestoreSaveData(save,items),Is.True);player.transform.Rotate(Vector3.up*45);yield return Frames(5);
            Assert.That(Vector3.Dot(inventory.ActiveHeldVisual.transform.up,Vector3.up),Is.GreaterThan(.97f),item.name+" must use an upright grip rather than the wrist's rolled axes.");
        }
    }

    [UnityTest] public IEnumerator ElevatorCallWaitsThenDingsAndOpens()
    {
        arrival.Abort();Time.timeScale=1;
        var call=Object.FindObjectsByType<ElevatorCallButtonInteract>(FindObjectsSortMode.None).First(b=>b.ControlledDoor.GetComponentInChildren<ElevatorTeleporter>(true)?.ServiceState is ElevatorServiceState service&&!service.IsAt(b.ControlledDoor.GetComponentInChildren<ElevatorTeleporter>(true)));
        Set(call,"callDelaySeconds",.25f);var audio=(AudioSource)Get(call,"_audioSource");
        call.Interact(player.gameObject);Assert.That(call.IsCalling,Is.True);Assert.That(audio.isPlaying,Is.False);
        yield return new WaitForSecondsRealtime(.1f);Assert.That(call.ControlledDoor.IsAnimating||call.ControlledDoor.IsOpen,Is.False);
        yield return Until(()=>call.ControlledDoor.IsAnimating,3);Assert.That(audio.isPlaying,Is.True,"The arrival chime starts only after the call wait, with door opening.");
        yield return Until(()=>call.ControlledDoor.IsOpen,10);Assert.That(call.IsCalling,Is.False);
    }

    [UnityTest] public IEnumerator ElevatorPlaysOnlyTheConfiguredAudioSegmentBeforeArrival()
    {
        arrival.Abort();Time.timeScale=1;PlayerDataManager.Instance.Data.run.currentDay=2;
        var source=arrival.EscortElevator;var destination=source.DestinationElevator;
        var button=Object.FindObjectsByType<ElevatorButtonInteract>(FindObjectsSortMode.None).Single(b=>b.ControlledElevator==source);
        var ride=AudioClip.Create("Short travel SFX",44100,1,44100,false);var ding=AudioClip.Create("Arrival ding",11025,1,44100,false);
        Set(button,"rideMusic",ride);Set(button,"arrivalSfx",ding);Set(button,"buttonPressSfx",ding);Set(button,"rideSeconds",.5f);Set(button,"transferFadeSeconds",0f);
        yield return source.DoorController.OpenDoorsRoutine();PlacePlayer(source.transform.position);yield return Frames(2);
        button.Interact(player.gameObject);Assert.That(button.IsRiding,Is.True);
        Assert.That(Get(button,"_rideAudio"),Is.Null,"The ding must not play on pressing the departure button.");
        yield return Until(()=>destination.IsInsideCabin(player.GetComponent<CharacterController>().bounds.center),10);
        float transferred=Time.realtimeSinceStartup;var audio=(AudioSource)Get(button,"_rideAudio");
        Assert.That(audio.loop,Is.False);yield return new WaitForSecondsRealtime(.2f);
        Assert.That(destination.DoorController.IsOpen||destination.DoorController.IsAnimating,Is.False,"The doors stay closed during the configured audio segment.");
        yield return Until(()=>destination.DoorController.IsAnimating,5);
        Assert.That(Time.realtimeSinceStartup-transferred,Is.InRange(.35f,.9f),"The Inspector timer ends the segment before the one-second clip finishes.");
        yield return Until(()=>destination.DoorController.IsOpen,10);
        Object.Destroy(ride);Object.Destroy(ding);
    }

    [UnityTest] public IEnumerator CartStaysOnPlayableFloorWhenLoadingLegacyPositions()
    {
        arrival.Abort();Time.timeScale=1;
        var cart=Object.FindFirstObjectByType<PushableCart>();var staged=cart.transform.position;
        Physics.SyncTransforms();
        Assert.That(Physics.RaycastAll(staged+Vector3.up*.3f,Vector3.down,1f,~0,QueryTriggerInteraction.Ignore)
            .Any(h=>!h.transform.IsChildOf(cart.transform)&&h.normal.y>.9f),Is.True,"The cart must stand on the playable floor.");
        var props=Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
        var bin=props.Single(r=>r.name=="DECOR_Bin_Recycle_Body");var metal=props.Single(r=>r.name=="Cleaning_trolley_bin");
        var visual=cart.GetComponentsInChildren<Renderer>().Where(r=>!r.name.Contains("Guidance")).Select(r=>r.bounds).Aggregate((a,b)=>{a.Encapsulate(b);return a;});
        Assert.That(visual.max.z,Is.LessThan(bin.bounds.min.z));Assert.That(visual.min.z,Is.GreaterThan(metal.bounds.max.z),"Stage the cart between the bins and metal trolley shown in the reference.");
        var bridge=Object.FindFirstObjectByType<NightShiftJanitor.Save.GameplaySaveBridge>();
        var world=new GameplayWorldSaveData();object[] capture={world,null};
        Assert.That(bridge.GetType().GetMethod("CaptureWorld",Private).Invoke(bridge,capture),Is.EqualTo(true),capture[1]?.ToString());
        foreach(var legacy in new[]{new Vector3(-32,2.5f,-190),new Vector3(-647.8f,3.9744f,-201.3f),new Vector3(-600.5f,4.43f,-201.3f)})
        {
            world.cartLayoutVersion=2;world.cartPosition=legacy;object[] restore={world,null};
            Assert.That(bridge.GetType().GetMethod("RestoreWorld",Private).Invoke(bridge,restore),Is.EqualTo(true),restore[1]?.ToString());
            Assert.That(Vector3.Distance(cart.transform.position,staged),Is.LessThan(.01f));
        }
        world.cartLayoutVersion=3;world.cartPosition=staged+Vector3.forward;object[] current={world,null};
        Assert.That(bridge.GetType().GetMethod("RestoreWorld",Private).Invoke(bridge,current),Is.EqualTo(true));
        Assert.That(Vector3.Distance(cart.transform.position,world.cartPosition),Is.LessThan(.01f),"Current saves preserve where the player left the cart.");
        yield return null;
    }

    [UnityTest] public IEnumerator CartStaysHiddenUntilArrivalCabinDoorsFinishOpening()
    {
        arrival.Abort();Time.timeScale=1;
        var run=PlayerDataManager.Instance.Data.run;run.guardOrientationStep=4;run.firstWorkCartPushed=false;
        Object.FindFirstObjectByType<MissionSystem>().AcceptMission();
        Set(Object.FindFirstObjectByType<ShiftTimeManager>(),"_phase",ShiftPhase.IN_PROGRESS);
        var guidance=Object.FindFirstObjectByType<DayGuidance>();guidance.RestoreStage(4);
        var cabin=((ElevatorTeleporter)Get(guidance,"elevator")).DestinationElevator;
        var doors=cabin.DoorController;
        PlacePlayer(cabin.GetComponent<Collider>().bounds.center-Vector3.up);
        Assert.That(cabin.IsInsideCabin(player.GetComponent<CharacterController>().bounds.center),Is.True);
        Set(doors,"<IsOpen>k__BackingField",false);Set(doors,"<IsAnimating>k__BackingField",false);
        yield return new WaitForSecondsRealtime(.3f);
        var cart=(PushableCart)Get(guidance,"cart");var target=cart.GetComponent<GuidanceTarget>();
        Assert.That(target.IsHighlighted,Is.False,"Do not reveal the cart through the closed arrival doors.");
        Set(doors,"<IsOpen>k__BackingField",true);Set(doors,"<IsAnimating>k__BackingField",true);
        yield return new WaitForSecondsRealtime(.3f);
        Assert.That(target.IsHighlighted,Is.False,"Wait until opening has finished.");
        Set(doors,"<IsAnimating>k__BackingField",false);
        yield return new WaitForSecondsRealtime(.3f);
        Assert.That(target.IsHighlighted,Is.True,"Show the work cart once the player can see out of the cabin.");
    }

    [UnityTest] public IEnumerator SnatcherFootstepsFollowAnimationContactsAndStopWhenFrozen()
    {
        arrival.Abort();Time.timeScale=1;
        Set(Object.FindFirstObjectByType<ShiftTimeManager>(),"_phase",ShiftPhase.IN_PROGRESS);
        Object.FindFirstObjectByType<AbnormalEventDirector>().SetGameplayPaused(true);
        var encounter=Object.FindFirstObjectByType<WeepingAngelEncounter>();
        var brain=(WeepingAngelController)Get(encounter,"brain");
        Assert.That(encounter.TrySpawnForHunt(new Vector3(-604.5f,4.43f,-241.5f),null,out var reason,false),Is.True,reason);
        brain.enabled=false;
        Set(brain,"state",System.Enum.Parse(Get(brain,"state").GetType(),"Hunting"));
        var agent=brain.GetComponent<UnityEngine.AI.NavMeshAgent>();
        var audio=(AudioSource)Get(encounter,"footsteps");var clip=(AudioClip)Get(encounter,"footstepSfx");
        Assert.That(clip.length,Is.LessThan(.4f),"A single strike replaces the walking loop.");
        var late=encounter.GetType().GetMethod("LateUpdate",Private);
        agent.isStopped=false;agent.velocity=Vector3.forward;
        yield return null;
        Assert.That(brain.IsMoving,Is.True,"Allow a navigation update before checking foot contacts.");
        brain.animator.speed=0;audio.Stop();audio.clip=null;
        foreach(float phase in new[]{.2f,.49f,.51f,.9f,1.01f})
        {
            agent.isStopped=false;agent.velocity=Vector3.forward;
            brain.animator.Play(brain.huntState,0,phase);brain.animator.Update(0);
            late.Invoke(encounter,null);
            bool strike=phase==.51f||phase==1.01f;
            Assert.That(audio.clip,strike?Is.SameAs(clip):Is.Null,$"Foot contact phase {phase}, actual={brain.animator.GetCurrentAnimatorStateInfo(0).normalizedTime}, moving={brain.IsMoving}, tracking={Get(encounter,"_trackingFootsteps")}");
            if(strike){Assert.That(audio.loop,Is.False);audio.Stop();audio.clip=null;}
        }
        brain.SetPaused(true);late.Invoke(encounter,null);
        Assert.That(audio.isPlaying,Is.False);Assert.That(Get(encounter,"_trackingFootsteps"),Is.False);
        yield return null;
    }

    [UnityTest] public IEnumerator CartHighlightsBeforeTheClassroomDoorUntilPushed()
    {
        arrival.Abort();Time.timeScale=1;
        var run=PlayerDataManager.Instance.Data.run;run.guardOrientationStep=4;run.guardReturnedFromWork=true;run.firstWorkCartPushed=false;
        Object.FindFirstObjectByType<MissionSystem>().AcceptMission();
        var shift=Object.FindFirstObjectByType<NightShiftJanitor.Gameplay.TimeShift.ShiftTimeManager>();Set(shift,"_phase",NightShiftJanitor.Gameplay.TimeShift.ShiftPhase.IN_PROGRESS);
        var guidance=Object.FindFirstObjectByType<DayGuidance>();guidance.RestoreStage(4);
        var cart=Object.FindFirstObjectByType<PushableCart>();PlacePlayer(cart.transform.position+Vector3.left*2f);
        yield return new WaitForSecondsRealtime(.3f);
        var cartTarget=cart.GetComponent<GuidanceTarget>();var doorTarget=(GuidanceTarget)Get(guidance,"_doorTarget");
        Assert.That(cartTarget.IsHighlighted,Is.True,$"stage={guidance.Stage}, accepted={Object.FindFirstObjectByType<MissionSystem>().IsAccepted}, complete={Object.FindFirstObjectByType<MissionSystem>().AreAllObjectivesCompleted}, active={cartTarget.isActiveAndEnabled}, should={guidance.GetType().GetMethod("ShouldHighlight",Private).Invoke(guidance,new object[]{cartTarget,cartTarget})}, smilly={((SmillyFirstEntryEncounter)Get(guidance,"classroomSmilly")).IsVisible}");Assert.That(doorTarget.IsHighlighted,Is.False);
        cart.Interact(player.gameObject);yield return new WaitForSecondsRealtime(.3f);
        Assert.That(run.firstWorkCartPushed,Is.True);Assert.That(cartTarget.IsHighlighted,Is.False);
        Assert.That(doorTarget.IsHighlighted,Is.False,"Wait one second after the first push before highlighting the door.");
        yield return new WaitForSecondsRealtime(.9f);
        Assert.That(doorTarget.IsHighlighted,Is.True);
        cart.Release();guidance.RestoreStage(4);yield return new WaitForSecondsRealtime(.3f);
        Assert.That(doorTarget.IsHighlighted,Is.True,"Releasing the cart or restoring guidance must keep the completed cart step.");
    }

    [UnityTest] public IEnumerator CartPushedBeforeHallwayDialogueKeepsDoorHighlightAcrossCabinsAndRestore()
    {
        arrival.Abort();Time.timeScale=1;
        var run=PlayerDataManager.Instance.Data.run;
        run.guardOrientationStep=4;run.guardReturnedFromWork=false;run.firstWorkFloorLookSeen=false;run.firstWorkCartPushed=false;
        Object.FindFirstObjectByType<MissionSystem>().AcceptMission();
        var shift=Object.FindFirstObjectByType<ShiftTimeManager>();Set(shift,"_phase",ShiftPhase.PREPARING);
        var guidance=Object.FindFirstObjectByType<DayGuidance>();guidance.RestoreStage(2);
        var sourceCabin=((ElevatorTeleporter)Get(guidance,"elevator")).DoorController;
        Set(sourceCabin,"<IsRideReserved>k__BackingField",true);
        var cart=Object.FindFirstObjectByType<PushableCart>();PlacePlayer(cart.transform.position+Vector3.left*2f);
        cart.Interact(player.gameObject);cart.Release();
        Assert.That(run.firstWorkCartPushed,Is.True,"Record the push even before shift start / dialogue and without the configured cabin's Travelled callback.");
        PlayerDialogueUI.ShowThought("Khu này có hơi ảm đạm thì phải.");
        yield return new WaitForSecondsRealtime(.4f);
        var doorTarget=(GuidanceTarget)Get(guidance,"_doorTarget");
        Assert.That(guidance.Stage,Is.EqualTo(4));Assert.That(doorTarget.IsHighlighted,Is.False);
        cart.Interact(player.gameObject);cart.Release();guidance.RestoreStage(2);
        yield return new WaitForSecondsRealtime(.4f);
        Assert.That(doorTarget.IsHighlighted,Is.False,"No door highlight before the original one-second deadline.");
        yield return new WaitForSecondsRealtime(.4f);
        Assert.That(doorTarget.IsHighlighted,Is.True,"The first push starts the timer: no movement, floor trigger, completed dialogue, or shift start required; another push must not restart it.");
        Assert.That(cart.GetComponent<GuidanceTarget>().IsHighlighted,Is.False);
        guidance.RestoreStage(2);run.firstWorkFloorLookSeen=true;PlayerDialogueUI.Current.Clear();
        yield return new WaitForSecondsRealtime(.4f);
        Assert.That(doorTarget.IsHighlighted,Is.True,"A restored legacy stage and completed dialogue must not lose the door highlight.");
    }

    [UnityTest] public IEnumerator WorkFloorArrivalThroughAnotherCabinStillHighlightsCartFirst()
    {
        arrival.Abort();Time.timeScale=1;
        var run=PlayerDataManager.Instance.Data.run;run.guardOrientationStep=4;run.firstWorkFloorLookSeen=false;run.firstWorkCartPushed=false;
        Object.FindFirstObjectByType<MissionSystem>().AcceptMission();
        Set(Object.FindFirstObjectByType<ShiftTimeManager>(),"_phase",ShiftPhase.IN_PROGRESS);
        var guidance=Object.FindFirstObjectByType<DayGuidance>();guidance.RestoreStage(2);
        var cart=Object.FindFirstObjectByType<PushableCart>();PlacePlayer(cart.transform.position+Vector3.left*2f);
        yield return new WaitForSecondsRealtime(.4f);
        Assert.That(guidance.Stage,Is.EqualTo(4));Assert.That(cart.GetComponent<GuidanceTarget>().IsHighlighted,Is.True);
        Assert.That(((GuidanceTarget)Get(guidance,"_doorTarget")).IsHighlighted,Is.False);
    }

    [UnityTest] public IEnumerator RestroomHallLightsIlluminateHallwayWithRoomLightsOff()
    {
        arrival.Abort();Time.timeScale=1;
        Object.FindFirstObjectByType<AbnormalEventDirector>().SetGameplayPaused(true);
        Object.FindFirstObjectByType<SmillyFirstEntryEncounter>().enabled=false;
        Object.FindFirstObjectByType<MarceClassroomEncounter>().enabled=false;
        var clock=Object.FindFirstObjectByType<ShiftTimeManager>();clock.DevPaused=true;
        PlacePlayer(new Vector3(-610.9f,4.43f,-243f));player.transform.rotation=Quaternion.LookRotation(Vector3.left);
        var look=player.GetComponent<PlayerLook>();look.CancelFocus();look.RestoreCameraPitch(0);
        player.LockScriptedControls(clock,true);LightingModeController.NotifyTeleported(player.transform);
        var regions=Object.FindFirstObjectByType<RoomLightingRegions>();
        Assert.That(regions.MaskAt(new Vector3(-618f,5f,-243f)),Is.EqualTo(3u),"The passage belongs to Hallway, rather than either neighbouring room.");
        Assert.That(regions.MaskAt(new Vector3(-618f,5f,-237f)),Is.EqualTo(8193u));
        Assert.That(regions.MaskAt(new Vector3(-618f,5f,-249f)),Is.EqualTo(1048577u));
        var lights=Object.FindObjectsByType<Light>(FindObjectsInactive.Include,FindObjectsSortMode.None);
        var states=lights.Select(l=>l.enabled).ToArray();var hall=lights.Where(l=>l.name.StartsWith("Restroom Hall Light")).ToArray();
        Assert.That(hall.Length,Is.EqualTo(2));
        var mode=Object.FindFirstObjectByType<LightingModeController>();mode.enabled=false;
        var camera=look.PlayerCamera.GetComponent<Camera>();var previous=camera.targetTexture;
        var rt=new RenderTexture(800,450,24,RenderTextureFormat.ARGB32);rt.Create();camera.targetTexture=rt;
        var oldActive=RenderTexture.active;var texture=new Texture2D(800,450,TextureFormat.RGB24,false);
        try
        {
            foreach(var light in lights)light.enabled=hall.Contains(light);
            yield return Frames(5);
            double lit=Capture("wc-hall-on");
            foreach(var light in hall)light.enabled=false;
            yield return Frames(4);
            double dark=Capture("wc-hall-off");
            System.IO.File.WriteAllText("Logs/restroom-guidance-checks/render-comparison.txt",$"On={lit:F4}, Off={dark:F4}");
            Assert.That(lit,Is.GreaterThan(dark+2),"The existing hall lights must visibly illuminate the passage with every classroom / toilet light off.");
        }
        finally
        {
            for(int i=0;i<lights.Length;i++)if(lights[i])lights[i].enabled=states[i];
            mode.enabled=true;player.UnlockScriptedControls(clock);camera.targetTexture=previous;RenderTexture.active=oldActive;
            rt.Release();Object.Destroy(rt);Object.Destroy(texture);
        }
        double Capture(string name)
        {
            camera.Render();RenderTexture.active=rt;texture.ReadPixels(new Rect(0,0,800,450),0,0);texture.Apply();
            System.IO.File.WriteAllBytes("Logs/restroom-guidance-checks/"+name+".png",texture.EncodeToPNG());
            double sum=0;int count=0;for(int x=200;x<600;x++)for(int y=40;y<170;y++){var c=texture.GetPixel(x,y);sum+=(c.r+c.g+c.b)/3;count++;}
            return sum/count*255;
        }
    }

    [UnityTest] public IEnumerator NorthBOffPanelReceivesThePlayersHeldFlashlight()
    {
        arrival.Abort();Time.timeScale=1;
        Object.FindFirstObjectByType<AbnormalEventDirector>().SetGameplayPaused(true);
        Object.FindFirstObjectByType<SmillyFirstEntryEncounter>().enabled=false;
        var shift=Object.FindFirstObjectByType<ShiftTimeManager>();shift.DevPaused=true;
        PlacePlayer(new Vector3(-596.53f,4.43f,-244.1f));
        player.LockScriptedControls(shift,true);
        var look=player.GetComponent<PlayerLook>();look.FocusOn(new Vector3(-596.53f,9.30f,-242.24f),.01f);
        var inventory=InventorySystem.Instance;
        Assert.That(inventory.TryAddItemToHand(AssetDatabase.LoadAssetAtPath<ItemDataSO>("Assets/_Project/Settings/Items/UsableItems/FlashLight.asset")),Is.True);
        var held=inventory.ActiveHeldVisual.GetComponentInChildren<NightShiftJanitor.Gameplay.Items.FlashlightHeldVisual>();
        LightingModeController.NotifyTeleported(player.transform);
        foreach(var sw in Object.FindObjectsByType<LightSwitchInteract>(FindObjectsSortMode.None))sw.SetLights(false);
        yield return new WaitForSecondsRealtime(.5f);
        var camera=look.PlayerCamera.GetComponent<Camera>();var previous=camera.targetTexture;
        var rt=new RenderTexture(600,400,24,RenderTextureFormat.ARGB32);rt.Create();camera.targetTexture=rt;
        var old=RenderTexture.active;var texture=new Texture2D(600,400,TextureFormat.RGB24,false);
        System.IO.Directory.CreateDirectory("Logs/door-wall-lighting");
        var rows=new System.Collections.Generic.List<string>();double dark=0,lit=0,ceilingLit=0;
        try
        {
            held.SetLit(false);yield return Frames(4);dark=CaptureHeldPanel("off");
            held.SetLit(true);yield return Frames(12);lit=CaptureHeldPanel("on");
            ceilingLit=SampleAt(new Vector3(-596.53f,9.32f,-241.55f));
            held.BeamLight.shadows=LightShadows.None;yield return Frames(5);CaptureHeldPanel("without-shadows");
            rows.Add($"beam={held.BeamLight.transform.position}, direction={held.BeamLight.transform.forward}, intensity={held.BeamLight.intensity}, layer={held.BeamLight.GetUniversalAdditionalLightData().renderingLayers}, ceilingLit={ceilingLit:F3}");
            System.IO.File.WriteAllLines("Logs/door-wall-lighting/north-b-held-flashlight.txt",rows);
            Assert.That(dark,Is.GreaterThan(10),"The off ceiling panel must receive indoor ambient light instead of turning black.");
            Assert.That(lit,Is.GreaterThan(dark+100),"The actual held flashlight illuminates the unlit panel immediately before North_B.");
            Assert.That(ceilingLit,Is.GreaterThan(150),"The ceiling reference point must lie inside the lit flashlight beam.");
            Assert.That(lit,Is.GreaterThan(ceilingLit*.65),"The off ceiling panel must not be darkened relative to the surrounding ceiling.");
        }
        finally{player.UnlockScriptedControls(shift);camera.targetTexture=previous;RenderTexture.active=old;Object.Destroy(rt);Object.Destroy(texture);}
        double CaptureHeldPanel(string name)
        {
            camera.Render();RenderTexture.active=rt;texture.ReadPixels(new Rect(0,0,600,400),0,0);texture.Apply();
            System.IO.File.WriteAllBytes("Logs/door-wall-lighting/north-b-held-"+name+".png",texture.EncodeToPNG());
            Vector3 p=camera.WorldToViewportPoint(new Vector3(-596.53f,9.30f,-242.24f));
            double value=SampleViewport(p);rows.Add($"{name}: mean={value:F3}, viewport={p}");return value;
        }
        double SampleAt(Vector3 worldPos)=>SampleViewport(camera.WorldToViewportPoint(worldPos));
        double SampleViewport(Vector3 p)
        {
            int x0=Mathf.RoundToInt(p.x*600),y0=Mathf.RoundToInt(p.y*400);double sum=0;int count=0;
            for(int x=x0-5;x<x0+5;x++)for(int y=y0-5;y<y0+5;y++)if(x>=0&&x<600&&y>=0&&y<400){var c=texture.GetPixel(x,y);sum+=(c.r+c.g+c.b)/3;count++;}
            return sum/Mathf.Max(1,count)*255;
        }
    }

    [UnityTest] public IEnumerator SharedDoorWallsAndOffPanelsReceiveLightFromVisibleSide()
    {
        arrival.Abort();Time.timeScale=1;
        Object.FindFirstObjectByType<AbnormalEventDirector>().SetGameplayPaused(true);
        Object.FindFirstObjectByType<SmillyFirstEntryEncounter>().enabled=false;
        PlacePlayer(new Vector3(-604.84f,4.44f,-221.8f));LightingModeController.NotifyTeleported(player.transform);
        yield return Frames(4);
        var mode=Object.FindFirstObjectByType<LightingModeController>();mode.enabled=false;
        foreach(var sw in Object.FindObjectsByType<LightSwitchInteract>(FindObjectsSortMode.None))sw.SetLights(false);
        foreach(var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))l.enabled=false;
        foreach(var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            if(r.name.StartsWith("Cubicle_front_door")||r.name.StartsWith("Cubicle_metal_frame"))
                Assert.That(r.renderingLayerMask&(2u|1048576u),Is.EqualTo(1048576u),r.name);
        var root=new GameObject("Temporary receiver light probe");var camera=root.AddComponent<Camera>();
        camera.CopyFrom(player.GetComponentInChildren<Camera>());camera.enabled=false;
        var lamp=root.AddComponent<Light>();lamp.type=LightType.Spot;lamp.range=12;lamp.intensity=5;lamp.spotAngle=90;
        lamp.shadows=LightShadows.None;lamp.GetUniversalAdditionalLightData().renderingLayers=2u;
        var rt=new RenderTexture(600,400,24,RenderTextureFormat.ARGB32);rt.Create();camera.targetTexture=rt;
        var old=RenderTexture.active;var texture=new Texture2D(600,400,TextureFormat.RGB24,false);
        System.IO.Directory.CreateDirectory("Logs/door-wall-lighting");
        const string phase="verified";
        var results=new System.Collections.Generic.List<string>();
        try
        {
            double outer=0,inner=0,sillOutside=0,sillInside=0,eastGlassOutside=0,eastGlassInside=0,panel=0;
            foreach(var item in new[]{
                ("outside",new Vector3(-594.5f,6.5f,-241.7f),new Vector3(-594.5f,8.95f,-245.59f),2u),
                ("inside",new Vector3(-594.5f,6.5f,-250.5f),new Vector3(-594.5f,8.95f,-245.97f),131072u),
                ("sill-outside",new Vector3(-598.1f,5.4f,-242.5f),new Vector3(-598.1f,5.07f,-245.60f),2u),
                ("sill-inside",new Vector3(-598.1f,5.4f,-249.5f),new Vector3(-598.1f,5.07f,-245.96f),131072u),
                ("east-upper-glass-outside",new Vector3(-608.0f,7.2f,-222.22f),new Vector3(-610.22f,7.2f,-222.22f),2u),
                ("east-upper-glass-inside",new Vector3(-613.0f,7.2f,-222.22f),new Vector3(-610.32f,7.2f,-222.22f),8192u),
                ("off-panel",new Vector3(-596.53f,6.3f,-244.1f),new Vector3(-596.53f,9.28f,-242.24f),2u)})
            {
                root.transform.SetPositionAndRotation(item.Item2,Quaternion.LookRotation(item.Item3-item.Item2));
                lamp.GetUniversalAdditionalLightData().renderingLayers=item.Item4;
                lamp.enabled=false;yield return Frames(3);double dark=CaptureReceiver(item.Item1+"-dark");
                lamp.enabled=true;yield return Frames(3);double lit=CaptureReceiver(item.Item1+"-lit");
                double delta=lit-dark;
                results.Add($"{item.Item1}: dark={dark:F3}, lit={lit:F3}, delta={delta:F3}");
                switch(item.Item1)
                {
                    case "outside": outer=delta; break;
                    case "inside": inner=delta; break;
                    case "sill-outside": sillOutside=delta; break;
                    case "sill-inside": sillInside=delta; break;
                    case "east-upper-glass-outside": eastGlassOutside=delta; break;
                    case "east-upper-glass-inside": eastGlassInside=delta; break;
                    case "off-panel": panel=delta; break;
                }
            }
            System.IO.File.WriteAllLines("Logs/door-wall-lighting/"+phase+"-render.txt",results);
            Assert.That(outer,Is.GreaterThan(5),"The outer header receives Hallway lighting.");
            Assert.That(inner,Is.GreaterThan(5),"The inner header receives classroom lighting.");
            Assert.That(sillOutside,Is.GreaterThan(5),"The outer sill receives Hallway lighting.");
            Assert.That(sillInside,Is.GreaterThan(5),"The inner sill receives classroom lighting.");
            Assert.That(eastGlassOutside,Is.GreaterThan(5),"East_Upper outer fixed glass receives Hallway lighting.");
            Assert.That(eastGlassInside,Is.GreaterThan(5),"East_Upper inner fixed glass receives classroom lighting.");
            Assert.That(panel,Is.GreaterThan(5),"An unlit diffuser still receives a flashlight; only its emission is off.");
        }
        finally{camera.targetTexture=null;RenderTexture.active=old;Object.Destroy(rt);Object.Destroy(texture);Object.Destroy(root);}
        double CaptureReceiver(string name)
        {
            camera.Render();RenderTexture.active=rt;texture.ReadPixels(new Rect(0,0,600,400),0,0);texture.Apply();
            System.IO.File.WriteAllBytes("Logs/door-wall-lighting/"+phase+"-"+name+".png",texture.EncodeToPNG());
            double sum=0;for(int x=294;x<306;x++)for(int y=194;y<206;y++){var c=texture.GetPixel(x,y);sum+=(c.r+c.g+c.b)/3;}
            return sum/144*255;
        }
    }

    [UnityTest] public IEnumerator NorthBDoorOutlineActuallyRendersAfterCartPush()
    {
        arrival.Abort();Time.timeScale=1;
        var run=PlayerDataManager.Instance.Data.run;run.guardOrientationStep=4;run.guardReturnedFromWork=false;run.firstWorkFloorLookSeen=false;run.firstWorkCartPushed=false;
        Object.FindFirstObjectByType<MissionSystem>().AcceptMission();
        var shift=Object.FindFirstObjectByType<ShiftTimeManager>();Set(shift,"_phase",ShiftPhase.IN_PROGRESS);shift.DevPaused=true;
        Object.FindFirstObjectByType<AbnormalEventDirector>().SetGameplayPaused(true);
        var guidance=Object.FindFirstObjectByType<DayGuidance>();guidance.RestoreStage(4);
        var cart=Object.FindFirstObjectByType<PushableCart>();PlacePlayer(cart.transform.position+Vector3.left*2f);
        cart.Interact(player.gameObject);cart.Release();
        PlacePlayer(new Vector3(-604.5f,4.43f,-241.5f));
        var look=player.GetComponent<PlayerLook>();look.CancelFocus();look.RestoreCameraPitch(0f);
        player.transform.rotation=Quaternion.LookRotation(new Vector3(.65f,0,-.75f));player.LockScriptedControls(shift,true);
        LightingModeController.NotifyTeleported(player.transform);
        yield return new WaitForSecondsRealtime(1.2f);
        var target=(GuidanceTarget)Get(guidance,"_doorTarget");var door=(ClassroomHidingDoor)Get(guidance,"_classroomDoor");
        var rows=new System.Text.StringBuilder();rows.AppendLine($"stage={guidance.Stage},cart={run.firstWorkCartPushed},highlight={target.IsHighlighted},target={target.name},pos={target.transform.position},outlines={target.OutlineRenderers.Count}");
        foreach(var d in Object.FindObjectsByType<ClassroomHidingDoor>(FindObjectsSortMode.None))
            if((bool)d.GetType().GetMethod("BelongsToRoomAt",Private).Invoke(d,new object[]{new Vector3(-580.53f,6.87f,-253.535f)}))
                rows.AppendLine($"NorthB door {d.name} at {d.transform.position}");
        foreach(var r in target.OutlineRenderers)
        {
            var mesh=r.GetComponent<MeshFilter>().sharedMesh;var block=new MaterialPropertyBlock();r.GetPropertyBlock(block);
            rows.AppendLine($"outline {r.transform.parent.name}: enabled={r.enabled},active={r.gameObject.activeInHierarchy},bounds={r.bounds},meshBounds={mesh.bounds},verts={mesh.vertexCount},axis={block.GetVector("_GuidanceFlatAxis")},front={block.GetFloat("_GuidanceFrontOnly")}");
        }
        System.IO.File.WriteAllText("Logs/north-b-highlight-checks/render-state.txt",rows.ToString());
        Assert.That(target.IsHighlighted,Is.True);
        var camera=look.PlayerCamera.GetComponent<Camera>();var previous=camera.targetTexture;var active=RenderTexture.active;
        var rt=new RenderTexture(900,500,24,RenderTextureFormat.ARGB32);rt.Create();camera.targetTexture=rt;
        var texture=new Texture2D(900,500,TextureFormat.RGB24,false);
        try
        {
            yield return Frames(5);camera.Render();RenderTexture.active=rt;texture.ReadPixels(new Rect(0,0,900,500),0,0);texture.Apply();
            System.IO.File.WriteAllBytes("Logs/north-b-highlight-checks/north-b-door.png",texture.EncodeToPNG());
            int cyan=texture.GetPixels().Count(c=>c.g>.5f&&c.b>.35f&&c.g>c.r*1.5f&&c.b>c.r*1.3f);
            System.IO.File.AppendAllText("Logs/north-b-highlight-checks/render-state.txt","cyanPixels="+cyan);
            Assert.That(cyan,Is.GreaterThan(50),"The North_B doorway must have a visible cyan outline from the player's corridor view, not only IsHighlighted=true.");
        }
        finally{camera.targetTexture=previous;RenderTexture.active=active;rt.Release();Object.Destroy(rt);Object.Destroy(texture);player.UnlockScriptedControls(shift);}
    }

    [UnityTest] public IEnumerator EscortCameraUsesAnimatedEyeSocketAndClampsBothSides()
    {
        arrival.Abort();Time.timeScale=1;
        var look=player.GetComponent<PlayerLook>();look.RestoreCameraPitch(60);look.SetScriptedFreeLook(true);look.SetScriptedLookHeading(Vector3.forward);
        var animator=player.GetComponentInChildren<Animator>();animator.enabled=false;
        var head=(Transform)Get(look,"_headBone");var originalHead=head.position;head.position-=Vector3.up*.8f;
        foreach(float side in new[]{1f,-1f})
        {
            for(int i=0;i<5;i++){look.ProcessLook(new Vector2(side*10000,0));yield return null;}
            typeof(PlayerLook).GetMethod("LateUpdate",Private).Invoke(look,null);
            Assert.That(Mathf.DeltaAngle(0,look.PlayerCamera.eulerAngles.y),Is.EqualTo(side*90f).Within(.1f));
            var holder=(Transform)Get(look,"_cameraHolder");
            var eye=head.position+player.transform.TransformVector((Vector3)Get(look,"headEyeOffset"))+
                holder.TransformVector((Vector3)Get(look,"_freeLookRestCameraLocalPosition"));
            Assert.That(Vector3.Distance(look.PlayerCamera.position,eye),Is.LessThan(.01f),"Escort uses the same animated eye socket as manual movement, including when the head moves.");
            Assert.That(Mathf.Abs(Vector3.Dot(look.PlayerCamera.forward,Vector3.up)),Is.LessThan(.01f),"The escort starts looking straight ahead, rather than keeping the notebook's downward pitch.");
        }
        head.position=originalHead;animator.enabled=true;look.SetScriptedFreeLook(false);
    }

    [UnityTest] public IEnumerator GuardUsesTheArmOnTheTargetsSide()
    {
        arrival.Abort();Time.timeScale=1;guard.SetWalking(0f);
        foreach(float side in new[]{-1f,1f})
        {
            var target=guard.transform.position+guard.transform.right*side*4+guard.transform.forward*2+Vector3.up*2.4f;
            guard.SetGesture(GuardPresentation.Gesture.Point,target);
            yield return Until(()=>(float)Get(guard,"reachWeight")>=.999f,3);
            yield return Frames(2);
            Assert.That(guard.Hand.name,Is.EqualTo(side<0?"Hand.L":"Hand.R"));
            Assert.That(Vector3.Dot(guard.FingerDirection,(target-guard.HandPosition).normalized),Is.GreaterThan(.95f),$"side={side}, weight={Get(guard,"reachWeight")}");
            Assert.That(Vector3.Dot(guard.HandPosition-guard.transform.position,guard.transform.right)*side,Is.GreaterThan(0),"The pointing arm must stay on the target's side of the torso.");
        }
        guard.SetGesture(GuardPresentation.Gesture.None,Vector3.zero);
    }

    [UnityTest] public IEnumerator UpstairsCallButtonOpensDoorsThroughPlayerInteraction()
    {
        arrival.Abort();Time.timeScale=1;
        var upstairs=arrival.EscortElevator.DestinationElevator;
        var call=Object.FindObjectsByType<ElevatorCallButtonInteract>(FindObjectsSortMode.None)
            .Single(b=>(Object)Get(b,"doorController")==upstairs.DoorController);
        var surface=call.GetComponent<Collider>();
        var floor=surface.bounds.center+upstairs.ExitDirection*1.2f;floor.y=upstairs.transform.position.y;
        PlacePlayer(floor);yield return Frames(4);
        var camera=player.GetComponent<PlayerLook>().PlayerCamera;camera.rotation=Quaternion.LookRotation(surface.bounds.center-camera.position);
        var interaction=player.GetComponent<PlayerInteraction>();
        Assert.That(typeof(PlayerInteraction).GetMethod("ResolveInteractable",Private).Invoke(interaction,new object[]{new Ray(camera.position,camera.forward)}),Is.SameAs(call));
        interaction.ProcessInteraction(false,false);interaction.ProcessInteraction(true,false);
        yield return Until(()=>upstairs.DoorController.IsOpen,10);
    }

    [UnityTest] public IEnumerator CompletedShiftCanBeHandedInWithoutParkingCart()
    {
        arrival.Abort();var mission=Object.FindFirstObjectByType<MissionSystem>();mission.AcceptMission();
        var shift=Object.FindFirstObjectByType<ShiftTimeManager>();shift.TryStartShift();
        var data=new GameplayMissionSaveData();mission.CaptureSaveData(data);
        foreach(var state in mission.ObjectiveStates)
        {
            var saved=data.objectives.Find(o=>o.objectiveId==(int)state.Defintion.ObjectiveId);
            saved.progress=state.Defintion.TargetAmount;saved.active=true;
        }
        data.completed=true;Assert.That(mission.RestoreSaveData(data),Is.True);
        var cart=Object.FindFirstObjectByType<PushableCart>();Assert.That(cart.transform.position.x,Is.LessThan(-500));
        var notebook=Object.FindFirstObjectByType<ShiftNotebook>();var preview=(MissionPreview)Get(notebook,"missionPreview");
        notebook.Interact(player.gameObject);Set(preview,"shiftWage",0);Set(preview,"shiftStressRelief",0f);
        var button=(UnityEngine.UI.Button)Get(preview,"endShiftButton");Assert.That(button.gameObject.activeInHierarchy,Is.True);
        button.onClick.Invoke();Assert.That(shift.CurrentPhase,Is.EqualTo(ShiftPhase.ENDED));yield return null;
    }

    [UnityTest] public IEnumerator GuardDetoursAroundCartBlockingNotebookRoute()
    {
        yield return Choose("ChooseIdentity",0);yield return Until(()=>arrival.Stage=="Escort",30);
        var path=arrival.EscortPath;int segment=0;
        for(int i=1;i<path.Length-1;i++)if(Vector3.Distance(path[i],path[i+1])>Vector3.Distance(path[segment],path[segment+1]))segment=i;
        var direction=Vector3.ProjectOnPlane(path[segment+1]-path[segment],Vector3.up).normalized;
        var middle=(path[segment]+path[segment+1])*.5f;
        var cart=Object.FindFirstObjectByType<PushableCart>();cart.Release();
        var rb=cart.GetComponent<Rigidbody>();rb.isKinematic=true;
        middle.y=guard.GetComponent<CharacterController>().bounds.min.y+.82f;PlaceCartCenter(cart,middle);
        var parked=cart.BodyCenter;float detour=0f;
        float deadline=Time.realtimeSinceStartup+90;
        while(arrival.IsPlaying&&Time.realtimeSinceStartup<deadline)
        {
            Vector3 offset=Vector3.ProjectOnPlane(guard.transform.position-middle,Vector3.up);
            if(Mathf.Abs(Vector3.Dot(offset,direction))<2f)
                detour=Mathf.Max(detour,Vector3.ProjectOnPlane(offset,direction).magnitude);
            yield return null;
        }
        Assert.That(arrival.Stage,Is.EqualTo("AwaitNotebook"),"A parked cart must not stall or cancel the escort.");
        Assert.That(detour,Is.GreaterThan(.65f),"The guard must walk around the cart rather than through it.");
        Assert.That(Vector3.Distance(cart.BodyCenter,parked),Is.LessThan(.05f));
    }

    [UnityTest] public IEnumerator MouseAndEnterRevealThenAdvanceDialogueWithoutSkippingChoices()
    {
        arrival.Abort();Time.timeScale=1f;
        var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        var mouse=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        var ui=PlayerDialogueUI.ShowConversation("Guard",("This is a long first line which should reveal immediately when clicked.",false),("This is the second long line which should stay until a separate input advances it.",false));
        var update=ui.GetType().GetMethod("Update",Private);
        void Click(bool pressed)
        {
            var state=new UnityEngine.InputSystem.LowLevel.MouseState();if(pressed)state=state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left);
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse,state);UnityEngine.InputSystem.InputSystem.Update();update.Invoke(ui,null);
        }
        void Enter(bool pressed)
        {
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,pressed?new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Enter):new UnityEngine.InputSystem.LowLevel.KeyboardState());
            UnityEngine.InputSystem.InputSystem.Update();update.Invoke(ui,null);
        }
        try
        {
            yield return Frames(2);Assert.That(ui.IsRevealing,Is.True);
            Click(true);yield return Frames(2);Assert.That(ui.IsRevealing,Is.False);
            Assert.That((string)Get(ui,"_currentLine"),Does.Contain("first line"));
            Click(false);yield return null;Enter(true);yield return Frames(2);
            Assert.That((string)Get(ui,"_currentLine"),Does.Contain("second long line"));
            Assert.That(ui.IsRevealing,Is.True,"Advancing must not also reveal the next line.");
            Enter(false);yield return null;Time.timeScale=0f;Click(true);yield return Frames(2);
            Assert.That(ui.IsRevealing,Is.True,"Pause must ignore dialogue advance input.");
            Click(false);Time.timeScale=1f;yield return null;Enter(true);yield return Frames(2);
            Assert.That(ui.IsRevealing,Is.False);
            Enter(false);yield return null;ui.Clear();int selected=-1;
            PlayerDialogueUI.ShowChoices(i=>selected=i,"First response","Second response");yield return Frames(2);
            ui.AdvanceDialogue();Assert.That(selected,Is.EqualTo(-1));Assert.That(ui.IsChoosing,Is.True);
        }
        finally
        {
            ui.Clear();Time.timeScale=1f;UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);
        }
    }

    [UnityTest] public IEnumerator GuardStaysCenteredDuringIdentityConversation()
    {
        yield return Until(()=>arrival.Stage=="ChooseIdentity"&&PlayerDialogueUI.Current&&PlayerDialogueUI.Current.IsChoosing,40);
        Time.timeScale=1f;
        var camera=player.GetComponent<PlayerLook>().PlayerCamera.GetComponent<Camera>();
        var animator=(Animator)Get(player.GetComponent<NightShiftJanitor.Core.Animation.PlayerAnimationPresenter>(),"animator");
        for(int frame=0;frame<35;frame++)
        {
            yield return null;
            var screen=camera.WorldToViewportPoint(guard.FacePosition);
            Assert.That(animator.GetFloat("Speed"),Is.LessThan(.001f),"The player must be idle while reading dialogue.");
            Assert.That(Vector3.ProjectOnPlane(player.GetComponent<PlayerMovement>().CurrentVelocity,Vector3.up).magnitude,Is.LessThan(.001f));
            Assert.That(screen.z,Is.GreaterThan(0));
            Assert.That(screen.x,Is.EqualTo(.5f).Within(.025f),"The guard's face must stay horizontally centered after the eye socket moves.");
            Assert.That(screen.y,Is.EqualTo(.5f).Within(.025f));
        }
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"NSJ_Guard_Centered_Conversation.png"));
        yield return Frames(2);PlayerDialogueUI.Current.SelectChoice(0);Time.timeScale=5f;
        yield return Until(()=>arrival.Stage=="Escort",30);
        Assert.That((bool)Get(arrival,"keepGuardInFrame"),Is.False,"Walking must release the dialogue camera.");
    }

    [UnityTest] public IEnumerator GuardCanBeTalkedToThroughPlayerInteractionRay()
    {
        yield return Choose("ChooseIdentity",0);yield return Until(()=>arrival.Stage=="Escort",30);
        Assert.That(arrival.SkipArrivalStage(),Is.True);
        var collider=guard.GetComponent<CharacterController>();
        var interaction=player.GetComponent<PlayerInteraction>();
        var view=player.GetComponent<PlayerLook>().PlayerCamera;
        void AimAtGuard()
        {
            view.rotation=Quaternion.LookRotation(collider.bounds.center-view.position);
            Physics.SyncTransforms();
            Assert.That(Physics.Raycast(new Ray(view.position,view.forward),out var hit,2f,1<<LayerMask.NameToLayer("Interactable"),QueryTriggerInteraction.Collide),Is.True);
            Assert.That(hit.collider.GetComponentInParent<GuardPresentation>(),Is.SameAs(guard));
        }
        var floor=guard.transform.position+guard.transform.forward*1.7f;floor.y=collider.bounds.min.y;
        PlacePlayer(floor);yield return Frames(2);AimAtGuard();
        interaction.ProcessInteraction(false,false);interaction.ProcessInteraction(true,false);
        Assert.That(arrival.IsPlaying,Is.True,"E on the guard collider must start dialogue.");
        Assert.That(arrival.Stage,Is.EqualTo("GuardAfterNotebook"));
        yield return Until(()=>!arrival.IsPlaying,15);Assert.That(arrival.OrientationStep,Is.EqualTo(1));
        var notebook=Object.FindFirstObjectByType<ShiftNotebook>();notebook.Interact(player.gameObject);
        Object.FindFirstObjectByType<MissionPreview>().Accept();yield return Frames(2);
        AimAtGuard();interaction.ProcessInteraction(false,false);interaction.ProcessInteraction(true,false);
        Assert.That(arrival.IsPlaying,Is.True);
        yield return Until(()=>arrival.Stage=="ElevatorEscort",30);
        Assert.That(arrival.OrientationStep,Is.EqualTo(2),"Talking with E after signing in must start the escort without a cart.");
        arrival.Abort();
    }

    [UnityTest] public IEnumerator GuardHeadFollowsNearbyPlayerAndReturnsToRestBeyondTenMetres()
    {
        arrival.Abort();var run=PlayerDataManager.Instance.Data.run;run.currentDay=2;run.campusArrivalDay=2;arrival.TryBegin();
        Time.timeScale=1;Time.captureFramerate=30;
        guard.Animator.enabled=false;
        var head=(Transform)Get(guard,"head");
        var far=guard.transform.position+guard.transform.forward*12f;far.y=arrival.EntrancePath[0].y;PlacePlayer(far);
        yield return Frames(35);
        Quaternion rest=head.localRotation;Vector3 forwardInHead=head.InverseTransformDirection(guard.transform.forward);
        var near=guard.transform.position+guard.transform.forward*4f+guard.transform.right*4f;near.y=arrival.EntrancePath[0].y;PlacePlayer(near);
        yield return Frames(35);
        Assert.That(Quaternion.Angle(rest,head.localRotation),Is.GreaterThan(20f));
        Vector3 towardPlayer=player.GetComponent<PlayerLook>().PlayerCamera.position-head.position;
        Assert.That(Vector3.Dot(head.TransformDirection(forwardInHead),towardPlayer.normalized),Is.GreaterThan(.97f));
        Quaternion tracking=head.localRotation;
        yield return Frames(35);
        Assert.That(Quaternion.Angle(tracking,head.localRotation),Is.LessThan(1f),"An unkeyed head must not accumulate extra rotation.");
        PlacePlayer(far);yield return Frames(35);
        Assert.That(Quaternion.Angle(rest,head.localRotation),Is.LessThan(.1f),"Outside ten metres, return to the original idle pose.");
        guard.Animator.enabled=true;
    }

    [UnityTest] public IEnumerator ElevatorEscortAllowsFreeLookWithoutCart()
    {
        arrival.Abort();PlayerDataManager.Instance.Data.run.guardOrientationStep=2;
        Object.FindFirstObjectByType<MissionSystem>().AcceptMission();
        var forward=Vector3.ProjectOnPlane(arrival.ElevatorPath[1]-arrival.ElevatorPath[0],Vector3.up).normalized;
        PlacePlayer(arrival.ElevatorPath[0]-forward*2f);arrival.TryBegin();yield return Frames(3);
        Assert.That(arrival.Stage,Is.EqualTo("ElevatorEscort"));Assert.That(player.IsScriptedMovementLocked,Is.True);
        Assert.That(player.IsScriptedLookLocked,Is.False);
        var look=player.GetComponent<PlayerLook>();look.ProcessLook(new Vector2(200,-50));yield return null;
        var view=look.PlayerCamera.rotation;player.transform.Rotate(Vector3.up*70);yield return Frames(6);
        Assert.That(Quaternion.Angle(view,look.PlayerCamera.rotation),Is.LessThan(.2f));
        Assert.That(Object.FindFirstObjectByType<PushableCart>().transform.position.x,Is.LessThan(-500));
        arrival.Abort();Assert.That(player.HasScriptedControls,Is.False);
    }

    [UnityTest] public IEnumerator HoldingEscapeSkipsElevatorEscortWithoutMovingUpstairsCart()
    {
        arrival.TickSkipHold(true,3.1f);Assert.That(arrival.Stage,Is.EqualTo("GuardApproach"));
        arrival.TickSkipHold(false,0f);arrival.Abort();
        PlayerDataManager.Instance.Data.run.guardOrientationStep=2;Object.FindFirstObjectByType<MissionSystem>().AcceptMission();
        PlacePlayer(arrival.ElevatorPath[0]);arrival.TryBegin();yield return Frames(3);
        var cart=Object.FindFirstObjectByType<PushableCart>();var parked=cart.transform.position;
        Assert.That(arrival.CanSkipWalk,Is.True);arrival.TickSkipHold(true,1.5f);
        Assert.That(arrival.SkipHoldProgress,Is.EqualTo(.5f).Within(.001f));arrival.TickSkipHold(false,0f);
        Assert.That(arrival.SkipHoldProgress,Is.Zero);arrival.TickSkipHold(true,3.1f);
        Assert.That(arrival.Stage,Is.EqualTo("ElevatorBriefing"));Assert.That(arrival.ConsumesSkipEscape,Is.True);
        arrival.TickSkipHold(false,0f);yield return Until(()=>arrival.OrientationStep==3&&!arrival.IsPlaying,60);
        Assert.That(PlayerDataManager.Instance.Data.run.guardFlashlightGiven,Is.True);
        Assert.That(arrival.EscortElevator.IsInsideCabin(guard.GetComponent<CharacterController>().bounds.center),Is.True);
        Assert.That(Vector3.Distance(parked,cart.transform.position),Is.LessThan(.05f));Assert.That(parked.x,Is.LessThan(-500));
    }

    [UnityTest] public IEnumerator SkipHintOnlyAppearsWhileEscapeIsHeld()
    {
        var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        try
        {
            var update=arrival.GetType().GetMethod("UpdateSkipInput",Private);
            update.Invoke(arrival,null);
            Assert.That(Get(arrival,"_skipHintRoot"),Is.Null);
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Escape));
            UnityEngine.InputSystem.InputSystem.Update();update.Invoke(arrival,null);
            Assert.That(((GameObject)Get(arrival,"_skipHintRoot")).activeSelf,Is.True);
            var label=(TMPro.TMP_Text)Get(arrival,"_skipHint");
            Assert.That(label.text,Does.Not.Contain("giây"));Assert.That(label.text,Does.Not.Contain("3"));
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState());
            UnityEngine.InputSystem.InputSystem.Update();update.Invoke(arrival,null);
            Assert.That(((GameObject)Get(arrival,"_skipHintRoot")).activeSelf,Is.False);
            Assert.That(arrival.SkipHoldProgress,Is.Zero);
        }
        finally { UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard); }
        yield return null;
    }

    [UnityTest] public IEnumerator LaterDayGateSkipFinishesAndReturnsControls()
    {
        arrival.Abort();PlayerDataManager.Instance.Data.run.currentDay=2;arrival.Begin();
        arrival.TickSkipHold(true,3.1f);yield return Frames(3);
        Assert.That(arrival.IsPlaying,Is.False);Assert.That(arrival.Completed,Is.True);
        Assert.That(player.HasScriptedControls,Is.False);
        Assert.That(PlayerDataManager.Instance.Data.run.campusArrivalDay,Is.EqualTo(2));
    }

    [UnityTest] public IEnumerator CleaningCameraFollowsAnimatedHeadAndRestoresAfterCleaning()
    {
        arrival.Abort();Time.timeScale=1f;
        var presenter=player.GetComponent<NightShiftJanitor.Core.Animation.PlayerAnimationPresenter>();
        var animator=(Animator)Get(presenter,"animator");
        var look=player.GetComponent<PlayerLook>();
        var head=animator.GetBoneTransform(HumanBodyBones.Head);
        Assert.That(head,Is.Not.Null);
        Assert.That(player.GetComponentsInChildren<ProceduralCharacterBody>(true),Is.Empty);
        presenter.GetType().GetMethod("HandleCleaningStarted",Private).Invoke(presenter,new object[]{NightShiftJanitor.Core.Interfaces.HoldAudioKind.Sweep});
        float bend=0;
        for(int frame=0;frame<90;frame++)
        {
            yield return null;
            bend=Mathf.Max(bend,Mathf.Abs((float)Get(look,"_bodyActionPitch")));
            var offset=(Vector3)Get(look,"headEyeOffset");
            Assert.That(Vector3.Distance(look.PlayerCamera.parent.position,head.position+player.transform.TransformVector(offset)),Is.LessThan(.015f));
        }
        Assert.That(bend,Is.GreaterThan(1f),"A bending cleaning animation must tilt the camera with the body.");
        presenter.GetType().GetMethod("HandleCleaningStopped",Private).Invoke(presenter,null);
        yield return Frames(90);
        Assert.That(Mathf.Abs((float)Get(look,"_bodyActionPitch")),Is.LessThan(.1f));
    }

    [UnityTest] public IEnumerator SkippingNotebookEscortPreservesManualSignIn()
    {
        yield return Choose("ChooseIdentity",0);
        yield return Until(()=>arrival.Stage=="Escort",30);
        arrival.TickSkipHold(true,1.5f);
        Assert.That(arrival.SkipHoldProgress,Is.EqualTo(.5f).Within(.001f));
        arrival.TickSkipHold(false,0);
        Assert.That(arrival.SkipHoldProgress,Is.Zero);
        arrival.TickSkipHold(true,3.1f);
        Assert.That(arrival.Stage,Is.EqualTo("AwaitNotebook"));
        Assert.That(arrival.IsPlaying,Is.False);
        Assert.That(arrival.OrientationStep,Is.EqualTo(1));
        Assert.That(player.HasScriptedControls,Is.False);
        Assert.That(Object.FindFirstObjectByType<MissionSystem>().IsAccepted,Is.False);
        var notebook=Object.FindFirstObjectByType<ShiftNotebook>();
        Assert.That(Vector3.ProjectOnPlane(player.transform.position-notebook.transform.position,Vector3.up).magnitude,Is.LessThan(2.2f));
        Assert.That(player.GetComponent<CharacterController>().bounds.min.y,Is.EqualTo(arrival.EntrancePath[0].y).Within(.15f),"Skipping to an elevated notebook must place the player on the ground.");
        arrival.TickSkipHold(false,0);
        notebook.Interact(player.gameObject);
        var preview=Object.FindFirstObjectByType<MissionPreview>();
        Assert.That(preview.IsOpen,Is.True);preview.Accept();
        Assert.That(Object.FindFirstObjectByType<MissionSystem>().IsAccepted,Is.True);
    }

    [UnityTest] public IEnumerator ElevatorEscortNavigatesCurrentMapColliders()
    {
        arrival.Abort();Time.timeScale=3;
        Object.FindFirstObjectByType<MissionSystem>().AcceptMission();
        var run=PlayerDataManager.Instance.Data.run;run.currentDay=1;run.guardOrientationStep=2;
        var start=(Vector3)Get(arrival,"notebookStandPoint");var shape=guard.GetComponent<CharacterController>();
        shape.enabled=false;guard.transform.position=start+Vector3.up*(shape.height*.5f-shape.center.y)*guard.transform.lossyScale.y;shape.enabled=true;
        PlacePlayer(start+Vector3.right*1.7f);
        var routine=(IEnumerator)typeof(CampusArrivalCutscene).GetMethod("EscortToElevator",Private).Invoke(arrival,null);
        typeof(CampusArrivalCutscene).GetMethod("StartOrientationSequence",Private).Invoke(arrival,new object[]{routine});
        var history=new System.Text.StringBuilder();float next=0,deadline=Time.realtimeSinceStartup+80;
        while(arrival.Stage!="AwaitElevator"&&Time.realtimeSinceStartup<deadline)
        {
            if(Time.realtimeSinceStartup>=next){next=Time.realtimeSinceStartup+.5f;history.AppendLine($"{arrival.Stage}: guard={guard.transform.position}; player={player.transform.position}");}
            PlayerDialogueUI.Current?.AdvanceDialogue();yield return null;
        }
        System.IO.File.WriteAllText("Logs/map-merge-review/escort-route-history.txt",history.ToString());
        Assert.That(arrival.Stage,Is.EqualTo("AwaitElevator"),history.ToString());
    }
    [UnityTest] public IEnumerator GuardAccompaniesPlayerToX10ThenReturnsBeforeHallwayThought()
    {
        yield return Choose("ChooseIdentity",0);yield return Until(()=>!arrival.IsPlaying,70);
        var mission=Object.FindFirstObjectByType<MissionSystem>();
        var notebook=Object.FindFirstObjectByType<ShiftNotebook>();
        var bookVisual=notebook.GetComponentsInChildren<MeshRenderer>(true).First(r=>r.name=="Mission Notepad Visual");
        Assert.That(Vector3.Distance(notebook.GetComponent<Collider>().bounds.center,bookVisual.bounds.center),Is.LessThan(.05f),"The notebook interaction must follow main's visible book placement.");
        var view=player.GetComponent<PlayerLook>().PlayerCamera;
        view.rotation=Quaternion.LookRotation(bookVisual.bounds.center-view.position);Physics.SyncTransforms();
        Assert.That(Physics.Raycast(view.position,view.forward,out var bookHit,3.8f,LayerMask.GetMask("Interactable"),QueryTriggerInteraction.Collide),Is.True);
        Assert.That(bookHit.collider.GetComponentInParent<ShiftNotebook>(),Is.SameAs(notebook),"The notebook must be reachable after the escort, not just through direct script calls.");
        notebook.Interact(player.gameObject);
        Object.FindFirstObjectByType<MissionPreview>().Accept();Assert.That(mission.IsAccepted,Is.True);
        var cart=Object.FindFirstObjectByType<PushableCart>();var parked=cart.transform.position;
        Assert.That(parked.x,Is.LessThan(-500),"The tools must be staged on floor ten before orientation.");
        guard.Interact(player.gameObject);
        yield return Until(()=>arrival.Stage=="AwaitElevator"&&!arrival.IsPlaying,150);
        var source=arrival.EscortElevator;var upstairs=source.DestinationElevator;
        Assert.That(arrival.OrientationStep,Is.EqualTo(3));Assert.That(source.DoorController.IsOpen,Is.True);
        Assert.That(source.IsInsideCabin(guard.GetComponent<CharacterController>().bounds.center),Is.True);
        Assert.That(PlayerDataManager.Instance.Data.run.guardFlashlightGiven,Is.True);
        Assert.That(Vector3.Distance(cart.transform.position,parked),Is.LessThan(.05f));
        foreach(var button in Object.FindObjectsByType<ElevatorButtonInteract>(FindObjectsSortMode.None))
            if(button.ControlledElevator==source||button.ControlledElevator==upstairs){Set(button,"rideSeconds",.5f);Set(button,"rideMusic",null);}
        Set(upstairs.DoorController,"autoCloseDelay",60f);
        var returnRide=Object.FindObjectsByType<ElevatorButtonInteract>(FindObjectsSortMode.None).Single(b=>b.ControlledElevator==upstairs);
        Set(returnRide,"rideSeconds",20f);
        var ride=Object.FindObjectsByType<ElevatorButtonInteract>(FindObjectsSortMode.None).Single(b=>b.ControlledElevator==source);
        Time.timeScale=1;
        Set(source.DoorController,"autoCloseDelay",.25f);
        yield return new WaitForSeconds(.8f);
        Assert.That(source.DoorController.IsOpen,Is.True,"The guard holds the door until boarding.");
        PlacePlayer(source.transform.position);
        yield return Until(()=>PlayerDataManager.Instance.Data.run.guardAccompaniedToWork,35);
        var run=PlayerDataManager.Instance.Data.run;
        Assert.That(upstairs.IsInsideCabin(player.GetComponent<CharacterController>().bounds.center),Is.True);
        Assert.That(Vector3.Dot(Vector3.ProjectOnPlane(player.GetComponent<PlayerLook>().PlayerCamera.forward,Vector3.up).normalized,upstairs.ExitDirection),Is.GreaterThan(.85f),"Arrival must face the doorway rather than the back wall or map edge.");
        Assert.That(upstairs.IsInsideCabin(guard.GetComponent<CharacterController>().bounds.center),Is.True);
        yield return Until(()=>upstairs.DoorController.IsOpen&&!upstairs.DoorController.IsRideReserved,30);
        Time.timeScale=1;yield return new WaitForSeconds(2f);
        Assert.That(upstairs.DoorController.IsOpen,Is.True,"Doors must stay open while the player is in the cabin.");
        Assert.That(run.guardReturnedFromWork,Is.False);Assert.That(run.firstWorkFloorLookSeen,Is.False);
        var upper=upstairs.GetComponent<Collider>().bounds;
        var exit=upstairs.ExitDirection;
        float depth=Mathf.Abs(exit.x)*upper.extents.x+Mathf.Abs(exit.z)*upper.extents.z;
        var outside=upper.center+exit*(depth+1.2f);outside.y=upstairs.transform.position.y;
        PlacePlayer(outside);yield return Frames(3);
        Assert.That(run.guardReturnedFromWork,Is.False);Assert.That(run.firstWorkFloorLookSeen,Is.False);
        yield return Until(()=>arrival.Stage=="GuardFarewell",3);
        Assert.That(upstairs.DoorController.IsOpen,Is.True);
        Assert.That(player.HasScriptedControls,Is.False,"The farewell does not pull the player camera back into the cabin.");
        bool sawFarewell=false,sawWork=false;float farewellDeadline=Time.realtimeSinceStartup+8;
        while(arrival.Stage=="GuardFarewell"&&Time.realtimeSinceStartup<farewellDeadline)
        {
            foreach(var text in Object.FindObjectsByType<TMPro.TMP_Text>(FindObjectsSortMode.None))
            {sawFarewell|=text.text.Contains("Tôi dẫn cậu tới đây thôi");sawWork|=text.text.Contains("làm việc chăm chỉ nhá");}
            Assert.That(upstairs.DoorController.IsOpen,Is.True,"The door stays open until the farewell ends.");
            PlayerDialogueUI.Current?.AdvanceDialogue();yield return null;
        }
        Assert.That(sawFarewell&&sawWork,Is.True,"Both requested farewell lines must play.");
        float departure=Time.realtimeSinceStartup;
        Quaternion freeHeading=player.transform.rotation;
        yield return Until(()=>run.guardReturnedFromWork,8);
        Assert.That(Time.realtimeSinceStartup-departure,Is.LessThan(8),"The NPC bypasses the sixty-second automatic close timer.");
        Assert.That(upstairs.DoorController.IsOpen,Is.False);
        Assert.That(guard.transform.position.x,Is.GreaterThan(-500),"The guard must actually ride down before the thought starts.");
        Assert.That(player.transform.position.x,Is.LessThan(-500));Assert.That(guard.gameObject.activeSelf,Is.False);
        yield return Until(()=>run.firstWorkFloorLookSeen,5);
        Assert.That(returnRide.IsRiding,Is.True,"The hallway thought starts after the guard transfers down, without waiting for his twenty-second arrival timer.");
        Assert.That(player.HasScriptedControls,Is.False);Assert.That(Vector3.Distance(cart.transform.position,parked),Is.LessThan(.05f));
        yield return Until(()=>!player.GetComponent<PlayerLook>().IsFocusing,3);
        yield return Frames(2);
        Assert.That(Quaternion.Angle(player.transform.rotation,freeHeading),Is.LessThan(.1f),"The hallway thought preserves the player's chosen heading.");
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"NSJ_Accompanied_Elevator_Complete.png"));yield return Frames(2);
    }
    [UnityTest] public IEnumerator SilenceThenAnswerReturnsToPoliteRoute()
    {yield return Choose("ChooseIdentity",1);yield return Choose("ChooseAfterSilence",0);yield return Until(()=>!arrival.IsPlaying,75);Assert.That(arrival.OrientationStep,Is.EqualTo(1));}
    [UnityTest] public IEnumerator IdentityOnlyOffersPoliteAndSilentReplies()
    {
        yield return Until(()=>arrival.Stage=="ChooseIdentity"&&PlayerDialogueUI.Current.IsChoosing,40);
        Assert.That(PlayerDialogueUI.Current.ChoiceCount,Is.EqualTo(2));
        Assert.That(PlayerDialogueUI.Current.GetComponentsInChildren<TMPro.TMP_Text>().Any(t=>t.text.Contains("Hống hách")),Is.False);
    }
    [UnityTest] public IEnumerator HallwayThoughtWaitsForGuardReturnAndNeverLocksControls()
    {
        arrival.Abort();var run=PlayerDataManager.Instance.Data.run;
        run.guardElevatorTutorialVersion=1;run.guardOrientationStep=4;run.guardAccompaniedToWork=true;run.guardReturnedFromWork=false;
        var upstairs=((ElevatorTeleporter[])Get(arrival,"groundElevators"))[0].DestinationElevator;
        Set(arrival,"arrivedWorkElevator",upstairs);Set(arrival,"workFloorLookPending",true);
        var bounds=upstairs.GetComponent<Collider>().bounds;
        PlacePlayer(new Vector3(bounds.max.x+1.2f,upstairs.transform.position.y,bounds.center.z));
        arrival.GetType().GetMethod("Update",Private).Invoke(arrival,null);Assert.That(run.firstWorkFloorLookSeen,Is.False);
        run.guardReturnedFromWork=true;arrival.GetType().GetMethod("Update",Private).Invoke(arrival,null);
        Assert.That(run.firstWorkFloorLookSeen,Is.True);Assert.That(player.HasScriptedControls,Is.False);
        Assert.That(player.GetComponent<PlayerLook>().IsFocusing,Is.False,"The hallway thought never turns the player's camera.");yield return null;
    }
    [UnityTest] public IEnumerator ElevatorTriggerDoesNotStartShiftAtCabinEdge()
    {
        arrival.Abort();var run=PlayerDataManager.Instance.Data.run;run.campusArrivalSeen=true;run.guardOrientationStep=4;run.guardReturnedFromWork=true;arrival.TryBegin();
        var destination=((ElevatorTeleporter[])Get(arrival,"groundElevators"))[0].DestinationElevator;
        var exit=destination.DoorController.GetComponentInChildren<Elevator>();Assert.That(exit,Is.Not.Null);
        Object.FindFirstObjectByType<MissionSystem>().AcceptMission();var shift=Object.FindFirstObjectByType<ShiftTimeManager>();
        var bounds=destination.GetComponent<Collider>().bounds;var body=player.GetComponent<CharacterController>();
        PlacePlayer(new Vector3(bounds.center.x,destination.transform.position.y,bounds.center.z));yield return Frames(3);
        Assert.That(destination.IsInsideCabin(body.bounds.center),Is.True,"The test starts fully inside the receiving cabin.");
        typeof(Elevator).GetMethod("OnTriggerEnter",Private).Invoke(exit,new object[]{body});
        typeof(Elevator).GetMethod("OnTriggerExit",Private).Invoke(exit,new object[]{body});yield return Frames(3);
        Assert.That(shift.CurrentPhase,Is.EqualTo(ShiftPhase.PREPARING));Assert.That(arrival.IsPlaying,Is.False);
        var saved=new ElevatorSaveData();exit.CaptureSaveData(saved);Assert.That(saved.playerInside,Is.True);Assert.That(exit.RestoreSaveData(saved),Is.True);
        destination.DoorController.OpenDoors();yield return Until(()=>destination.DoorController.IsOpen&&!destination.DoorController.IsAnimating,15);
        PlacePlayer(new Vector3(bounds.max.x+.05f,destination.transform.position.y,bounds.center.z));yield return Frames(3);
        typeof(Elevator).GetMethod("OnTriggerExit",Private).Invoke(exit,new object[]{body});yield return Frames(3);
        Assert.That(shift.CurrentPhase,Is.EqualTo(ShiftPhase.PREPARING),"Touching the trigger edge cannot start the shift.");
        PlacePlayer(new Vector3(bounds.max.x+1,destination.transform.position.y,bounds.center.z));
        yield return Until(()=>shift.CurrentPhase==ShiftPhase.IN_PROGRESS,5);
    }
    [UnityTest] public IEnumerator ContinuingSilenceEjectsPlayerAndShowsWhyGameOver()
    {yield return Choose("ChooseIdentity",1);yield return Choose("ChooseAfterSilence",1);yield return AssertDismissed();}
    IEnumerator AssertDismissed()
    {
        var effects=Object.FindFirstObjectByType<StressEffectsController>();yield return Until(()=>effects.GameOverHint=="Why???"&&Time.timeScale==0,55);
        Assert.That(arrival.Stage,Is.EqualTo("GameOver"));
        var end=arrival.EvictionPath.Last();Assert.That(Vector3.ProjectOnPlane(player.transform.position-end,Vector3.up).magnitude,Is.LessThan(.4f));
    }
    [UnityTest] public IEnumerator LaterDaysPostGuardAtSecurityAndGreetOneLineAtATime()
    {
        arrival.Abort();var run=PlayerDataManager.Instance.Data.run;run.currentDay=2;run.campusArrivalDay=1;
        Assert.That(arrival.TryBegin(),Is.True);bool thought=false;
        float deadline=Time.realtimeSinceStartup+35;
        while(arrival.IsPlaying&&Time.realtimeSinceStartup<deadline)
        {
            Assert.That(PlayerDialogueUI.Current.IsChoosing,Is.False);
            if(arrival.Stage=="LookAround")
            {var text=(TMPro.TMP_Text)Get(PlayerDialogueUI.Current,"_text");if(text.text.Length>0){StringAssert.StartsWith("(",text.text);StringAssert.EndsWith(")",text.text);thought=true;}}
            yield return null;
        }
        Assert.That(arrival.IsPlaying,Is.False);Assert.That(thought,Is.True);Assert.That(run.campusArrivalDay,Is.EqualTo(2));
        Assert.That(guard.gameObject.activeSelf,Is.True);Assert.That(arrival.TryBegin(),Is.False);Assert.That(player.HasScriptedControls,Is.False);
        var security=(Transform)Get(arrival,"securityPost");Assert.That(security,Is.Not.Null);
        Assert.That(security.name,Is.EqualTo("SM_SecurityBooth"),"Standing guard behavior must reference the new main booth.");
        Assert.That(security.GetComponentsInChildren<Collider>().Any(c=>c.bounds.Intersects(guard.GetComponent<CharacterController>().bounds)),Is.False,"The guard must stand outside the new solid booth collider.");
        var securityBounds=security.GetComponentsInChildren<Renderer>(true).Select(r=>r.bounds).Aggregate((a,b)=>{a.Encapsulate(b);return a;});
        Assert.That(Vector3.ProjectOnPlane(guard.transform.position-securityBounds.ClosestPoint(guard.transform.position),Vector3.up).magnitude,Is.LessThan(2f));
        var near=guard.transform.position+guard.transform.forward*1.6f;near.y=arrival.EntrancePath[0].y;PlacePlayer(near);
        guard.Interact(player.gameObject);
        var seenLines=new System.Collections.Generic.List<string>();
        float greetingDeadline=Time.realtimeSinceStartup+15f;
        while(arrival.IsPlaying&&Time.realtimeSinceStartup<greetingDeadline)
        {
            string line=(string)Get(PlayerDialogueUI.Current,"_currentLine");
            if(line.Length>0&&!seenLines.Contains(line))seenLines.Add(line);
            yield return null;
        }
        Assert.That(arrival.IsPlaying,Is.False);
        Assert.That(seenLines,Is.EqualTo(new[]{NightShiftJanitor.Localization.GameLocalization.Pair("Ồ, tới rồi à","Oh, you're here."),NightShiftJanitor.Localization.GameLocalization.Pair("Hôm nay cũng làm việc chăm chỉ nhá","Work hard again tonight.")}));
        Assert.That(player.HasScriptedControls,Is.False);
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"NSJ_DayTwoGuardSecurity.png"));yield return Frames(2);
        var lift=((ElevatorTeleporter[])Get(arrival,"groundElevators"))[0].DestinationElevator;
        var cabin=lift.GetComponent<Collider>().bounds;PlacePlayer(new Vector3(cabin.center.x,cabin.min.y,cabin.center.z));
        typeof(CampusArrivalCutscene).GetMethod("LeftCampus",Private).Invoke(arrival,null);yield return Frames(2);
        Assert.That(guard.gameObject.activeSelf,Is.False,"The guard must disappear after reaching X10, on later days too.");
    }
    [UnityTest] public IEnumerator ElevatorLocalCallAndAutomaticReturnUseTheCurrentStop()
    {
        arrival.Abort();Time.timeScale=1;
        var home=arrival.EscortElevator;var other=home.DestinationElevator;var state=home.ServiceState;
        Assert.That(state.CurrentLocation,Is.EqualTo(home));
        Assert.That(Object.FindFirstObjectByType<CartReturnZone>(),Is.Null,"The obsolete cart return area is removed.");
        var calls=Object.FindObjectsByType<ElevatorCallButtonInteract>(FindObjectsSortMode.None);
        var local=calls.Single(c=>c.ControlledDoor==home.DoorController);
        var remote=calls.Single(c=>c.ControlledDoor==other.DoorController);
        Set(local,"callDelaySeconds",5f);Set(remote,"callDelaySeconds",.4f);
        local.Interact(player.gameObject);
        yield return Until(()=>home.DoorController.IsAnimating,1);
        yield return Until(()=>!local.IsCalling,10);
        yield return home.DoorController.CloseDoorsRoutine();
        local.Interact(player.gameObject);
        yield return Until(()=>home.DoorController.IsAnimating,1);
        yield return Until(()=>!local.IsCalling,10);
        yield return home.DoorController.CloseDoorsRoutine();
        // Cargo does not block an empty cabin's return or subsequent call.
        var cargo=new GameObject("Test elevator cargo",typeof(BoxCollider),typeof(Rigidbody));
        cargo.GetComponent<Rigidbody>().isKinematic=true;cargo.transform.position=home.GetComponent<Collider>().bounds.center;
        remote.Interact(player.gameObject);yield return new WaitForSeconds(.15f);
        Assert.That(other.DoorController.IsAnimating,Is.False);Assert.That(state.IsBusy,Is.True);
        local.Interact(player.gameObject);Assert.That(local.IsCalling,Is.False,"Opposite calls cannot race the shared cabin.");
        yield return Until(()=>!remote.IsCalling,10);
        Assert.That(state.CurrentLocation,Is.EqualTo(other));Assert.That(other.IsInsideCabin(cargo.transform.position),Is.True);
        var saved=new ElevatorTeleporterSaveData();other.CaptureSaveData(saved);
        state.ResetToHome();Assert.That(other.RestoreSaveData(saved),Is.True);Assert.That(state.IsAt(other),Is.True);
        Set(state,"autoReturnDelaySeconds",.2f);Set(state,"_returnRemaining",.2f);
        PlacePlayer(other.transform.position);yield return new WaitForSeconds(.5f);
        Assert.That(state.IsAt(other),Is.True,"An occupied cabin must not automatically take its passenger away.");
        PlacePlayer(home.transform.position+Vector3.forward*10);
        yield return Until(()=>state.IsAt(home)&&!state.IsBusy,12);
        Assert.That(home.IsInsideCabin(cargo.transform.position),Is.True,"An unattended cart or tool travels with the returning cabin.");
        Assert.That(other.DoorController.IsOpen,Is.False);
        remote.Interact(player.gameObject);yield return new WaitForSeconds(.15f);
        Assert.That(other.DoorController.IsAnimating,Is.False,"Calling after auto return waits for travel again.");
        yield return Until(()=>!remote.IsCalling,10);Assert.That(state.IsAt(other),Is.True);
        Object.Destroy(cargo);
    }
    [UnityTest] public IEnumerator ResumeRestoresGuardAndDoesNotDuplicateAnExistingFlashlight()
    {
        arrival.Abort();var manager=PlayerDataManager.Instance;
        manager.Data.run.campusArrivalSeen=true;manager.Data.run.guardOrientationStep=3;manager.Data.gameplay.hasResumeState=true;
        manager.ReplaceData(JsonUtility.FromJson<PlayerSaveData>(JsonUtility.ToJson(manager.Data)));
        Assert.That(arrival.TryBegin(),Is.False);Assert.That(arrival.OrientationStep,Is.EqualTo(3));Assert.That(guard.gameObject.activeSelf,Is.True);
        Assert.That(guard.GetComponent<CharacterController>().bounds.min.y,Is.EqualTo(arrival.ElevatorPath.Last().y).Within(.08f),"Guard's saved stage uses the lobby floor, not the player's current floor.");
        var item=(ItemDataSO)Get(arrival,"flashlight");InventorySystem.Instance.TryAddItem(item);
        guard.Interact(player.gameObject);yield return Until(()=>!arrival.IsPlaying,5);
        Assert.That(manager.Data.run.guardFlashlightGiven,Is.True);
        var slots=(Array)Get(InventorySystem.Instance,"slots");int copies=0;
        foreach(var slot in slots)if((ItemDataSO)slot.GetType().GetField("itemData").GetValue(slot)==item)copies++;
        Assert.That(copies,Is.EqualTo(1));Assert.That(player.HasScriptedControls,Is.False);
        manager.Data.run.guardOrientationStep=4;manager.Data.run.guardReturnedFromWork=true;arrival.TryBegin();Assert.That(guard.gameObject.activeSelf,Is.False);
    }
    IEnumerator Choose(string stage,int choice)
    {
        yield return Until(()=>arrival.Stage==stage&&PlayerDialogueUI.Current&&PlayerDialogueUI.Current.IsChoosing,40);
        if(stage=="ChooseIdentity")
        {yield return Frames(2);ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"NSJ_Guard_Identity_Choices.png"));yield return Frames(2);}
        PlayerDialogueUI.Current.SelectChoice(choice);yield return null;
    }
    static IEnumerator Until(Func<bool> done,float seconds)
    {float deadline=Time.realtimeSinceStartup+seconds;while(!done()&&Time.realtimeSinceStartup<deadline)yield return null;Assert.That(done(),Is.True,"Timed out waiting for the tutorial stage.");}
    static IEnumerator Frames(int count){for(int i=0;i<count;i++)yield return null;}
    static void PlaceCartCenter(PushableCart cart,Vector3 point)
    {var body=cart.GetComponent<Rigidbody>();body.position+=point-cart.BodyCenter;cart.transform.position=body.position;Physics.SyncTransforms();}
    void PlacePlayer(Vector3 floor)
    {var body=player.GetComponent<CharacterController>();body.enabled=false;player.transform.position=floor+Vector3.up*(body.height*.5f-body.center.y+.04f);body.enabled=true;player.GetComponent<PlayerMovement>().RestoreVelocity(Vector3.zero);Physics.SyncTransforms();}
}
