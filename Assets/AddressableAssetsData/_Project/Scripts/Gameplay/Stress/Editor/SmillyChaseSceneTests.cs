using System.Collections;
using System.Linq;
using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class SmillyChaseSceneTests
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        private float _previousVolume;
        private bool _muted;
        private RunSaveData _run;
        private int _previousEscapeDay;
        private int _previousBlackoutDay;
        private int _previousLightCheckedDay;

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (_run != null)
            {
                _run.theThingEscapedDay = _previousEscapeDay;
                _run.theThingBlackoutDay = _previousBlackoutDay;
                _run.theThingLightCheckedDay = _previousLightCheckedDay;
            }
            if (_muted) AudioListener.volume = _previousVolume;
            if (Application.isPlaying) yield return new ExitPlayMode();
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
            _run = PlayerDataManager.Instance?.Data?.run;
            if (_run != null)
            {
                _previousEscapeDay = _run.theThingEscapedDay;
                _previousBlackoutDay = _run.theThingBlackoutDay;
                _previousLightCheckedDay = _run.theThingLightCheckedDay;
                _run.theThingEscapedDay = 0;
                _run.theThingBlackoutDay = 0;
                _run.theThingLightCheckedDay = 0;
            }

            Set(chase, "_nightRevealSeen", true);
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
            Vector3 classroomFloor = new(-561.9f, 2.82f, -92.28f);
            Place(player, classroomFloor);
            shift.DevSeekToHour(22.9f);
            yield return null;
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Idle));
            Assert.That(lights.All(light => light.LightsOn), Is.True);
            Assert.That(lightsObjective.CurrentProgress, Is.Zero);
            lights[0].Interact(player.gameObject);
            yield return null;
            Assert.That(lightsObjective.CurrentProgress, Is.EqualTo(2f),
                "The classroom switch controls two groups.");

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
            Assert.That(lightsObjective.CurrentProgress, Is.EqualTo(2f), "The breaker does not move the switches.");
            lights[1].Interact(player.gameObject);
            Assert.That(lights.All(light => !(bool)Get(light, "_canCheckPower")), Is.True,
                "Checking one switch completes the objective for the floor.");
            Assert.That(lights[1].SwitchOn, Is.True, "Checking the switch leaves its position alone.");
            foreach (var light in lights.Skip(1))
                light.Interact(player.gameObject);
            yield return null;
            Assert.That(lightsObjective.CurrentProgress, Is.EqualTo(7f));
            lights[0].SetLights(true);
            yield return null;
            Assert.That(lights.All(light => !light.LightsOn), Is.True,
                "A player interaction and an external command both respect the breaker.");
            Assert.That(lightsObjective.CurrentProgress, Is.EqualTo(5f));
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

            Vector3 revealLine = (Vector3)Get(chase, "nightRevealTriggerFloor");
            Vector3 revealForward = ((Vector3)Get(chase, "nightRevealTriggerDirection")).normalized;
            var isInTrigger = chase.GetType().GetMethod("IsInNightRevealTrigger", Private);
            Assert.That(isInTrigger.Invoke(chase, new object[] { revealLine - revealForward }), Is.False);
            Assert.That(isInTrigger.Invoke(chase, new object[] { revealLine + revealForward }), Is.True);

            var revealFilter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
            Assert.That(NavMesh.SamplePosition(revealLine + revealForward, out var revealStart, 2f, revealFilter), Is.True);
            var escapeArgs = new object[] { revealStart.position, null, null, null, Vector3.zero };
            var buildEscape = chase.GetType().GetMethod("TryBuildRevealEscape", Private);
            Assert.That(buildEscape.Invoke(chase, escapeArgs), Is.True, "A nearby classroom must have a complete reveal route.");
            var revealDoor = (ClassroomHidingDoor)escapeArgs[2];
            var route = (Vector3[])escapeArgs[3];
            var departure = (Vector3)escapeArgs[4];
            Assert.That(route, Is.Not.Empty);
            Assert.That(Vector3.Distance(departure, revealDoor.Center), Is.GreaterThan(7f));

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

            button.Interact(player.gameObject);
            Assert.That(elevator.DoorController.IsRideReserved, Is.False,
                "The player alone cannot escape during the blackout.");
            var cart = (PushableCart)Get(elevator, "nightEscapeCart");
            Assert.That(cart, Is.Not.Null);
            Rigidbody cartBody = cart.GetComponent<Rigidbody>();
            cartBody.position += cabinFloor - cart.Center;
            cart.transform.position = cartBody.position;
            Physics.SyncTransforms();
            Assert.That(elevator.IsInsideCabin(cart.BodyCenter), Is.True);
            Assert.That(cart.HasAllTools, Is.True);

            var slot = cart.GetComponentInChildren<CartToolSlot>();
            var tool = (GameObject)Get(slot, "storedTool");
            tool.SetActive(false);
            button.Interact(player.gameObject);
            Assert.That(elevator.DoorController.IsRideReserved, Is.False,
                "A cart with an empty tool slot cannot escape.");
            tool.SetActive(true);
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
                Assert.That(Vector3.Distance(player.transform.position, upperAnchor.position + upperAnchor.rotation * playerOffset), Is.LessThan(0.01f));
                Assert.That(Vector3.Distance(body.position, upperAnchor.position + upperAnchor.rotation * cargoOffset), Is.LessThan(0.01f));
                Set(upper, "blockedUntil", 0f);
                Set(lower, "blockedUntil", 0f);

                Assert.That(upper.TryTravel(), Is.True);
                Assert.That(Vector3.Distance(player.transform.position, playerStart), Is.LessThan(0.01f));
                Assert.That(Vector3.Distance(body.position, cargoStart), Is.LessThan(0.01f));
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

        private static object Get(object target, string field)
        {
            var info = target.GetType().GetField(field, Private);
            Assert.That(info, Is.Not.Null, $"Missing test field {field}");
            return info.GetValue(target);
        }
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, Private).SetValue(target, value);
    }
}
