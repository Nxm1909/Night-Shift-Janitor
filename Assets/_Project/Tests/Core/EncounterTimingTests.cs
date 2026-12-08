using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Audio;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class EncounterTimingTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static void Set(object target, string field, object value) => target.GetType().GetField(field, Private).SetValue(target,value);
    static object Get(object target, string field) => target.GetType().GetField(field, Private).GetValue(target);
    static object Call(object target, string method, params object[] values) => target.GetType().GetMethod(method,Private).Invoke(target,values);

    [UnitySetUp] public IEnumerator Start()
    {
        SessionState.SetBool("NSJ.CampusArrivalTests", true);
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        yield return new EnterPlayMode(); yield return null;
        // Let localization finish loading before a short test can exit Play Mode.
        var localization=NightShiftJanitor.Localization.GameLocalization.InitializeAsync();
        while(!localization.IsCompleted)yield return null;
        Assert.That(localization.IsCompletedSuccessfully,Is.True);
        var run = PlayerDataManager.Instance.Data.run;
        run.campusArrivalSeen = true;
        run.campusArrivalDay = run.currentDay;
        Call(Object.FindFirstObjectByType<DayBootstrapper>(), "EnterGameplay", false);
        Object.FindFirstObjectByType<MarceClassroomEncounter>().enabled=false;
        Object.FindFirstObjectByType<SmillyFirstEntryEncounter>().enabled=false;
        Set(Object.FindFirstObjectByType<SnatcherPowerOutage>(),"automatic",false);
        Object.FindFirstObjectByType<AbnormalEventDirector>().SetGameplayPaused(true);
        PlayerDialogueUI.Current?.Clear(); Time.timeScale=1;
    }
    [UnityTearDown] public IEnumerator Stop()
    {
        Time.timeScale=1; Time.captureFramerate=0;
        if(Application.isPlaying) yield return new ExitPlayMode();
        SessionState.SetBool("NSJ.CampusArrivalTests",false);
    }

    [UnityTest] public IEnumerator ElevatorCloseAudioStartsWithItsAnimation()
    {
        var door = Object.FindFirstObjectByType<ElevatorDoorController>();
        Assert.That(door, Is.Not.Null);
        Time.captureFramerate = 30;
        yield return door.OpenDoorsRoutine();
        var animator = (Animator)Get(door, "doorAnimator");
        var gameSfx = Object.FindFirstObjectByType<GameSfx>();
        var sources = (List<AudioSource>)Get(gameSfx, "_spatial");
        foreach (var source in sources) source.Stop();

        int cues = 0;
        bool playedDuringClose = false;
        door.DoorClosing += () =>
        {
            cues++;
            playedDuringClose = door.IsAnimating && animator.GetCurrentAnimatorStateInfo(0).IsName("DoorClosing") &&
                animator.GetCurrentAnimatorStateInfo(0).normalizedTime < .1f &&
                sources.Exists(source => source.isPlaying && source.transform.position == door.transform.position);
        };
        yield return door.CloseDoorsRoutine();
        Assert.That(cues, Is.EqualTo(1));
        Assert.That(playedDuringClose, Is.True);
        Assert.That(door.IsOpen, Is.False);
    }

    [UnityTest] public IEnumerator ClockBudgetHudAndEncounterQueueSurviveNestedCutscenes()
    {
        var shift=Object.FindFirstObjectByType<ShiftTimeManager>();
        Set(shift,"_phase",ShiftPhase.PREPARING);shift.TryStartShift();shift.DevSeekToHour(20.5f);
        var first=new GameObject("First encounter");var second=new GameObject("Queued encounter");
        Assert.That(shift.TryBeginEncounter(first),Is.True);
        Assert.That(shift.TryBeginEncounter(second),Is.False);
        var night=Object.FindFirstObjectByType<SmillyChaseEncounter>();
        Call(night,"AnnounceBlackout",1);
        Assert.That(night.HasBlackoutThisShift,Is.False,"The Thing cannot cut the power during another encounter.");
        shift.BeginEventTimeBudget(first,30);HudVisibility.HideClock(first);
        Assert.That(HudVisibility.IsHidden,Is.False,"Repair objectives remain visible during an outage.");
        Assert.That(GameObject.Find("TimerUI").GetComponent<CanvasGroup>().alpha,Is.Zero);
        float start=shift.CurrentGameHour;
        Assert.That(shift.TryAdvanceGameMinutes(29),Is.True);
        var presentation=PlayerDialogueUI.BeginInteraction();
        float held=shift.ElapsedShiftSeconds;
        for(int i=0;i<5;i++)yield return null;
        Assert.That(shift.ElapsedShiftSeconds,Is.EqualTo(held).Within(.001f));
        Assert.That(shift.RemainingEventGameMinutes,Is.EqualTo(1).Within(.001f));
        Assert.That(HudVisibility.IsHidden,Is.True);
        presentation.Dispose();
        Assert.That(HudVisibility.IsHidden,Is.False);Assert.That(HudVisibility.IsClockHidden,Is.True);
        shift.DevTimeScale=10000;
        for(int i=0;i<5;i++)yield return null;
        Assert.That((shift.CurrentGameHour-start)*60,Is.EqualTo(30).Within(.003f));
        held=shift.ElapsedShiftSeconds;
        for(int i=0;i<5;i++)yield return null;
        Assert.That(shift.ElapsedShiftSeconds,Is.EqualTo(held).Within(.001f));
        Assert.That(shift.TryAdvanceGameMinutes(30),Is.False,"Even scripted advances cannot exceed the event budget.");
        shift.DevTimeScale=1;shift.EndEventTimeBudget(first);HudVisibility.ShowClock(first);shift.EndEncounter(first);
        Assert.That(HudVisibility.IsClockHidden,Is.False);Assert.That(shift.TryBeginEncounter(second),Is.False);
        Assert.That(shift.TryAdvanceGameMinutes(5.1f),Is.True);
        Assert.That(shift.TryBeginEncounter(second),Is.True,"A deferred event can run after the recovery interval.");
        shift.EndEncounter(second);
        var config=(ShiftConfig)Get(shift,"shiftConfig");shift.InjectConfig(config);
        Assert.That(shift.TryBeginEncounter(first),Is.True,"A new day must not inherit the previous evening's recovery hour.");
        shift.EndEncounter(first);
        var outage=Object.FindFirstObjectByType<SnatcherPowerOutage>();
        shift.InjectConfig(config);
        var director=Object.FindFirstObjectByType<AbnormalEventDirector>();
        Assert.That(director.TryReserveExternalEncounter(outage),Is.True);
        Set(shift,"_phase",ShiftPhase.ENDED);Call(director,"Update");
        Assert.That(shift.IsEncounterRunning,Is.False,"Ending gameplay releases the external event's slot even while the Director is paused.");
        var run=PlayerDataManager.Instance.Data.run;
        for(int day=1;day<=10;day++)
        {
            run.currentDay=day;
            float scheduled=outage.ScheduledStartHour;
            Assert.That(scheduled,Is.InRange(20.5f,21f));
            Assert.That(outage.ScheduledStartHour,Is.EqualTo(scheduled),"Reloading does not reroll the day's schedule.");
        }
        var menu=Object.FindFirstObjectByType<MenuScreenController>();menu.ShowGameOver("Test");
        var panel=(GameObject)Get(menu,"_gameOverPanel");
        var button=panel.transform.Find("GameOverReturn");
        foreach(var label in button.GetComponentsInChildren<UnityEngine.UI.Text>(true))
        {
            Assert.That(label.alignment,Is.EqualTo(TextAnchor.MiddleCenter));
            Assert.That(label.rectTransform.anchorMin,Is.EqualTo(Vector2.zero));
            Assert.That(label.rectTransform.anchorMax,Is.EqualTo(Vector2.one));
        }
    }

    private SmillyChaseEncounter PrepareNightHunt()
    {
        var night=Object.FindFirstObjectByType<SmillyChaseEncounter>();
        night.ResetEncounter();
        var shift=Object.FindFirstObjectByType<ShiftTimeManager>();
        shift.InjectConfig((ShiftConfig)Get(shift,"shiftConfig"));
        Set(shift,"_phase",ShiftPhase.PREPARING);shift.TryStartShift();shift.DevSeekToHour(23.01f);
        var run=PlayerDataManager.Instance.Data.run;
        run.currentDay=1;run.theThingEscapedDay=0;run.theThingBlackoutDay=0;
        run.theThingIntroductionComplete=false;
        var player=Object.FindFirstObjectByType<PlayerController>();
        var elevator=(ElevatorTeleporter)Get(night,"huntElevator");
        var cabin=elevator.GetComponent<Collider>().bounds;
        var body=player.GetComponent<CharacterController>();body.enabled=false;
        player.transform.position=new Vector3(cabin.center.x,cabin.min.y,cabin.center.z);
        body.enabled=true;Physics.SyncTransforms();
        return night;
    }

    [UnityTest] public IEnumerator FailedNightHunterAttachmentReleasesEncounterSlot()
    {
        var night=PrepareNightHunt();
        var shift=Object.FindFirstObjectByType<ShiftTimeManager>();
        var competing=Object.FindFirstObjectByType<SnatcherPowerOutage>();
        var originalAgent=(UnityEngine.AI.NavMeshAgent)Get(night,"agent");
        var unavailableActor=new GameObject("Unavailable navigation actor");
        unavailableActor.SetActive(false);
        var unavailableAgent=unavailableActor.AddComponent<UnityEngine.AI.NavMeshAgent>();
        unavailableAgent.agentTypeID=originalAgent.agentTypeID;
        unavailableAgent.areaMask=originalAgent.areaMask;
        Set(night,"agent",unavailableAgent);
        try
        {
            Assert.That(shift.CanStartEncounter(night),Is.True);
            Assert.That(Call(night,"TryStartNightHunt"),Is.False);
            Assert.That(unavailableAgent.isOnNavMesh,Is.False);
            Assert.That(unavailableAgent.enabled,Is.False,"The failed attachment branch must have run.");
            Assert.That(((GameObject)Get(night,"chaser")).activeSelf,Is.False);
            Assert.That(shift.IsEncounterRunning,Is.False,"A failed spawn must release its slot.");
            Assert.That(night.Phase,Is.EqualTo(SmillyChaseEncounter.ChasePhase.Idle));
            Assert.That(shift.TryAdvanceGameMinutes(5.1f),Is.True);
            Assert.That(shift.TryBeginEncounter(competing),Is.True,"Other encounters can start after recovery.");
        }
        finally
        {
            shift.EndEncounter(competing);
            Set(night,"agent",originalAgent);Object.Destroy(unavailableActor);
        }
        yield break;
    }

    [UnityTest] public IEnumerator PatrolKeepsReservationsUntilNightHuntFinishes()
    {
        var night=PrepareNightHunt();
        var shift=Object.FindFirstObjectByType<ShiftTimeManager>();
        var director=Object.FindFirstObjectByType<AbnormalEventDirector>();
        var competing=Object.FindFirstObjectByType<SnatcherPowerOutage>();
        Assert.That(Call(night,"TryStartNightHunt"),Is.True);
        Assert.That(night.Phase,Is.EqualTo(SmillyChaseEncounter.ChasePhase.Patrolling));
        Assert.That(shift.IsEncounterOwnedBy(night),Is.True,"Entering patrol must retain the hunt slot.");
        Assert.That(director.TryReserveExternalEncounter(night),Is.True);
        Call(night,"BeginPursuit");
        Call(night,"BeginPatrol");
        Assert.That(shift.IsEncounterOwnedBy(night),Is.True);
        Assert.That(director.HasFreeEncounterSlot(competing),Is.False,"The reveal's Director reservation survives patrol.");
        Assert.That(shift.TryBeginEncounter(competing),Is.False);
        Assert.That(director.TryReserveExternalEncounter(competing),Is.False);
        night.ResetEncounter();
        Assert.That(shift.IsEncounterRunning,Is.False);
        Assert.That(director.HasFreeEncounterSlot(competing),Is.True);
        Assert.That(shift.TryBeginEncounter(competing),Is.False,"Finishing starts the recovery interval.");
        Assert.That(shift.TryAdvanceGameMinutes(5.1f),Is.True);
        Assert.That(director.TryReserveExternalEncounter(competing),Is.True);
        director.ReleaseExternalEncounter(competing);
        yield break;
    }

    [UnityTest] public IEnumerator NotebookEscortFollowsTheMovedNoteAndCurrentObstacles()
    {
        var arrival=Object.FindFirstObjectByType<CampusArrivalCutscene>();
        var player=Object.FindFirstObjectByType<PlayerController>();
        var guard=Object.FindFirstObjectByType<GuardPresentation>();
        var notebook=Object.FindFirstObjectByType<ShiftNotebook>();
        notebook.transform.position+=Vector3.forward*2f;
        Call(arrival,"InitializeOrientation");
        Vector3 target=(Vector3)Get(arrival,"notebookStandPoint");
        Assert.That(Vector3.ProjectOnPlane(target-notebook.FocusPoint,Vector3.up).magnitude,Is.EqualTo(2.1f).Within(.01f));
        Call(arrival,"PlaceGuard",new Vector3(59f,arrival.EntrancePath[0].y,32f),Quaternion.identity,true);
        var capsule=player.GetComponent<CharacterController>();capsule.enabled=false;
        player.transform.position=guard.transform.position+Vector3.forward*2.2f;capsule.enabled=true;
        Physics.SyncTransforms();
        var routine=(IEnumerator)Call(arrival,"EscortTo",target,true);
        Call(arrival,"StartOrientationSequence",routine);
        float deadline=Time.realtimeSinceStartup+35;
        while(Vector3.ProjectOnPlane(guard.transform.position-target,Vector3.up).magnitude>.25f &&
              arrival.IsPlaying && Time.realtimeSinceStartup<deadline)
        {PlayerDialogueUI.Current?.AdvanceDialogue();yield return null;}
        Assert.That(Vector3.ProjectOnPlane(guard.transform.position-target,Vector3.up).magnitude,Is.LessThan(.25f),
            $"Guard must navigate to the moved note. guard={guard.transform.position}, target={target}");
        arrival.Abort();
    }

    [UnityTest] public IEnumerator ClickingScareSkipsLongPresentationButAppliesStressOnce()
    {
        var shift=Object.FindFirstObjectByType<ShiftTimeManager>();
        Set(shift,"_phase",ShiftPhase.PREPARING);shift.TryStartShift();shift.DevSeekToHour(20f);
        var scare=Object.FindFirstObjectByType<SmillyFirstEntryEncounter>(FindObjectsInactive.Include);
        scare.enabled=true;Set(scare,"_hasEntered",true);Set(scare,"_untilNextScare",999f);
        Set(scare,"stunSeconds",20f);
        var clip=AudioClip.Create("Long scare test",44100*8,1,44100,false);Set(scare,"jumpscareSfx",clip);
        var stress=Object.FindFirstObjectByType<StressSystem>();stress.SetStress(10,scare);
        int before=stress.CurrentStress;
        Assert.That(shift.TryBeginEncounter(scare),Is.True);
        var routine=(IEnumerator)Call(scare,"PlayDarkRoomScare");
        Set(scare,"_lightScare",scare.StartCoroutine(routine));
        float held=shift.ElapsedShiftSeconds;
        yield return null;yield return null;
        Assert.That(HudVisibility.IsHidden,Is.True);Assert.That(shift.IsCinematicPaused,Is.True);
        var mouse=UnityEngine.InputSystem.Mouse.current;
        bool addedMouse=mouse==null;
        if(addedMouse)mouse=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        try
        {
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse,
                new UnityEngine.InputSystem.LowLevel.MouseState().WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
            yield return null;
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse,new UnityEngine.InputSystem.LowLevel.MouseState());
            float deadline=Time.realtimeSinceStartup+3;
            while(scare.IsLightScareActive&&Time.realtimeSinceStartup<deadline)
            {Assert.That(shift.ElapsedShiftSeconds,Is.EqualTo(held).Within(.001f));yield return null;}
            Assert.That(scare.IsLightScareActive,Is.False,"Click skips the eight-second sound and twenty-second stun.");
            Assert.That(stress.CurrentStress,Is.EqualTo(before+25));
            Assert.That(HudVisibility.IsHidden,Is.False);Assert.That(shift.IsCinematicPaused,Is.False);
            Assert.That(Object.FindFirstObjectByType<PlayerController>().HasScriptedControls,Is.False);
        }
        finally
        {
            if(addedMouse)UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);
            Object.Destroy(clip);
        }
    }
}
