using System.Collections;
using System.Linq;
using System.Reflection;
using NightShiftJanitor.Audio;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.TestTools;

public sealed class ElectricalCabinetRepairTests
{
    private GameObject _root;
    private ElectricalCabinetRepair _cabinet;
    private static readonly Vector3 Origin = Vector3.one * 10000f;
    [SetUp] public void SetUp()
    {
        _root = new GameObject("Repair geometry test"); _root.transform.position = Origin;
        _cabinet = _root.AddComponent<ElectricalCabinetRepair>();
    }
    [TearDown] public void TearDown() => Object.DestroyImmediate(_root);

    [TestCase(59.9f, true)] [TestCase(-59.9f, true)]
    [TestCase(60.1f, false)] [TestCase(-60.1f, false)]
    public void RepairStopsBeyondSixtyDegreesOnEitherSide(float yaw, bool allowed)
    {
        Assert.That(_cabinet.CanContinue(Origin + Vector3.back,
            Quaternion.Euler(0f, yaw, 0f) * Vector3.forward), Is.EqualTo(allowed));
    }
    [Test] public void FourMetresIsTheContinuationLimit()
    {
        Assert.That(_cabinet.CanContinue(Origin + Vector3.back * 4f, Vector3.forward), Is.True);
        Assert.That(_cabinet.CanContinue(Origin + Vector3.back * 4.01f, Vector3.forward), Is.False);
    }
    [Test] public void PausingKeepsProgressAndTwentySecondsCompletesRepair()
    {
        Resume(); _cabinet.TickRepair(7f, Origin + Vector3.back, Vector3.forward);
        _cabinet.PauseRepair(); _cabinet.TickRepair(20f, Origin + Vector3.back, Vector3.forward);
        Assert.That(_cabinet.RepairProgressSeconds, Is.EqualTo(7f));
        Resume(); _cabinet.TickRepair(1f, Origin + Vector3.back * 4.01f, Vector3.forward);
        Assert.That(_cabinet.IsRepairing, Is.False);
        Assert.That(_cabinet.RepairProgressSeconds, Is.EqualTo(7f));
        Resume(); _cabinet.TickRepair(12.9f, Origin + Vector3.back, Vector3.forward);
        Assert.That(_cabinet.IsRepairing, Is.True);
        _cabinet.TickRepair(.1f, Origin + Vector3.back, Vector3.forward);
        Assert.That(_cabinet.RepairProgressSeconds, Is.EqualTo(20f).Within(.001f));
        Assert.That(_cabinet.IsRepairing, Is.False);
    }
    [Test] public void AWallPausesWorkWithoutDiscardingIt()
    {
        Resume(); _cabinet.TickRepair(3f, Origin + Vector3.back, Vector3.forward);
        var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.transform.position = Origin + Vector3.back * .5f;
        wall.transform.localScale = new Vector3(1f, 1f, .1f);
        Physics.SyncTransforms();
        try
        {
            _cabinet.TickRepair(1f, Origin + Vector3.back, Vector3.forward);
            Assert.That(_cabinet.IsRepairing, Is.False);
            Assert.That(_cabinet.RepairProgressSeconds, Is.EqualTo(3f));
        }
        finally { Object.DestroyImmediate(wall); }
    }
    private void Resume() => typeof(ElectricalCabinetRepair).GetProperty("IsRepairing").SetValue(_cabinet, true);
}

public sealed class SnatcherPowerOutageSceneTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private int _snatcherSetting;
    [SetUp] public void RememberSettings() { SessionState.SetBool("NSJ.CampusArrivalTests",true); _snatcherSetting = PlayerPrefs.GetInt(GameplayOptions.SnatcherKey, 1); }
    [UnityTearDown] public IEnumerator Cleanup()
    {
        Time.captureFramerate = 0;
        if (Application.isPlaying)
        {
            Object.FindFirstObjectByType<SnatcherPowerOutage>()?.Cancel();
            yield return new ExitPlayMode();
        }
        SessionState.SetBool("NSJ.CampusArrivalTests",false);
        PlayerPrefs.SetInt(GameplayOptions.SnatcherKey, _snatcherSetting);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
    }

    [Test] public void MainSceneHasTheExistingCabinetAndASeparateRestroomSpawn()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        var outage = Object.FindFirstObjectByType<SnatcherPowerOutage>();
        Assert.That(outage, Is.Not.Null);
        var cabinet = Get<ElectricalCabinetRepair>(outage, "cabinet");
        Assert.That(cabinet.name, Is.EqualTo("DECOR_Electrical_Cabinet"));
        Assert.That(cabinet.RepairDuration, Is.InRange(1f,120f));
        Assert.That(Get<Transform>(outage, "restroomSpawn").position.z, Is.LessThan(-246f));
        Assert.That(Get<LightSwitchInteract[]>(outage, "powerSwitches").Length, Is.EqualTo(19));
        Assert.That(Get<AudioClip>(outage, "appearanceSfx"), Is.Null);
        Assert.That(Get<AudioSource>(outage, "appearanceSource").clip, Is.Null);
        Assert.That(outage.EffectiveImpactTime, Is.Zero);
        var gameSfx = Object.FindFirstObjectByType<GameSfx>();
        Assert.That(gameSfx, Is.Not.Null);
        var powerCut = Get<GameSfx.Entry[]>(gameSfx, "entries").Single(entry => entry.id == SfxId.PowerCut);
        Assert.That(powerCut.clips.Select(clip => clip.name), Is.EqualTo(new[] { "power_cut" }));
        var nightHunter = Object.FindFirstObjectByType<SmillyChaseEncounter>();
        Assert.That(Get<AudioClip>(nightHunter, "breakerSfx"), Is.Null, "The night hunt also uses the shared breaker cue.");
        Assert.That(Object.FindObjectsByType<ClassroomHidingDoor>(FindObjectsSortMode.None)
            .Count(door => Get<ClassroomHidingDoor>(door, "_primaryLeaf") == null && Get<bool>(door, "lockedForShift")), Is.EqualTo(3));
        Assert.That(Get<bool>(outage, "automatic"), Is.True);
        Assert.That(Get<float>(outage, "startHour"), Is.LessThan(23f));
    }

    [UnityTest] public IEnumerator BlackoutChecksRepairAndCompletionRunInOrder()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        yield return new EnterPlayMode(); yield return null;
        PlayerPrefs.SetInt(GameplayOptions.SnatcherKey, 1);
        var outage = Object.FindFirstObjectByType<SnatcherPowerOutage>();
        Set(outage, "automatic", false);
        var bootstrapper = Object.FindFirstObjectByType<DayBootstrapper>();
        var run = PlayerDataManager.Instance.Data.run;
        run.campusArrivalSeen = true;
        run.campusArrivalDay = run.currentDay;
        bootstrapper.GetType().GetMethod("EnterGameplay", Private).Invoke(bootstrapper, new object[] { false });
        Object.FindFirstObjectByType<MarceClassroomEncounter>().enabled = false;
        var shift = Object.FindFirstObjectByType<ShiftTimeManager>();
        Time.timeScale = 1f; Time.captureFramerate = 30;
        Set(shift, "_phase", ShiftPhase.PREPARING); shift.TryStartShift(); shift.DevSeekToHour(20.1f);
        var director = Object.FindFirstObjectByType<AbnormalEventDirector>(); director.SetGameplayPaused(true);
        Object.FindFirstObjectByType<MissionSystem>().AcceptMission();
        var stress = Object.FindFirstObjectByType<StressSystem>(); stress.ForceStress(0, outage);
        outage.RestoreCompletedDay(0);
        var cabinet = Get<ElectricalCabinetRepair>(outage, "cabinet");
        var snatcher = Get<WeepingAngelEncounter>(outage, "snatcher");
        var brain = Get<WeepingAngelController>(snatcher, "brain");
        PlaceAtPanel(outage, cabinet);
        var introduction = Object.FindFirstObjectByType<SmillyFirstEntryEncounter>();
        Set(introduction, "_hasEntered", true);
        Set(outage, "automatic", true);
        shift.DevSeekToHour(19.8f);
        yield return null; yield return null;
        Assert.That(outage.IsRunning, Is.False, "The scheduled outage waits for its 20:30–21:00 start.");
        var powerSwitches = Get<LightSwitchInteract[]>(outage, "powerSwitches");
        for(int i=0;i<powerSwitches.Length;i++) powerSwitches[i].SetLights(i % 3 != 0);
        bool[] before = System.Array.ConvertAll(powerSwitches, item => item.SwitchOn);
        var gameSfx = Object.FindFirstObjectByType<GameSfx>();
        var gameSfxSource = Get<AudioSource>(gameSfx, "_flat");
        gameSfxSource.Stop();
        shift.DevSeekToHour(outage.ScheduledStartHour+.01f);
        for (int i = 0; i < 10 && !outage.IsRunning; i++) yield return null;
        Assert.That(outage.IsRunning, Is.True, $"The standalone outage should start automatically: hour={shift.CurrentGameHour}, controls={outage.Player.HasScriptedControls}, mission={Get<MissionSystem>(outage, "mission").IsAccepted}, position={outage.Player.transform.position}, retry={Get<float>(outage, "_retryAt")}, time={Time.time}.");
        yield return null;
        Assert.That(outage.HasPowerCut, Is.True, "Power should cut on the next update when there is no intro cue.");
        Assert.That(snatcher.IsActive, Is.True);
        yield return null;
        Assert.That(gameSfxSource.isPlaying, Is.True, "The breaker sound should play when power is cut.");
        Assert.That(HudVisibility.IsClockHidden,Is.True);
        Assert.That(HudVisibility.IsHidden,Is.False,"Repair instructions remain visible.");
        float budgetStartHour=shift.CurrentGameHour-(30f-shift.RemainingEventGameMinutes)/60f;
        shift.TryAdvanceGameMinutes(45f);
        Assert.That((shift.CurrentGameHour-budgetStartHour)*60f,Is.EqualTo(30f).Within(.005f));
        float cappedTime=shift.ElapsedShiftSeconds;
        for(int i=0;i<5;i++)yield return null;
        Assert.That(shift.ElapsedShiftSeconds,Is.EqualTo(cappedTime).Within(.001f));
        Assert.That(brain.IsHunting, Is.False, "It waits in the restroom until the first repair press.");
        Assert.That(snatcher.Body.position.z, Is.LessThan(-246f));
        foreach (var lightSwitch in Get<LightSwitchInteract[]>(outage, "powerSwitches"))
        { Assert.That(lightSwitch.SwitchOn, Is.False); Assert.That(lightSwitch.LightsOn, Is.False); }
        yield return null;
        Assert.That(Get<GuidanceTarget>(outage,"cabinetGuidance").IsHighlighted, Is.False,
            "The cabinet must wait until the player checks the dead lights.");
        var highlighted = powerSwitches.Single(item => item != null && item.TryGetComponent(out GuidanceTarget target) && target.IsHighlighted);
        Assert.That(highlighted.name, Does.Not.StartWith("East_"), "The three locked classrooms cannot route the player to a switch.");
        var lockedRoomSwitch = powerSwitches.Single(item => item != null && item.name == "East_Lower Switch");
        Vector3 byLockedDoor = lockedRoomSwitch.transform.position + Vector3.right * 2f;
        byLockedDoor.y = 4.5f;
        Place(outage.Player, byLockedDoor);
        yield return new WaitForSeconds(.3f);
        var relocatedHighlight = powerSwitches.Single(item => item != null && item.TryGetComponent(out GuidanceTarget target) && target.IsHighlighted);
        Assert.That(relocatedHighlight, Is.Not.SameAs(highlighted));
        Assert.That(relocatedHighlight.name, Does.Not.StartWith("East_"));
        Assert.That(relocatedHighlight.GetComponent<GuidanceTarget>().OutlineRenderers.Count, Is.GreaterThan(0));

        Get<PlayerDialogueUI>(outage, "_dialogue")?.Clear();
        var roomSwitch = System.Array.Find(Get<LightSwitchInteract[]>(outage, "powerSwitches"), item => item.name == "North_B Switch");
        Assert.That(roomSwitch, Is.Not.Null);
        var switchSurface = roomSwitch.GetComponentInChildren<Collider>();
        outage.Player.transform.rotation = Quaternion.LookRotation(-roomSwitch.transform.forward);
        Vector3 nearSwitch = roomSwitch.transform.position + roomSwitch.transform.forward * .8f; nearSwitch.y = 4.5f;
        Place(outage.Player, nearSwitch);
        outage.PlayerCamera.transform.LookAt(switchSurface.bounds.center);
        Assert.That(outage.Player.GetComponent<PlayerInteraction>().CanReachSwitch(roomSwitch), Is.True,
            $"camera={outage.PlayerCamera.transform.position}, switch={switchSurface.bounds.center}");
        roomSwitch.Interact(outage.Player.gameObject);
        yield return null;
        Assert.That(System.Array.Exists(powerSwitches, item => item.TryGetComponent(out GuidanceTarget target) && target.IsHighlighted), Is.False);
        Get<PlayerDialogueUI>(outage, "_dialogue")?.Clear();
        yield return null; yield return null;
        Assert.That(outage.CanRepair, Is.True);
        yield return null;
        var cabinetGuide=Get<GuidanceTarget>(outage,"cabinetGuidance");
        Assert.That(cabinetGuide.IsHighlighted, Is.True);
        Assert.That(cabinetGuide.OutlineRenderers.Count,Is.GreaterThan(0),"A highlighted flag without outline geometry is invisible.");
        foreach(var renderer in cabinetGuide.OutlineRenderers)
            Assert.That(renderer.bounds.size.magnitude,Is.LessThan(Get<Collider>(cabinet,"interactionSurface").bounds.size.magnitude*1.1f),"Do not outline the combined static floor mesh.");
        Assert.That(brain.speedMultiplier, Is.EqualTo(.55f).Within(.001f));
        Vector3 cabinetView=cabinet.RepairPoint+Vector3.left*5f;cabinetView.y=4.5f;
        Place(outage.Player,cabinetView);outage.PlayerCamera.transform.LookAt(cabinet.RepairPoint);
        ScreenCapture.CaptureScreenshot("Library/CabinetGuidance.png");yield return null;yield return null;
        Assert.That(roomSwitch.LightsOn, Is.False, "Checking a dead switch cannot restore power.");
        PlaceAtPanel(outage, cabinet);
        Assert.That(cabinet.CanContinue(outage.PlayerCamera.transform.position, outage.PlayerCamera.transform.forward), Is.True);
        var interaction = outage.Player.GetComponent<PlayerInteraction>();
        interaction.ProcessInteraction(false, false);
        interaction.ProcessInteraction(true, false);
        Assert.That(cabinet.IsRepairing, Is.True, "One press latches repair without holding E.");
        Assert.That(outage.Player.HasScriptedControls, Is.False);
        Assert.That(outage.HasStartedHunting, Is.True);
        yield return new WaitForSeconds(.25f);
        Assert.That(brain.IsHunting, Is.True);
        brain.enabled = false; brain.GetComponent<NavMeshAgent>().isStopped = true;
        Assert.That(cabinet.RepairProgressSeconds, Is.GreaterThan(0f));
        Assert.That(Get<UnityEngine.UI.Image>(interaction,"holdProgressImage").fillAmount, Is.GreaterThan(0f));
        Assert.That(Get<GuidanceTarget>(outage,"cabinetGuidance").IsHighlighted, Is.True);
        Assert.That(Get<MissionSystem>(outage,"mission").PowerObjectivesSuspended, Is.True);
        float observeUntil = Time.time + 5f;
        while (Time.time < observeUntil) yield return null;
        Assert.That(cabinet.IsRepairing, Is.True, "Repair must keep running after E is released.");
        Assert.That(cabinet.NormalizedProgress, Is.GreaterThan(.2f));
        var progressImage = Get<UnityEngine.UI.Image>(interaction,"holdProgressImage");
        Assert.That(progressImage.isActiveAndEnabled && progressImage.gameObject.activeInHierarchy, Is.True);
        Assert.That(progressImage.fillAmount, Is.EqualTo(cabinet.NormalizedProgress).Within(.01f));
        ScreenCapture.CaptureScreenshot("Library/SnatcherPanelRepair.png");
        yield return null;
        float retained = cabinet.RepairProgressSeconds;
        outage.PlayerCamera.transform.rotation = Quaternion.LookRotation(-outage.PlayerCamera.transform.forward);
        yield return null; yield return null;
        Assert.That(cabinet.IsRepairing, Is.False);
        Assert.That(cabinet.RepairProgressSeconds, Is.EqualTo(retained).Within(.05f));
        Assert.That(outage.HasStartedHunting, Is.True, "Pausing repair must not put the monster back to sleep.");
        PlaceAtPanel(outage, cabinet); cabinet.Interact(outage.Player.gameObject);
        float deadline = Time.time + 25f;
        while (outage.IsRunning && Time.time < deadline) yield return null;
        Assert.That(outage.IsRunning, Is.False, $"Repair did not finish: {cabinet.RepairProgressSeconds}, position={outage.PlayerCamera.transform.position}, target={cabinet.RepairPoint}");
        Assert.That(snatcher.IsActive, Is.False);
        Assert.That(cabinet.RepairProgressSeconds, Is.EqualTo(cabinet.RepairDuration));
        for(int i=0;i<powerSwitches.Length;i++) Assert.That(powerSwitches[i].SwitchOn, Is.EqualTo(before[i]), powerSwitches[i].name);
        Assert.That(Get<MissionSystem>(outage,"mission").PowerObjectivesSuspended, Is.False);
        Assert.That(outage.CompletedDay, Is.EqualTo(PlayerDataManager.Instance.Data.run.currentDay));
        Assert.That(HudVisibility.IsClockHidden,Is.False);
        Assert.That(float.IsPositiveInfinity(shift.RemainingEventGameMinutes),Is.True);
        Assert.That(outage.TryBegin(out _), Is.False, "Only one completed outage per shift.");
        yield return new ExitPlayMode();
    }

    private static void PlaceAtPanel(SnatcherPowerOutage outage, ElectricalCabinetRepair cabinet)
    {
        Vector3 feet = cabinet.RepairPoint + Vector3.left * 1.15f; feet.y = 4.5f;
        outage.Player.transform.rotation = Quaternion.LookRotation(Vector3.right);
        Place(outage.Player, feet); outage.PlayerCamera.transform.LookAt(cabinet.RepairPoint);
    }
    private static void Place(PlayerController player, Vector3 feet)
    {
        var body = player.GetComponent<CharacterController>(); body.enabled = false;
        player.transform.position = feet + Vector3.up * (body.height * .5f - body.center.y + .04f);
        body.enabled = true; player.GetComponent<PlayerMovement>().RestoreVelocity(Vector3.zero); Physics.SyncTransforms();
    }
    private static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, Private).GetValue(target);
    private static void Set(object target, string field, object value) => target.GetType().GetField(field, Private).SetValue(target, value);
}
