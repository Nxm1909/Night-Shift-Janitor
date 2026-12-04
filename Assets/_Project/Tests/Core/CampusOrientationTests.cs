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
    {Time.captureFramerate=0;Time.timeScale=1;if(Application.isPlaying)yield return new ExitPlayMode();SessionState.SetBool("NSJ.CampusArrivalTests",false);}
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

    [UnityTest] public IEnumerator OnlyCartEscortAllowsFreeLookWithoutRouteSteeringTheView()
    {
        Assert.That(arrival.Stage, Is.EqualTo("EnterGate"));
        Assert.That(player.IsScriptedLookLocked, Is.True, "The opening arrival camera remains scripted.");
        arrival.Abort();
        PlayerDataManager.Instance.Data.run.guardOrientationStep = 2;
        var cart = Object.FindFirstObjectByType<PushableCart>();
        var forward = Vector3.ProjectOnPlane(arrival.ElevatorPath[1] - arrival.ElevatorPath[0], Vector3.up).normalized;
        PlacePlayer(cart.transform.position - forward * 1.5f + Vector3.down * .08f);
        player.transform.rotation = Quaternion.LookRotation(forward);
        cart.Interact(player.gameObject);
        yield return Frames(3);
        Assert.That(arrival.Stage, Is.EqualTo("ElevatorEscort"));
        Assert.That(player.IsScriptedLookLocked, Is.False);
        Assert.That(player.IsScriptedMovementLocked, Is.True);
        var look = player.GetComponent<PlayerLook>();
        look.SetSensitivityMultiplier(1f);
        look.ProcessLook(new Vector2(200f, -50f));
        yield return null;
        Quaternion view = look.PlayerCamera.rotation;
        player.transform.Rotate(Vector3.up * 70f);
        yield return Frames(6);
        Assert.That(Quaternion.Angle(view, look.PlayerCamera.rotation), Is.LessThan(.2f),
            "Body/path steering must not rotate the player's freely controlled camera.");
        look.ProcessLook(new Vector2(-100f, 20f)); yield return null;
        Assert.That(Quaternion.Angle(view, look.PlayerCamera.rotation), Is.GreaterThan(1f));
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "NSJ_Guard_Skip_Hint.png"));
        yield return Frames(2);
        arrival.Abort();
        Assert.That(player.HasScriptedControls, Is.False);
    }

    [UnityTest] public IEnumerator HoldingEscapeSkipsWalkingToElevatorDialogueAndKeepsTutorialUsable()
    {
        Assert.That(arrival.CanSkipWalk, Is.False, "Only pushing the cart can be skipped.");
        arrival.TickSkipHold(true, 3.1f);
        Assert.That(arrival.Stage, Is.EqualTo("EnterGate"));
        arrival.TickSkipHold(false, 0f);
        arrival.Abort();
        PlayerDataManager.Instance.Data.run.guardOrientationStep = 2;
        var escortCart = Object.FindFirstObjectByType<PushableCart>();
        var direction = Vector3.ProjectOnPlane(arrival.ElevatorPath[1]-arrival.ElevatorPath[0], Vector3.up).normalized;
        PlacePlayer(escortCart.transform.position-direction*1.5f+Vector3.down*.08f);
        player.transform.rotation=Quaternion.LookRotation(direction);
        escortCart.Interact(player.gameObject);
        yield return Frames(3);
        Assert.That(arrival.CanSkipWalk, Is.True);
        var menu = Object.FindFirstObjectByType<MenuScreenController>();
        menu.GetType().GetMethod("HandleCancel", Private).Invoke(menu, null);
        Assert.That(Object.FindFirstObjectByType<DayBootstrapper>().IsGameplayPaused, Is.False,
            "Esc belongs to hold-to-skip while walking, rather than opening Pause.");
        arrival.TickSkipHold(true, 1.5f);
        Assert.That(arrival.SkipHoldProgress, Is.EqualTo(.5f).Within(.001f));
        Assert.That(arrival.Stage, Is.EqualTo("ElevatorEscort"));
        arrival.TickSkipHold(false, 0f);
        Assert.That(arrival.SkipHoldProgress, Is.Zero, "Releasing Esc resets an unfinished hold.");
        arrival.TickSkipHold(true, 2.9f);
        Assert.That(arrival.CanSkipWalk, Is.True);
        arrival.TickSkipHold(true, .11f);
        Assert.That(arrival.Stage, Is.EqualTo("ElevatorBriefing"));
        Assert.That(arrival.CanSkipWalk, Is.False);
        Assert.That(arrival.ConsumesSkipEscape, Is.True, "Keep the held skip key out of the pause menu until release.");
        Assert.That(Object.FindFirstObjectByType<DayBootstrapper>().IsGameplayPaused, Is.False);
        Assert.That(Object.FindFirstObjectByType<MissionSystem>().IsAccepted, Is.True);
        Assert.That(arrival.OrientationStep, Is.EqualTo(2));
        Assert.That(Vector3.ProjectOnPlane(guard.transform.position-player.transform.position,Vector3.up).magnitude, Is.LessThan(1.8f));
        Assert.That(player.IsScriptedLookLocked, Is.True, "The briefing camera is scripted again.");
        var cart = Object.FindFirstObjectByType<PushableCart>();
        Assert.That(Vector3.Distance(cart.BodyCenter, player.transform.position), Is.LessThan(4f));
        Assert.That(cart.IsPushing, Is.False);
        var facing = Quaternion.LookRotation(Vector3.ProjectOnPlane(arrival.ElevatorPath.Last()-arrival.ElevatorPath[arrival.ElevatorPath.Length-2],Vector3.up));
        facing *= Quaternion.Euler(0f,(float)Get(cart,"facingOffset"),0f);
        Assert.That(Quaternion.Angle(cart.GetComponent<Rigidbody>().rotation,facing), Is.LessThan(.1f), "Skipping uses the same cart facing as normal pushing.");
        arrival.TickSkipHold(false, 0f);
        yield return Frames(30);
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"NSJ_Guard_Skipped_Briefing.png"));
        yield return Frames(2);
        Assert.That(arrival.ConsumesSkipEscape, Is.False);
        yield return Until(() => arrival.OrientationStep == 3 && !arrival.IsPlaying, 30);
        Assert.That(PlayerDataManager.Instance.Data.run.guardFlashlightGiven, Is.True);
        Assert.That(InventorySystem.Instance.ContainsItem((ItemDataSO)Get(arrival, "flashlight")), Is.True);
        Assert.That(player.HasScriptedControls, Is.False);
        Assert.That(arrival.SkipWalkToElevator(), Is.False, "Never skip dialogue or repeat the handoff.");
        Assert.That(arrival.Completed, Is.True);
    }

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
        PlacePlayer(new Vector3(destinationBounds.max.x+6,destination.transform.position.y,destinationBounds.center.z));
        player.GetComponent<CharacterController>().Move(Vector3.right*.1f);
        arrival.GetType().GetMethod("Update",Private).Invoke(arrival,null);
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
    [UnityTest] public IEnumerator HallwayThoughtWaitsForWalkingAwayAndNeverLocksControls()
    {
        arrival.Abort();var run=PlayerDataManager.Instance.Data.run;run.campusArrivalSeen=true;run.guardOrientationStep=4;arrival.TryBegin();
        var destination=((ElevatorTeleporter[])Get(arrival,"groundElevators"))[0].DestinationElevator;
        typeof(CampusArrivalCutscene).GetField("arrivedWorkElevator",Private).SetValue(arrival,destination);
        var bounds=destination.GetComponent<Collider>().bounds;
        PlacePlayer(new Vector3(bounds.center.x,destination.transform.position.y,bounds.center.z));
        Object.FindFirstObjectByType<ShiftTimeManager>().TryStartShift();yield return Frames(3);
        Assert.That(run.firstWorkFloorLookSeen,Is.False);
        PlacePlayer(new Vector3(bounds.max.x+1,destination.transform.position.y,bounds.center.z));
        player.GetComponent<CharacterController>().Move(Vector3.right*.1f);
        arrival.GetType().GetMethod("Update",Private).Invoke(arrival,null);
        Assert.That(run.firstWorkFloorLookSeen,Is.False,"Wait until the player has walked into the hallway.");
        PlacePlayer(new Vector3(bounds.max.x+6,destination.transform.position.y,bounds.center.z));
        player.GetComponent<CharacterController>().Move(Vector3.zero);
        arrival.GetType().GetMethod("Update",Private).Invoke(arrival,null);
        Assert.That(run.firstWorkFloorLookSeen,Is.False,"Standing still does not start the thought.");
        player.GetComponent<CharacterController>().Move(Vector3.right*.1f);
        var look=player.GetComponent<PlayerLook>();var rotation=look.PlayerCamera.rotation;
        arrival.GetType().GetMethod("Update",Private).Invoke(arrival,null);
        Assert.That(run.firstWorkFloorLookSeen,Is.True);
        Assert.That(arrival.IsPlaying,Is.False);Assert.That(player.HasScriptedControls,Is.False);
        Assert.That(PlayerDialogueUI.IsInteractionActive,Is.False);
        Assert.That(Quaternion.Angle(rotation,look.PlayerCamera.rotation),Is.LessThan(.01f));
        Assert.That(Object.FindFirstObjectByType<ShiftTimeManager>().IsCinematicPaused,Is.False);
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
        Assert.That(seenLines,Is.EqualTo(new[]{NightShiftJanitor.Localization.GameLocalization.Pair("Ồ, tới rồi à","Oh, you're here."),NightShiftJanitor.Localization.GameLocalization.Pair("Hôm nay cũng làm việc chăm chỉ nhá","Work hard today, too.")}));
        Assert.That(player.HasScriptedControls,Is.False);
        ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(System.IO.Path.GetTempPath(),"NSJ_DayTwoGuardSecurity.png"));yield return Frames(2);
        var lift=((ElevatorTeleporter[])Get(arrival,"groundElevators"))[0].DestinationElevator;
        var cabin=lift.GetComponent<Collider>().bounds;PlacePlayer(new Vector3(cabin.center.x,cabin.min.y,cabin.center.z));
        typeof(CampusArrivalCutscene).GetMethod("LeftCampus",Private).Invoke(arrival,null);yield return Frames(2);
        Assert.That(guard.gameObject.activeSelf,Is.False,"The guard must disappear after reaching X10, on later days too.");
    }
    [UnityTest] public IEnumerator CartReturnRequiresWholeBodyInsideBay()
    {
        arrival.Abort();var cart=Object.FindFirstObjectByType<PushableCart>();cart.Release();
        var bay=Object.FindFirstObjectByType<CartReturnZone>();var zone=bay.GetComponent<BoxCollider>();
        PlaceCartCenter(cart,zone.bounds.center);
        Assert.That(bay.IsCartParked,Is.True,"The whole cart fits when centered in the return bay.");
        var partlyOutside=zone.bounds.center+zone.transform.right*zone.bounds.extents.x*.8f;
        PlaceCartCenter(cart,partlyOutside);
        Assert.That(zone.bounds.Contains(cart.BodyCenter),Is.True,"Its center is still inside.");
        Assert.That(bay.IsCartParked,Is.False,"A cart sticking out cannot be handed in.");
        PlaceCartCenter(cart,zone.bounds.center);Assert.That(bay.IsCartParked,Is.True);
        yield return null;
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
