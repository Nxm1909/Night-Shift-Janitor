using System.Collections;
using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class SmillyChaseSceneTests
    {
        private float _previousVolume;
        private bool _muted;
        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (_muted) AudioListener.volume = _previousVolume;
            if (Application.isPlaying) yield return new ExitPlayMode();
        }
        [UnityTest]
        public IEnumerator ExitWithHighStressRunsIntroductionFlashChaseAndElevatorEscape()
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity");
            yield return new EnterPlayMode();
            if (SceneManager.GetActiveScene().path != "Assets/Scenes/SampleScene.unity")
            {
                SceneManager.LoadScene("Assets/Scenes/SampleScene.unity");
                yield return null;
            }
            yield return null;
            for (int i = 0; i < 30 && Object.FindAnyObjectByType<SmillyChaseEncounter>() == null; i++) yield return null;
            var chase = Object.FindAnyObjectByType<SmillyChaseEncounter>();
            var player = Object.FindAnyObjectByType<PlayerController>();
            var stress = Object.FindAnyObjectByType<StressSystem>();
            var mission = Object.FindAnyObjectByType<MissionSystem>();
            var shift = Object.FindAnyObjectByType<ShiftTimeManager>();
            var bootstrapper = Object.FindAnyObjectByType<DayBootstrapper>();
            Assert.That(chase != null, Is.True, "Chase event must be active in the scene.");
            Assert.That(player, Is.Not.Null, "Player must be loaded.");
            Assert.That(stress, Is.Not.Null, "Stress system must be loaded.");
            Assert.That(mission, Is.Not.Null, "Mission system must be loaded.");
            Assert.That(shift, Is.Not.Null, "Shift manager must be loaded.");
            Assert.That(bootstrapper, Is.Not.Null, "Day bootstrapper must be loaded.");
            Assert.That(chase.enabled, Is.True);
            float previousVolume = AudioListener.volume;
            _previousVolume = previousVolume;
            _muted = true;
            AudioListener.volume = 0;
            AudioListener.pause = false;
            Set(bootstrapper, "_gameplayActive", true);
            Set(shift, "_phase", ShiftPhase.IN_PROGRESS);
            Time.timeScale = 1;
            Object.FindAnyObjectByType<AbnormalEventDirector>()?.SetGameplayPaused(true);
            mission.AcceptMission();
            foreach (var objective in mission.ObjectiveStates)
                if (objective.IsActive && objective.Defintion.ObjectiveId != ObjectiveId.TurnOffLights)
                    MissionEvents.ReportProgress(objective.Defintion.ObjectiveId, objective.Defintion.TargetAmount);
            var lights = (LightSwitchInteract[])Get(chase, "requiredLights");
            foreach (var light in lights) light.SetLights(true);
            AudioClip shortScream = AudioClip.Create("Chase test introduction", 8820, 1, 44100, false);
            Set(chase, "scream", shortScream);
            var zone = (BoxCollider)Get(chase, "classroomZone");
            Vector3 inside = zone.bounds.center; inside.y = zone.bounds.min.y + 0.12f;
            Vector3 outside = inside; outside.z = zone.bounds.max.z + 1.1f;
            player.enabled = true;
            stress.SetStress(80);
            Place(player, inside); yield return null;
            Place(player, outside); yield return null;
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Idle), "80% is below the strict above-80% trigger.");
            Place(player, inside); yield return null;
            stress.SetStress(81);
            Place(player, outside); yield return null;
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Introduction));
            Assert.That(player.enabled, Is.False);
            Assert.That(((Camera)Get(chase, "introductionCamera")).enabled, Is.True);
            Assert.That(((Camera)Get(chase, "playerCamera")).enabled, Is.False);
            yield return null;
            var view = (Camera)Get(chase, "introductionCamera");
            var bounds = (Bounds)chase.GetType().GetMethod("ChaserBounds", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(chase, null);
            Vector3 screenCenter = view.WorldToViewportPoint(bounds.center);
            Assert.That(screenCenter.z, Is.GreaterThan(0));
            Assert.That(screenCenter.x, Is.EqualTo(0.5f).Within(0.01f));
            Assert.That(screenCenter.y, Is.EqualTo(0.5f).Within(0.01f));
            Assert.That(stress.SetStress(99), Is.False);
            bool sawBlack = false;
            for (int i = 0; i < 120 && chase.Phase != SmillyChaseEncounter.ChasePhase.Chasing; i++)
            {
                sawBlack |= chase.ShowBlackFlash;
                yield return null;
            }
            Assert.That(sawBlack, Is.True);
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Chasing));
            Assert.That(player.enabled, Is.True);
            Assert.That(((Camera)Get(chase, "playerCamera")).enabled, Is.True);
            Assert.That(stress.CurrentStress, Is.EqualTo(81));
            Assert.That(chase.ShowChaseBanner, Is.True);
            var music = (AudioSource)Get(chase, "chaseMusicSource");
            Assert.That(music.clip, Is.EqualTo(Get(chase, "chaseMusic")));
            Assert.That(music.loop, Is.True);
            var down = System.Array.Find(Object.FindObjectsByType<ElevatorTeleporter>(FindObjectsSortMode.None),
                elevator => (SmillyChaseEncounter)Get(elevator, "chaseGate") == chase);
            Assert.That(down, Is.Not.Null);
            var cabin = down.GetComponent<Collider>();
            Vector3 cabinPosition = cabin.bounds.center;
            cabinPosition.y = inside.y;
            Place(player, cabinPosition);
            down.RefreshOccupantsAfterRestore();
            Assert.That(down.TryTravel(), Is.False);
            Assert.That(chase.ShowElevatorWarning, Is.True);
            foreach (var light in lights) light.SetLights(false);
            Assert.That(down.TryTravel(), Is.True);
            Assert.That(chase.Phase, Is.EqualTo(SmillyChaseEncounter.ChasePhase.Escaped));
            Assert.That(stress.AreIncreasesLocked, Is.False);
            Assert.That(music.isPlaying, Is.False);
            Object.Destroy(shortScream);
            AudioListener.volume = previousVolume;
            yield return new ExitPlayMode();
        }
        private static void Place(PlayerController player, Vector3 position)
        {
            var body = player.GetComponent<CharacterController>();
            body.enabled = false;
            player.transform.position = position;
            body.enabled = true;
            player.GetComponent<PlayerMovement>().RestoreVelocity(Vector3.zero);
            Physics.SyncTransforms();
        }
        private static object Get(object target, string field) => target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(target);
        private static void Set(object target, string field, object value) => target.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);
    }
}
