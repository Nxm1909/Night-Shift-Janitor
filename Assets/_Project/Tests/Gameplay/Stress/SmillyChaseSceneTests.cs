using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class SmillyChaseSceneTests
    {
        [UnitySetUp] public IEnumerator ProtectUserSaves()
        {
            UnityEditor.SessionState.SetBool("NSJ.CampusArrivalTests",true);
            yield break;
        }
        [UnityTest]
        public IEnumerator EndOfShiftChecksClassroomsBeforeHighlightingCommonAreaSwitches()
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
            yield return new EnterPlayMode();
            yield return null;
            var localization = GameLocalization.InitializeAsync();
            while (!localization.IsCompleted) yield return null;
            Assert.That(localization.IsCompletedSuccessfully, Is.True);
            var chase = Object.FindAnyObjectByType<SmillyChaseEncounter>();
            var player = (PlayerController)Get(chase, "player");
            var shift = Object.FindAnyObjectByType<ShiftTimeManager>();
            var bootstrapper = Object.FindAnyObjectByType<DayBootstrapper>();
            bootstrapper.GetType().GetMethod("EnterGameplay", Private).Invoke(bootstrapper, new object[] { false });
            Object.FindAnyObjectByType<NightShiftJanitor.Gameplay.CampusArrivalCutscene>()?.Abort();
            Set(shift, "_phase", ShiftPhase.PREPARING);
            shift.TryStartShift();
            shift.DevSeekToHour(19f);
            Object.FindAnyObjectByType<AbnormalEventDirector>()?.SetGameplayPaused(true);

            var floor = (List<LightSwitchInteract>)Get(chase, "_floorLightSwitches");
            var randomized = (List<LightSwitchInteract>)Get(chase, "_randomizedClassroomLights");
            Assert.That(floor.Count, Is.GreaterThan(7));
            Assert.That(randomized.Count, Is.GreaterThanOrEqualTo(5));
            Assert.That(randomized.Count(item => item.SwitchOn), Is.InRange(1, 2));
            Assert.That(randomized.Any(item => !item.SwitchOn), Is.True);
            var northB = ((LightSwitchInteract[])Get(chase, "requiredLights"))[0];
            Assert.That(randomized.Contains(northB), Is.False);
            Assert.That(northB.SwitchOn, Is.False);
            var originalSwitches = floor.Select(item => item.SwitchOn).ToArray();
            var clockSave = new GameplayClockSaveData();
            shift.CaptureState(clockSave);
            Assert.That(shift.RestoreState(clockSave), Is.True);
            Assert.That(floor.Select(item => item.SwitchOn), Is.EqualTo(originalSwitches));

            var mission = (MissionSystem)Get(chase, "mission");
            mission.AcceptMission();
            var parking = Object.FindAnyObjectByType<CartReturnZone>();
            Assert.That(parking, Is.Not.Null);
            var parkingBox = parking.GetComponent<BoxCollider>();
            var parkingMarker = parking.GetComponent<LineRenderer>();
            var shiftCart = (PushableCart)Get(parking, "cart");
            Assert.That(parkingBox.isTrigger, Is.True);
            var cartSize = (Vector3)typeof(PushableCart).GetProperty("BodySize", Private).GetValue(shiftCart);
            Assert.That(parkingBox.size, Is.EqualTo(cartSize * 1.3f));
            Assert.That(parkingMarker.sharedMaterial.shader.isSupported, Is.True);
            Assert.That(parkingMarker.enabled, Is.False);
            var lights = mission.ObjectiveStates.Single(item => item.Defintion.ObjectiveId == ObjectiveId.TurnOffLights);
            var commonLights = mission.ObjectiveStates.Single(item => item.Defintion.ObjectiveId == ObjectiveId.TurnOffCommonAreaLights);
            var classrooms = (LightSwitchInteract[])Get(chase, "classroomSweepSwitches");
            var commonAreas = (LightSwitchInteract[])Get(chase, "commonAreaSweepSwitches");
            var outlines = (Dictionary<LightSwitchInteract, List<MeshRenderer>>)Get(chase, "_sweepSwitchOutlines");
            Assert.That(classrooms.Any(item => item.name.Contains("East") || item.name.Contains("Lab") ||
                item.name.Contains("Computer")), Is.False);
            Assert.That(mission.IsObjectiveVisible(lights), Is.False);
            yield return null;
            int alreadyOff = classrooms.Count(item => !item.SwitchOn);
            Assert.That(lights.CurrentProgress, Is.EqualTo(alreadyOff));
            Assert.That(lights.Defintion.TargetAmount, Is.EqualTo(classrooms.Length));
            Assert.That(lights.Defintion.displayMode, Is.EqualTo(ObjectiveDisplayMode.Count));
            var oldSave = new GameplayMissionSaveData();
            mission.CaptureSaveData(oldSave);
            oldSave.objectives.RemoveAll(item => item.objectiveId == (int)ObjectiveId.TurnOffCommonAreaLights);
            oldSave.objectives.Single(item => item.objectiveId == (int)ObjectiveId.TurnOffLights).progress =
                floor.Count - 1;
            Assert.That(mission.RestoreSaveData(oldSave), Is.True);
            yield return null;
            Assert.That(lights.CurrentProgress, Is.EqualTo(alreadyOff));

            foreach (var task in mission.ObjectiveStates)
            {
                if (task == lights || task == commonLights) continue;
                MissionEvents.ActivateObjective(task.Defintion.ObjectiveId);
                MissionEvents.ReportProgress(task.Defintion.ObjectiveId, task.Defintion.TargetAmount);
            }
            Assert.That(mission.IsObjectiveVisible(lights), Is.True);
            Assert.That(mission.IsObjectiveVisible(commonLights), Is.False);
            Assert.That(outlines.Values.SelectMany(item => item).Any(item => item.enabled), Is.False);
            Assert.That(lights.CurrentProgress, Is.EqualTo(alreadyOff));

            var marce = Object.FindAnyObjectByType<MarceClassroomEncounter>();
            PlayerDataManager.Instance.Data.run.marceIntroductionComplete = true;
            marce.ResetEncounter();
            Place(player, new Vector3(-604.84f, 4.425f, -204f));
            player.transform.rotation = Quaternion.identity;
            Assert.That(chase.GetType().GetProperty("IsFinalLightSweep", Private).GetValue(chase), Is.EqualTo(true));
            Assert.That(chase.GetType().GetProperty("PlayerOnHuntFloor", Private).GetValue(chase), Is.EqualTo(true));
            var feet = player.transform.position;
            feet.y = player.GetComponent<CharacterController>().bounds.min.y;
            Assert.That(NavMesh.SamplePosition(feet, out var playerNav, 1.25f, NavMesh.AllAreas), Is.True,
                $"No navigable floor at {feet}.");
            var findSpawn = marce.GetType().GetMethod("TryFindSpawn", Private);
            bool spawnedNearPlayer = false;
            for (int i = 0; i < 12 && !spawnedNearPlayer; i++)
                spawnedNearPlayer = (bool)findSpawn.Invoke(marce, new object[] { player.transform, false });
            if (!spawnedNearPlayer)
            {
                var sampleFloor = marce.GetType().GetMethod("TryGetSpawnSurface", Private);
                var sampleSpawn = marce.GetType().GetMethod("TryGetSpawnFloor", Private);
                var report = new System.Text.StringBuilder($"No Marce spawn near {feet} ({playerNav.position}).");
                foreach (float offset in new[] { -8f, -6f, 6f, 8f })
                {
                    var point = feet + Vector3.forward * offset;
                    object[] floorArgs = { point, feet.y, null, true };
                    bool validFloor = (bool)sampleFloor.Invoke(marce, floorArgs);
                    object[] spawnArgs = { point, feet.y, feet, playerNav.position, null, null, true };
                    bool validPath = (bool)sampleSpawn.Invoke(marce, spawnArgs);
                    report.Append($" {point} floor={validFloor} at {floorArgs[2]} spawn={validPath}.");
                }
                Assert.Fail(report.ToString());
            }

            marce.enabled = false;
            var smilly = Object.FindAnyObjectByType<SmillyFirstEntryEncounter>();
            var northA = floor.Single(item => item.name == "North_A Switch");
            northA.SetLights(false);
            Place(player, new Vector3(-559.9f, 4.445f, -253.54f));
            yield return null;
            yield return null;
            Assert.That(Get(smilly, "_trackingSweepRoom"), Is.EqualTo(true));
            Set(smilly, "_huntRoomTime", 20f);
            for (int i = 0; i < 20 && !smilly.IsLightScareActive; i++) yield return null;
            Assert.That(smilly.IsLightScareActive, Is.True, "Smilly appears in a dark room during the final sweep.");

            foreach (var light in classrooms) light.SetLights(false);
            yield return null;
            Assert.That(mission.IsObjectiveVisible(commonLights), Is.True);
            var lastSwitch = commonAreas.First(item => item.SwitchOn);
            Assert.That(outlines[lastSwitch].Any(item => item.enabled), Is.True);
            foreach (var light in commonAreas) light.SetLights(false);
            yield return null;
            Assert.That(mission.AreAllObjectivesCompleted, Is.True);
            Assert.That(parkingMarker.enabled, Is.False, "Cart parking is no longer required for signing out.");
            lastSwitch.SetLights(true);
            yield return null;
            Assert.That(commonLights.CurrentProgress, Is.EqualTo(commonAreas.Length - 1));
            Assert.That(mission.AreAllObjectivesCompleted, Is.False);
            Assert.That(parkingMarker.enabled, Is.False);

            lastSwitch.SetLights(false);
            yield return null;
            Assert.That(mission.AreAllObjectivesCompleted, Is.True);
            var cartBody = shiftCart.GetComponent<Rigidbody>();
            Vector3 parkedPosition = cartBody.position + parkingBox.bounds.center - shiftCart.BodyCenter;
            cartBody.position = parkedPosition + Vector3.right * (parkingBox.bounds.extents.x + 0.1f);
            Assert.That(parking.IsCartParked, Is.False);

            var notebook = Object.FindAnyObjectByType<ShiftNotebook>();
            var preview = (MissionPreview)Get(notebook, "missionPreview");
            var endShiftButton = (UnityEngine.UI.Button)Get(preview, "endShiftButton");
            Set(preview, "shiftWage", 0);
            Set(preview, "shiftStressRelief", 0f);
            notebook.Interact(player.gameObject);
            Assert.That(endShiftButton.gameObject.activeInHierarchy, Is.True);
            endShiftButton.onClick.Invoke();
            Assert.That(shift.CurrentPhase, Is.EqualTo(ShiftPhase.ENDED));
        }

        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        private float _previousVolume;
        private bool _muted;
        private RunSaveData _run;
        private int _previousEscapeDay;
        private int _previousBlackoutDay;
        private int _previousLightCheckedDay;
        private int _previousDay;
        private bool _previousIntroductionComplete;

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (_run != null)
            {
                _run.theThingEscapedDay = _previousEscapeDay;
                _run.theThingBlackoutDay = _previousBlackoutDay;
                _run.theThingLightCheckedDay = _previousLightCheckedDay;
                _run.currentDay = _previousDay;
                _run.theThingIntroductionComplete = _previousIntroductionComplete;
            }
            if (_muted) AudioListener.volume = _previousVolume;
            if (Application.isPlaying) yield return new ExitPlayMode();
            UnityEditor.SessionState.SetBool("NSJ.CampusArrivalTests",false);
            SaveManager.UseDefaultSaveService();
        }

        [UnityTest]
        public IEnumerator TheThingPatrolsBeforeStartingItsOneTimeIntroductionOnSight()
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
            yield return new EnterPlayMode();
            yield return null;
            var localization = GameLocalization.InitializeAsync();
            while (!localization.IsCompleted) yield return null;
            Assert.That(localization.IsCompletedSuccessfully, Is.True);

            var chase = Object.FindAnyObjectByType<SmillyChaseEncounter>();
            Assert.That(chase, Is.Not.Null, "MainScene must load The Thing encounter.");
            var player = (PlayerController)Get(chase, "player");
            var agent = (NavMeshAgent)Get(chase, "agent");
            var shift = Object.FindAnyObjectByType<ShiftTimeManager>();
            var bootstrapper = Object.FindAnyObjectByType<DayBootstrapper>();
            Assert.That(bootstrapper, Is.Not.Null);
            Assert.That(shift, Is.Not.Null);
            Time.timeScale = 1f;
            bootstrapper.GetType().GetMethod("EnterGameplay", Private).Invoke(bootstrapper, new object[] { false });
            Set(shift, "_phase", ShiftPhase.PREPARING);
            shift.TryStartShift();
            Object.FindAnyObjectByType<AbnormalEventDirector>()?.SetGameplayPaused(true);
            Object.FindAnyObjectByType<NightShiftJanitor.Gameplay.CampusArrivalCutscene>()?.Abort();
            PrepareRunForHunt();

            var hud = Object.FindAnyObjectByType<MissionHUD>(FindObjectsInactive.Include);
            var mission = (MissionSystem)Get(chase, "mission");
            Assert.That(mission.AcceptMission(), Is.True);
            var classroomDoor = ((ClassroomHidingDoor[])Get(chase, "_classroomDoors"))[0];
            var hinge = (Transform)Get(classroomDoor, "_hinge");
            Assert.That(Mathf.Abs(Vector3.Dot(hinge.position - classroomDoor.Center, classroomDoor.Inward)), Is.LessThan(0.08f));
            var otherLeaf = (ClassroomHidingDoor)Get(classroomDoor, "_otherLeaf");
            Vector3 byDoor = (classroomDoor.Center + otherLeaf.Center) * 0.5f - classroomDoor.Inward * 3f;
            byDoor.y = 4.425f;
            Place(player, byDoor);
            classroomDoor.Interact(player.gameObject);
            float doorDeadline = Time.time + 2f;
            while (DoorFlag(classroomDoor, "IsOpening") && Time.time < doorDeadline) yield return null;
            Assert.That(DoorFlag(classroomDoor, "IsOpen"), Is.True);
            Assert.That(classroomDoor.InteractionPrompt, Is.EqualTo(GameLocalization.Pair(
                "[E] Đóng cửa lớp", "[E] Close classroom door")));
            Place(player, byDoor + classroomDoor.Inward * 3f);
            var body = player.GetComponent<CharacterController>();
            var leafCollider = hinge.GetComponentsInChildren<Collider>().First(collider => collider.enabled && !collider.isTrigger);
            Vector3 playerInDoorway = player.transform.position;
            classroomDoor.Interact(player.gameObject);
            yield return null;
            yield return null;
            Assert.That(Physics.GetIgnoreCollision(body, leafCollider), Is.True, "A moving leaf does not collide with the player.");
            doorDeadline = Time.time + 2f;
            while (DoorFlag(classroomDoor, "IsOpening") && Time.time < doorDeadline) yield return null;
            Assert.That(DoorFlag(classroomDoor, "IsOpen"), Is.False);
            Vector3 displacement = Vector3.ProjectOnPlane(player.transform.position - playerInDoorway, Vector3.up);
            Assert.That(displacement.magnitude, Is.LessThan(0.05f), "Closing must not push the player.");
            Place(player, byDoor);
            for (int i = 0; i < 5; i++) yield return null;
            Assert.That(Physics.GetIgnoreCollision(body, leafCollider), Is.False);

            var elevator = (ElevatorTeleporter)Get(chase, "huntElevator");
            Bounds cabin = elevator.GetComponent<Collider>().bounds;
            Place(player, new Vector3(cabin.center.x, cabin.min.y, cabin.center.z));
            shift.DevSeekToHour(23.01f);
            yield return null;
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Patrolling));
            Assert.That(hud.CurrentThreatStage, Is.EqualTo(MissionHUD.ThreatStage.ApproachingElevators));
            Assert.That(((TMPro.TMP_Text)Get(hud, "_escapeText")).text,
                Is.EqualTo(GameLocalization.Pair("Đi đến thang máy", "Head to the elevators")));
            for (int i = 0; i < 60 && !agent.hasPath; i++) yield return null;
            Assert.That(agent.hasPath, Is.True, "The Thing patrols while the introduction is still pending.");

            Vector3 hunterFloor = new(-604.84f, 4.425f, -227f);
            Vector3 sightingFloor = new(-604.84f, 4.425f, -235f);
            Vector3 towardsPlayer = (sightingFloor - hunterFloor).normalized;
            Assert.That(agent.Warp(hunterFloor), Is.True);
            agent.ResetPath();
            agent.transform.rotation = Quaternion.LookRotation(-towardsPlayer);
            Place(player, sightingFloor);
            player.transform.rotation = Quaternion.LookRotation(towardsPlayer);
            Set(chase, "_pathTimer", 0f);
            yield return null;
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Patrolling),
                "Entering the corridor behind the hunter leaves the introduction pending.");

            agent.ResetPath();
            agent.transform.rotation = Quaternion.LookRotation(towardsPlayer);
            Vector3 target = player.GetComponent<CharacterController>().bounds.center;
            var canSee = chase.GetType().GetMethod("CanSeePlayer", Private);
            Assert.That(canSee.Invoke(chase, new object[] { target }), Is.True, $"Clear sight from {agent.nextPosition} to {target}.");
            var isSheltered = chase.GetType().GetMethod("IsSheltered", Private);
            Assert.That(isSheltered.Invoke(chase, new object[] { target }), Is.False);

            var doors = (ClassroomHidingDoor[])Get(chase, "_classroomDoors");
            var buildEscape = chase.GetType().GetMethod("TryBuildRevealEscape", Private);
            object[] normalRoute = { sightingFloor, null, null, null, false };
            Assert.That(buildEscape.Invoke(chase, normalRoute), Is.True);
            Assert.That(normalRoute[4], Is.False, "Use a continuous run if another doorway avoids the hunter.");
            ClassroomHidingDoor stagedDoor = null;
            foreach (var door in doors)
            {
                Set(chase, "_classroomDoors", new[] { door });
                object[] args = { sightingFloor, null, null, null, false };
                if (!(bool)buildEscape.Invoke(chase, args) || !(bool)args[4]) continue;
                stagedDoor = door;
                break;
            }
            Assert.That(stagedDoor, Is.Not.Null, "The fixture needs a doorway that requires a camera cut.");

            var cart = (PushableCart)Get(elevator, "nightEscapeCart");
            var cartBody = cart.GetComponent<Rigidbody>();
            cartBody.position = sightingFloor + towardsPlayer * (float)Get(cart, "pushDistance");
            cartBody.rotation = player.transform.rotation * Quaternion.Euler(0f, (float)Get(cart, "facingOffset"), 0f);
            Physics.SyncTransforms();
            cart.Interact(player.gameObject);
            Assert.That(cart.IsPushedBy(player.transform), Is.True);

            Set(chase, "_pathTimer", 0f);
            yield return null;
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Revealing),
                "The hunter's sighting starts the introduction even when the player faces away.");
            Assert.That(hud.CurrentThreatStage, Is.EqualTo(MissionHUD.ThreatStage.ApproachingElevators));
            float revealDeadline = Time.time + 55f;
            while (chase.Phase == SmillyChaseEncounter.ChasePhase.Revealing && Time.time < revealDeadline)
                yield return null;
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Patrolling));
            Assert.That(hud.CurrentThreatStage, Is.EqualTo(MissionHUD.ThreatStage.TheThing));
            Assert.That(((TMPro.TMP_Text)Get(hud, "_escapeText")).text,
                Is.EqualTo(GameLocalization.Pair("THOÁT RA!!!", "GET OUT!!!")));
            foreach (TMPro.TMP_Text task in
                     (System.Collections.IEnumerable)((System.Collections.IDictionary)Get(hud, "objectiveTexts")).Values)
                Assert.That(task.color.r, Is.GreaterThan(task.color.g));
            Assert.That(chase.IsHidingInClassroom, Is.True);
            Assert.That(Get(chase, "_hidingDoor"), Is.SameAs(stagedDoor));
            Assert.That(cart.IsPushedBy(player.transform), Is.False, "The player abandons the cart before hiding.");
            if (_run != null) Assert.That(_run.theThingIntroductionComplete, Is.True);
            chase.GetType().GetMethod("ReleaseHidingSpot", Private).Invoke(chase, null);
            Set(chase, "_classroomDoors", doors);

            Assert.That(agent.Warp(hunterFloor), Is.True);
            agent.ResetPath();
            agent.transform.rotation = Quaternion.LookRotation(towardsPlayer);
            Place(player, sightingFloor);
            Set(chase, "_ignoreSightUntil", 0f);
            Set(chase, "_pathTimer", 0f);
            yield return null;
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Alerted),
                "The next sighting goes through the normal chase alert.");
        }

        [UnityTest]
        public IEnumerator TheThingCutsPowerAt2300PatrolsX10AndLeavesClassroomShelters()
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
            yield return new EnterPlayMode();
            yield return null;

            var chase = Object.FindAnyObjectByType<SmillyChaseEncounter>();
            Assert.That(chase, Is.Not.Null);
            var player = (PlayerController)Get(chase, "player");
            var shift = Object.FindAnyObjectByType<ShiftTimeManager>();
            var bootstrapper = Object.FindAnyObjectByType<DayBootstrapper>();
            Assert.That(player, Is.Not.Null);
            Assert.That(shift, Is.Not.Null);
            Assert.That(bootstrapper, Is.Not.Null);
            Assert.That(chase.UsesNightHunter, Is.True);
            Assert.That(shift.ContinueAfterEnd, Is.True);
            var classroomDoors = Object.FindObjectsByType<ClassroomHidingDoor>(FindObjectsSortMode.None);
            Assert.That(classroomDoors.Length, Is.GreaterThanOrEqualTo(11),
                "X10 should expose at least one left door leaf per classroom.");
            var primaryLeaves = (ClassroomHidingDoor[])Get(chase, "_classroomDoors");
            Assert.That(primaryLeaves.Length, Is.GreaterThanOrEqualTo(11));
            Assert.That(classroomDoors.Length, Is.EqualTo(primaryLeaves.Length * 2));
            foreach (var door in primaryLeaves)
            {
                var other = (ClassroomHidingDoor)Get(door, "_otherLeaf");
                Vector3 insideRight = Vector3.Cross(Vector3.up, -door.Inward);
                Assert.That(Vector3.Dot(door.Center - other.Center, insideRight), Is.GreaterThan(0f));
                Assert.That(Vector3.Dot(door.TowardFreeEdge, insideRight), Is.LessThan(0f));
                Assert.That(Vector3.Dot(other.TowardFreeEdge, insideRight), Is.GreaterThan(0f));
            }
            _previousVolume = AudioListener.volume;
            _muted = true;
            AudioListener.volume = 0;
            AudioListener.pause = false;
            Time.timeScale = 1;
            bootstrapper.GetType().GetMethod("EnterGameplay", Private).Invoke(bootstrapper, new object[] { false });
            Set(shift, "_phase", ShiftPhase.PREPARING);
            shift.TryStartShift();
            Object.FindAnyObjectByType<AbnormalEventDirector>()?.SetGameplayPaused(true);
            PrepareRunForHunt();
            Set(chase, "_nightRevealSeen", true);
            if (_run != null) _run.theThingIntroductionComplete = true;

            var agent = (NavMeshAgent)Get(chase, "agent");
            var music = (AudioSource)Get(chase, "chaseMusicSource");
            var lights = (LightSwitchInteract[])Get(chase, "requiredLights");
            var elevator = (ElevatorTeleporter)Get(chase, "huntElevator");
            Assert.That(elevator, Is.Not.Null);
            VerifyElevatorRoundTrip(elevator, player);
            Assert.That(lights, Is.Not.Null);
            Assert.That(lights.Length, Is.EqualTo(7));
            Assert.That(lights.All(light => light != null), Is.True, "Every required light switch is wired.");
            Assert.That(lights[0].LightsOn, Is.False, "The switched classroom starts dark.");
            var floorLighting = (List<LightSwitchInteract>)Get(chase, "_floorLightSwitches");
            foreach (var light in floorLighting) light.SetLights(true);
            foreach (var light in lights)
            {
                Assert.That(light.GetComponentsInChildren<MeshRenderer>().Any(renderer =>
                    renderer.sharedMaterial != null && renderer.sharedMaterial.name == "LightSwitchButtonVisibility"),
                    Is.True, "The switch button has a visible emission material.");
                light.SetLights(true);
            }
            var mission = (MissionSystem)Get(chase, "mission");
            Assert.That(mission.AcceptMission(), Is.True);
            var lightsObjective = mission.ObjectiveStates.Single(item =>
                item.Defintion.ObjectiveId == ObjectiveId.TurnOffLights);
            Vector3 classroomFloor=Vector3.zero;bool foundWorkFloor=false;
            foreach(var doorway in primaryLeaves.OrderByDescending(d=>Vector3.Distance(d.Center,agent.transform.position)))
            {
                if(!NavMesh.SamplePosition(doorway.Center-doorway.Inward*1.5f,out var workSample,3f,agent.areaMask))continue;
                classroomFloor=workSample.position;foundWorkFloor=true;break;
            }
            Assert.That(foundWorkFloor,Is.True,"The fixture needs a point on the current work-floor navigation mesh.");
            Place(player, classroomFloor);
            shift.DevSeekToHour(22.9f);
            yield return null;
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Idle));
            Assert.That(lights.All(light => light.LightsOn), Is.True);
            Assert.That(lightsObjective.CurrentProgress, Is.Zero);
            var switchSurface=lights[0].GetComponentInChildren<Collider>();
            Vector3 switchPoint=switchSurface?switchSurface.bounds.center:lights[0].transform.position;
            Vector3 approach=Vector3.ProjectOnPlane(player.transform.position-switchPoint,Vector3.up).normalized;
            if(approach.sqrMagnitude<.01f)approach=lights[0].transform.forward;
            Vector3 stand=switchPoint+approach*.65f;
            if(Physics.Raycast(stand+Vector3.up*2f,Vector3.down,out var support,5f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))stand.y=support.point.y;
            Place(player,stand);yield return null;
            player.GetComponent<PlayerLook>().PlayerCamera.rotation=Quaternion.LookRotation(switchPoint-player.GetComponent<PlayerLook>().PlayerCamera.position);
            lights[0].Interact(player.gameObject);
            yield return null;
            Assert.That(lightsObjective.CurrentProgress, Is.EqualTo(1f));

            Vector3 lowerCabinCenter = elevator.DestinationElevator.GetComponent<BoxCollider>().bounds.center;
            Place(player, lowerCabinCenter - Vector3.up);
            shift.DevSeekToHour(23f);
            yield return null;
            Assert.That(chase.HasBlackoutThisShift, Is.False, "The breaker must wait while the player is downstairs.");
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Idle));
            Assert.That(agent.gameObject.activeSelf, Is.False);
            Assert.That(lights.Skip(1).All(light => light.LightsOn), Is.True);
            Assert.That(lights.All(light => !(bool)Get(light, "_canCheckPower")), Is.True);
            Assert.That(chase.TryBeginFromCloud(), Is.False, "A remote start must also require the player to be in X10.");

            Place(player, classroomFloor);
            yield return null;
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Patrolling));
            Assert.That(lights.All(light => !light.LightsOn), Is.True);
            Assert.That((bool)Get(lights[0], "_canCheckPower"), Is.True);
            Assert.That(lightsObjective.CurrentProgress, Is.EqualTo(1f), "The breaker does not move the switches.");
            lights[1].Interact(player.gameObject);
            Assert.That(lights.All(light => !(bool)Get(light, "_canCheckPower")), Is.True,
                "Checking one switch completes the objective for the floor.");
            Assert.That(lights[1].SwitchOn, Is.True, "Checking the switch leaves its position alone.");
            foreach (var light in lights.Skip(1))
                light.Interact(player.gameObject);
            yield return null;
            Assert.That(lightsObjective.CurrentProgress, Is.EqualTo(lights.Length));
            lights[0].SetLights(true);
            yield return null;
            Assert.That(lights.All(light => !light.LightsOn), Is.True,
                "A player interaction and an external command both respect the breaker.");
            Assert.That(lightsObjective.CurrentProgress, Is.EqualTo(lights.Length - 1));
            Assert.That((float)Get(chase, "sightDistance"), Is.EqualTo(40f));
            Assert.That(agent.isOnNavMesh, Is.True);
            Assert.That(agent.GetComponentsInChildren<Light>().Any(light => light.color.r > 0.9f && light.color.g < 0.1f),
                Is.True, "The Thing carries a red light through the hallways.");
            Assert.That(Vector3.Distance(agent.transform.position, new Vector3(-588.3f, 2.74f, 23f)), Is.LessThan(0.3f));
            var animator = (Animator)Get(chase, "_chaserAnimator");
            Assert.That(animator.runtimeAnimatorController.name, Is.EqualTo("The Thing"));
            for (int i = 0; i < 60 && !agent.hasPath; i++) yield return null;
            Assert.That(agent.hasPath, Is.True, "The Thing can choose a route while the player is hidden.");
            Assert.That(Vector3.Distance(agent.destination, new Vector3(-588.3f, 2.74f, 23f)), Is.GreaterThanOrEqualTo(16f));

            var crossMap = new NavMeshPath();
            Assert.That(agent.CalculatePath(new Vector3(-506f, 2.74f, -79f), crossMap) &&
                crossMap.status == NavMeshPathStatus.PathComplete, Is.True,
                "The elevator hallway remains connected to the other side of X10 at the larger height.");
            Assert.That(agent.Warp(new Vector3(-506f, 2.74f, -79f)), Is.True);
            agent.ResetPath();
            agent.transform.rotation = Quaternion.identity;
            Assert.That(chase.HunterProximity, Is.Zero);
            Set(chase, "_heartbeatProximity", 0f);
            Assert.That(chase.HunterHeartbeatGain, Is.EqualTo(0.25f).Within(0.001f));
            Place(player, new Vector3(-506f, 2.74f, -74f));
            yield return null;
            Assert.That(chase.HunterHeartbeatGain, Is.GreaterThan(0.25f),
                "The heartbeat starts climbing as soon as The Thing is close.");
            // The climb is smoothed over a fraction of a second; jump to its end to check the ceiling.
            Set(chase, "_heartbeatProximity", 1f);
            Assert.That(chase.HunterHeartbeatGain, Is.EqualTo(2f).Within(0.001f));
            var nearbyHeartbeat = (AudioSource)Get(chase, "_nightRevealHeartbeatAudio");
            nearbyHeartbeat.Stop();
            yield return null;
            Assert.That(nearbyHeartbeat.isPlaying, Is.True, "An interrupted heartbeat resumes during the hunt.");
            Assert.That(nearbyHeartbeat.clip.length, Is.EqualTo(1f).Within(0.001f));
            Assert.That(nearbyHeartbeat.pitch, Is.EqualTo(2.05f).Within(0.05f));
            Assert.That(nearbyHeartbeat.volume, Is.EqualTo((float)Get(chase, "nightRevealHeartbeatVolume")).Within(0.05f));
            Place(player, new Vector3(-506f, 2.74f, -57f));
            Set(chase, "_ignoreSightUntil", 0f);
            Set(chase, "_pathTimer", 0f);
            yield return null;
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Alerted));
            Assert.That(agent.isStopped, Is.True, "The Thing screams before moving.");
            float screamDeadline = Time.realtimeSinceStartup + 3f;
            while (chase.Phase == SmillyChaseEncounter.ChasePhase.Alerted && Time.realtimeSinceStartup < screamDeadline)
                yield return null;
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Chasing));
            Assert.That(chase.HunterProximity, Is.GreaterThan(0f));
            var heartbeat = (AudioSource)Get(chase, "_nightRevealHeartbeatAudio");
            Assert.That(heartbeat.spatialBlend, Is.Zero);
            Assert.That(heartbeat.pitch, Is.EqualTo(chase.HunterHeartbeatPitch).Within(0.05f));
            Assert.That(heartbeat.volume, Is.EqualTo((float)Get(chase, "nightRevealHeartbeatVolume") *
                chase.HunterHeartbeatGain * 0.5f).Within(0.05f));
            Assert.That(music.isPlaying, Is.True);
            Assert.That(agent.hasPath, Is.True, "The Thing can chase a distant player in X10.");
            float initialDistance = Vector3.Distance(agent.transform.position, player.transform.position);
            float chaseDeadline = Time.realtimeSinceStartup + 3f;
            while (Vector3.Distance(agent.transform.position, player.transform.position) > initialDistance - 0.5f &&
                   Time.realtimeSinceStartup < chaseDeadline)
                yield return null;
            Assert.That(Vector3.Distance(agent.transform.position, player.transform.position), Is.LessThanOrEqualTo(initialDistance - 0.5f));
            Place(player, classroomFloor);
            yield return null;
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Patrolling));
            Assert.That(agent.isStopped, Is.False);
            Assert.That(music.isPlaying, Is.True, "Entering cover starts a fade.");
            float fullChaseVolume = (float)Get(chase, "chaseMusicVolume");
            yield return null;
            Assert.That(music.volume, Is.LessThan(fullChaseVolume));
            float fadeDeadline = Time.time + (float)Get(chase, "chaseMusicFadeSeconds") + 1f;
            while (music.isPlaying && Time.time < fadeDeadline) yield return null;
            Assert.That(music.isPlaying, Is.False, "The music stops at the end of the fade.");

            Vector3 cabinFloor = elevator.GetComponent<Collider>().bounds.center;
            cabinFloor.y = 2.83f;
            Place(player, cabinFloor);
            elevator.RefreshOccupantsAfterRestore();
            chase.GetType().GetMethod("BeginPursuit", Private).Invoke(chase, null);
            yield return null;
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Patrolling));
            ElevatorButtonInteract button = null;
            foreach (var candidate in Object.FindObjectsByType<ElevatorButtonInteract>(FindObjectsSortMode.None))
                if (candidate.ControlledElevator == elevator) { button = candidate; break; }
            Assert.That(button, Is.Not.Null);
            Set(button, "rideSeconds", 0f);

            var nightAmbience = (AudioSource)Get(chase, "_nightRevealAudio");
            Assert.That(nightAmbience.isPlaying, Is.True);
            button.Interact(player.gameObject);
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Patrolling));
            Assert.That(nightAmbience.isPlaying, Is.True, "The sound continues while the elevator doors close.");
            float arrivalDeadline = Time.realtimeSinceStartup + 12f;
            while (elevator.DoorController.IsRideReserved && Time.realtimeSinceStartup < arrivalDeadline)
                yield return null;
            Assert.That(elevator.DoorController.IsRideReserved, Is.False);
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Escaped));
            Assert.That(agent.gameObject.activeSelf, Is.False);
            Assert.That(music.isPlaying, Is.False);
            Assert.That(nightAmbience.isPlaying, Is.False);
            Assert.That(heartbeat.isPlaying, Is.False);
        }

        private void PrepareRunForHunt()
        {
            Object.FindAnyObjectByType<NightShiftJanitor.Gameplay.CampusArrivalCutscene>()?.Abort();
            _run = PlayerDataManager.Instance?.Data?.run;
            if (_run == null) return;
            _previousDay = _run.currentDay;
            _previousEscapeDay = _run.theThingEscapedDay;
            _previousBlackoutDay = _run.theThingBlackoutDay;
            _previousLightCheckedDay = _run.theThingLightCheckedDay;
            _previousIntroductionComplete = _run.theThingIntroductionComplete;
            _run.currentDay = 1;
            _run.theThingEscapedDay = 0;
            _run.theThingBlackoutDay = 0;
            _run.theThingLightCheckedDay = 0;
            _run.theThingIntroductionComplete = false;
        }

        private static void VerifyElevatorRoundTrip(ElevatorTeleporter upper, PlayerController player)
        {
            var lower = upper.DestinationElevator;
            Assert.That(lower, Is.Not.Null);
            Assert.That(lower.DestinationElevator, Is.SameAs(upper));
            Transform upperAnchor = (Transform)Get(upper, "cabinAnchor");
            Transform lowerAnchor = (Transform)Get(lower, "cabinAnchor");
            Vector3 lowerCenter = lower.GetComponent<BoxCollider>().bounds.center;
            Quaternion relativeRotation = Quaternion.Inverse(lowerAnchor.rotation);
            var cargo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                cargo.transform.localScale = Vector3.one * 0.2f;
                var body = cargo.AddComponent<Rigidbody>();
                body.isKinematic = true;
                Place(player, lowerCenter - Vector3.up);
                body.position = lowerCenter + Vector3.right * 0.65f;
                body.rotation = Quaternion.Euler(0f, 37f, 0f);
                Vector3 playerStart = player.transform.position;
                Vector3 cargoStart = body.position;
                Quaternion cargoRotation = body.rotation;
                Vector3 playerOffset = relativeRotation * (playerStart - lowerAnchor.position);
                Vector3 cargoOffset = relativeRotation * (cargoStart - lowerAnchor.position);

                Assert.That(lower.TryTravel(), Is.True);
                Assert.That(upper.IsInsideCabin(player.GetComponent<CharacterController>().bounds.center), Is.True);
                Assert.That(upper.IsInsideCabin(body.position), Is.True);
                var expectedRelative=upperAnchor.rotation*(cargoOffset-playerOffset);
                Assert.That(Vector3.Distance(body.position-player.transform.position,expectedRelative),Is.LessThan(.01f),"Cabin fitting must move passengers together.");
                Set(upper, "blockedUntil", 0f);
                Set(lower, "blockedUntil", 0f);

                Assert.That(upper.TryTravel(), Is.True);
                Assert.That(lower.IsInsideCabin(player.GetComponent<CharacterController>().bounds.center),Is.True);
                Assert.That(lower.IsInsideCabin(body.position),Is.True);
                Assert.That(Vector3.Distance(body.position-player.transform.position,cargoStart-playerStart),Is.LessThan(.01f));
                Assert.That(Quaternion.Angle(body.rotation, cargoRotation), Is.LessThan(0.01f));
            }
            finally
            {
                Set(upper, "blockedUntil", 0f);
                Set(lower, "blockedUntil", 0f);
                Object.Destroy(cargo);
            }
        }

        private static void Place(PlayerController player, Vector3 floor)
        {
            var body = player.GetComponent<CharacterController>();
            body.enabled = false;
            player.transform.position = floor + Vector3.up * (body.height * 0.5f - body.center.y + 0.04f);
            body.enabled = true;
            player.GetComponent<PlayerMovement>().RestoreVelocity(Vector3.zero);
            Physics.SyncTransforms();
        }

        private static bool DoorFlag(ClassroomHidingDoor door, string flag) =>
            (bool)typeof(ClassroomHidingDoor).GetProperty(flag, Private).GetValue(door);

        private static object Get(object target, string field)
        {
            var info = target.GetType().GetField(field, Private);
            Assert.That(info, Is.Not.Null, $"Missing test field {field}");
            return info.GetValue(target);
        }
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, Private).SetValue(target, value);
    }
}
