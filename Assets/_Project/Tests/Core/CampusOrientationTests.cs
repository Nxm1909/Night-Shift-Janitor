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
using Object=UnityEngine.Object;

public sealed class CampusOrientationTests
{
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    CampusArrivalCutscene arrival;PlayerController player;GuardPresentation guard;
    static object Get(object obj,string field)=>obj.GetType().GetField(field,Private).GetValue(obj);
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
    {Time.timeScale=1;if(Application.isPlaying)yield return new ExitPlayMode();SessionState.SetBool("NSJ.CampusArrivalTests",false);}
    [UnityTest] public IEnumerator PoliteRouteRequiresNotebookAndCartThenGivesFlashlightAndAllowsElevator()
    {
        yield return Choose("ChooseIdentity",0);yield return Until(()=>!arrival.IsPlaying,70);
        Assert.That(arrival.Stage,Is.EqualTo("AwaitNotebook"));Assert.That(arrival.OrientationStep,Is.EqualTo(1));
        Assert.That(player.HasScriptedControls,Is.False);
        guard.Interact(player.gameObject);yield return Until(()=>!arrival.IsPlaying,15);
        Assert.That(arrival.OrientationStep,Is.EqualTo(1),"Talking cannot skip reading and accepting the notebook.");
        var notebook=Object.FindFirstObjectByType<ShiftNotebook>();notebook.Interact(player.gameObject);
        var preview=Object.FindFirstObjectByType<MissionPreview>();Assert.That(preview.IsOpen,Is.True);preview.Accept();
        Assert.That(Object.FindFirstObjectByType<MissionSystem>().IsAccepted,Is.True);
        guard.Interact(player.gameObject);yield return Until(()=>!arrival.IsPlaying,20);
        Assert.That(arrival.OrientationStep,Is.EqualTo(2));yield return Frames(3);Assert.That(arrival.IsPlaying,Is.False,"Must wait for the player to take the cart.");
        var cart=Object.FindFirstObjectByType<PushableCart>();var path=arrival.ElevatorPath;Assert.That(path.Length,Is.GreaterThan(1));
        var forward=Vector3.ProjectOnPlane(path[1]-path[0],Vector3.up).normalized;
        PlacePlayer(cart.transform.position-forward*1.5f+Vector3.down*.08f);player.transform.rotation=Quaternion.LookRotation(forward);player.GetComponent<PlayerLook>().RestoreCameraPitch(0);
        cart.Interact(player.gameObject);Assert.That(cart.IsPushedBy(player.transform),Is.True);
        string last="";float deadline=Time.realtimeSinceStartup+180;bool capturedHandoff=false;
        while((arrival.OrientationStep<3||arrival.IsPlaying)&&Time.realtimeSinceStartup<deadline)
        {
            if(arrival.Stage!=last){last=arrival.Stage;Debug.Log("ORIENTATION_STAGE "+last+" guard="+guard.transform.position+" cart="+cart.BodyCenter+" player="+player.transform.position);}
            if(!capturedHandoff&&(GameObject)Get(arrival,"handoffVisual"))
            {
                capturedHandoff=true;Time.timeScale=1;float poseAt=Time.time+.65f;while(Time.time<poseAt)yield return null;
                var prop=(GameObject)Get(arrival,"handoffVisual");var renderer=prop.GetComponentInChildren<Renderer>();
                var screen=player.GetComponent<PlayerLook>().PlayerCamera.GetComponent<Camera>().WorldToViewportPoint(renderer.bounds.center);
                Assert.That(screen.z,Is.GreaterThan(0));Assert.That(screen.x,Is.InRange(.05f,.95f));Assert.That(screen.y,Is.InRange(.05f,.95f),"The flashlight must be on screen during the handover.");
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"NSJ_Guard_Flashlight_Handoff.png"));yield return Frames(1);Time.timeScale=5;
            }
            yield return null;
        }
        Assert.That(arrival.OrientationStep,Is.EqualTo(3),"Must reach the lobby without walking through geometry; stage="+arrival.Stage);
        Assert.That(arrival.IsPlaying,Is.False);Assert.That(player.HasScriptedControls,Is.False);
        var flashlight=(ItemDataSO)Get(arrival,"flashlight");Assert.That(InventorySystem.Instance.ContainsItem(flashlight),Is.True);
        Assert.That(PlayerDataManager.Instance.Data.run.guardFlashlightGiven,Is.True);
        Assert.That(capturedHandoff,Is.True,"A visible flashlight prop is held during the handover.");
        string screenshot=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"NSJ_Guard_Elevator_Orientation.png");ScreenCapture.CaptureScreenshot(screenshot);yield return Frames(3);
        var lifts=(ElevatorTeleporter[])Get(arrival,"groundElevators");var lift=lifts.OrderBy(e=>Vector3.Distance(e.transform.position,player.transform.position)).First();var bounds=lift.GetComponent<Collider>().bounds;
        cart.Release();PlacePlayer(new Vector3(bounds.center.x+1,lift.transform.position.y,bounds.center.z));
        var guidance=Object.FindFirstObjectByType<DayGuidance>();Assert.That(Get(guidance,"elevator"),Is.SameAs(lift),"The guide highlights the elevator the guard leads to.");
        guidance.GetType().GetField("_nextRefresh",Private).SetValue(guidance,0f);guidance.GetType().GetMethod("Update",Private).Invoke(guidance,null);
        var rideButton=(ElevatorButtonInteract)Get(guidance,"rideButton");Assert.That(rideButton.GetComponent<GuidanceTarget>().IsHighlighted,Is.True);
        Assert.That(arrival.TryAuthorizeElevator(lift,player.transform),Is.False,"Cart still outside: block travel.");
        Assert.That(lift.TryTravel(),Is.False,"Direct teleport must not bypass the cart requirement.");
        PlayerDialogueUI.Current.Clear();
        var rigidbody=cart.GetComponent<Rigidbody>();var point=new Vector3(bounds.center.x,lift.transform.position.y+.05f,bounds.center.z);
        rigidbody.position=point;cart.transform.position=point;Physics.SyncTransforms();yield return Frames(2);
        Assert.That(arrival.TryAuthorizeElevator(lift,player.transform),Is.True);
        Assert.That(lift.TryTravel(),Is.True);Assert.That(guard.gameObject.activeSelf,Is.False);Assert.That(arrival.OrientationStep,Is.EqualTo(4));
        Assert.That(guidance.Stage,Is.GreaterThanOrEqualTo(4),"Arriving through this elevator must advance classroom guidance.");
        Assert.That(player.transform.position.x,Is.LessThan(-500));Assert.That(cart.transform.position.x,Is.LessThan(-500));
        var destination=lift.DestinationElevator;destination.DoorController.OpenDoors();yield return Until(()=>destination.DoorController.IsOpen&&!destination.DoorController.IsAnimating,15);
        var destinationBounds=destination.GetComponent<Collider>().bounds;PlacePlayer(new Vector3(destinationBounds.max.x+1,destination.transform.position.y,destinationBounds.center.z));
        if(Object.FindFirstObjectByType<ShiftTimeManager>().CurrentPhase==ShiftPhase.PREPARING)Object.FindFirstObjectByType<ShiftTimeManager>().TryStartShift();
        yield return Frames(3);Assert.That(arrival.IsPlaying,Is.False,"The cart is still in the cabin after the player steps out.");
        PlaceCartCenter(cart,new Vector3(destinationBounds.max.x+3,destination.transform.position.y+.8f,destinationBounds.center.z));
        yield return Until(()=>PlayerDataManager.Instance.Data.run.firstWorkFloorLookSeen,20);
        Assert.That(PlayerDataManager.Instance.Data.run.firstWorkFloorLookSeen,Is.True);
        Assert.That(Object.FindFirstObjectByType<ShiftTimeManager>().IsCinematicPaused,Is.False);
    }
    [UnityTest] public IEnumerator SilenceThenAnswerReturnsToPoliteRoute()
    {yield return Choose("ChooseIdentity",1);yield return Choose("ChooseAfterSilence",0);yield return Until(()=>!arrival.IsPlaying,75);Assert.That(arrival.OrientationStep,Is.EqualTo(1));}
    [UnityTest] public IEnumerator IdentityOnlyOffersPoliteAndSilentReplies()
    {
        yield return Until(()=>arrival.Stage=="ChooseIdentity"&&PlayerDialogueUI.Current.IsChoosing,40);
        Assert.That(PlayerDialogueUI.Current.ChoiceCount,Is.EqualTo(2));
        Assert.That(PlayerDialogueUI.Current.GetComponentsInChildren<TMPro.TMP_Text>().Any(t=>t.text.Contains("Hống hách")),Is.False);
    }
    [UnityTest] public IEnumerator FloorLookWaitsForOpenDoorsAndEntirePlayerOutside()
    {
        arrival.Abort();var run=PlayerDataManager.Instance.Data.run;run.campusArrivalSeen=true;run.guardOrientationStep=4;arrival.TryBegin();
        var destination=((ElevatorTeleporter[])Get(arrival,"groundElevators"))[0].DestinationElevator;
        typeof(CampusArrivalCutscene).GetField("arrivedWorkElevator",Private).SetValue(arrival,destination);
        var bounds=destination.GetComponent<Collider>().bounds;
        PlacePlayer(new Vector3(bounds.center.x,destination.transform.position.y,bounds.center.z));
        Object.FindFirstObjectByType<ShiftTimeManager>().TryStartShift();yield return Frames(3);
        Assert.That(arrival.IsPlaying,Is.False,"Starting the shift while inside must not start the camera cutscene.");
        destination.DoorController.OpenDoors();yield return Until(()=>destination.DoorController.IsOpen&&!destination.DoorController.IsAnimating,15);
        PlacePlayer(new Vector3(bounds.max.x+.05f,destination.transform.position.y,bounds.center.z));yield return Frames(3);
        Assert.That(arrival.IsPlaying,Is.False,"A capsule still overlapping the cabin edge has not fully exited.");
        PlacePlayer(new Vector3(bounds.max.x+1,destination.transform.position.y,bounds.center.z));
        var cart=Object.FindFirstObjectByType<PushableCart>();cart.Release();
        PlaceCartCenter(cart,new Vector3(bounds.center.x,destination.transform.position.y+.8f,bounds.center.z));yield return Frames(3);
        Assert.That(arrival.IsPlaying,Is.False,"Player outside but cart inside: wait without locking movement.");Assert.That(player.HasScriptedControls,Is.False);
        PlaceCartCenter(cart,new Vector3(bounds.max.x+.05f,destination.transform.position.y+.8f,bounds.center.z));yield return Frames(3);
        Assert.That(arrival.IsPlaying,Is.False,"Cart center outside but its rear still overlapping the cabin: keep waiting.");
        PlaceCartCenter(cart,new Vector3(bounds.max.x+3,destination.transform.position.y+.8f,bounds.center.z));
        yield return Until(()=>run.firstWorkFloorLookSeen,20);Assert.That(arrival.IsPlaying,Is.False);
    }
    [UnityTest] public IEnumerator ElevatorTriggerDoesNotStartShiftAtCabinEdge()
    {
        arrival.Abort();var run=PlayerDataManager.Instance.Data.run;run.campusArrivalSeen=true;run.guardOrientationStep=4;arrival.TryBegin();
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
    [UnityTest] public IEnumerator LaterDaysOnlyPlayEntryAndBracketedThoughts()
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
        Assert.That(guard.gameObject.activeSelf,Is.False);Assert.That(arrival.TryBegin(),Is.False);Assert.That(player.HasScriptedControls,Is.False);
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
        manager.Data.run.guardOrientationStep=4;arrival.TryBegin();Assert.That(guard.gameObject.activeSelf,Is.False);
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
