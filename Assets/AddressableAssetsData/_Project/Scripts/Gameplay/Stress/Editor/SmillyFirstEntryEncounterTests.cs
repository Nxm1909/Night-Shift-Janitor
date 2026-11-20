using System.Collections;
using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class SmillyFirstEntryEncounterTests
    {
        private GameObject _root;
        private GameObject _character;
        private LightSwitchInteract _switch;
        private SmillyFirstEntryEncounter _encounter;
        private AudioClip _clip;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Smilly test");
            _root.SetActive(false);
            _character = new GameObject("Character");
            _character.transform.SetParent(_root.transform);
            GameObject switchObject = new GameObject("Switch");
            switchObject.transform.SetParent(_root.transform);
            Light light = switchObject.AddComponent<Light>();
            _switch = switchObject.AddComponent<LightSwitchInteract>();
            SerializedObject switchSettings = new SerializedObject(_switch);
            SerializedProperty lights = switchSettings.FindProperty("additionalLights");
            lights.arraySize = 1;
            lights.GetArrayElementAtIndex(0).objectReferenceValue = light;
            switchSettings.FindProperty("startWithLightsOn").boolValue = false;
            switchSettings.ApplyModifiedPropertiesWithoutUndo();

            _encounter = _root.AddComponent<SmillyFirstEntryEncounter>();
            _clip = AudioClip.Create("Entry test", 4410, 1, 44100, false);
            SerializedObject settings = new SerializedObject(_encounter);
            settings.FindProperty("smilly").objectReferenceValue = _character;
            settings.FindProperty("classroomSwitch").objectReferenceValue = _switch;
            settings.FindProperty("sfxSource").objectReferenceValue = _root.GetComponent<AudioSource>();
            settings.FindProperty("entrySfx").objectReferenceValue = _clip;
            settings.ApplyModifiedPropertiesWithoutUndo();
            _root.GetComponent<AudioSource>().mute = true;
            _root.SetActive(true);
            Invoke(_switch, "Awake");
            Invoke(_encounter, "Awake");
            // Subscribe exactly once whether Unity invoked OnEnable in this test environment or not.
            Invoke(_encounter, "OnDisable");
            Invoke(_encounter, "OnEnable");
        }

        [TearDown]
        public void TearDown()
        {
            Invoke(_encounter, "OnDisable");
            Object.DestroyImmediate(_root);
            Object.DestroyImmediate(_clip);
        }

        [Test]
        public void DarkFirstVisitShowsOnceAndTurningOnLightsEndsIt()
        {
            Assert.That(_character.activeSelf, Is.False);
            Assert.That(_encounter.TryEnterClassroom(), Is.True);
            Assert.That(_character.activeSelf, Is.True);
            Assert.That(_encounter.TryEnterClassroom(), Is.False);
            _switch.SetLights(true);
            Assert.That(_character.activeSelf, Is.False);
            Assert.That(_encounter.IsVisible, Is.False);
            _switch.SetLights(false);
            Assert.That(_encounter.TryEnterClassroom(), Is.False);
        }

        [Test]
        public void FirstVisitWithLightsOnStillShowsTheIntroduction()
        {
            _switch.SetLights(true);
            Assert.That(_encounter.TryEnterClassroom(), Is.True);
            Assert.That(_switch.LightsOn, Is.False);
            Assert.That(_encounter.HasEntered, Is.True);
            Assert.That(_character.activeSelf, Is.True);
            _switch.SetLights(true);
            Assert.That(_encounter.TryEnterClassroom(), Is.False);
            Assert.That(_character.activeSelf, Is.False);
        }

        [Test]
        public void SavedEncounterRestoresVisibilityAndDoesNotBecomeEligibleAgain()
        {
            _encounter.TryEnterClassroom();
            SmillyEncounterSaveData active = JsonUtility.FromJson<SmillyEncounterSaveData>(
                JsonUtility.ToJson(_encounter.CaptureSaveData()));
            _encounter.ResetEncounter();
            Assert.That(_encounter.RestoreSaveData(active), Is.True);
            Assert.That(_character.activeSelf, Is.True);
            Assert.That(_encounter.TryEnterClassroom(), Is.False);
            _switch.SetLights(true);
            SmillyEncounterSaveData completed = _encounter.CaptureSaveData();
            _encounter.ResetEncounter();
            _switch.SetLights(false);
            Assert.That(_encounter.RestoreSaveData(completed), Is.True);
            Assert.That(_character.activeSelf, Is.False);
            Assert.That(_encounter.TryEnterClassroom(), Is.False);
        }

        [Test]
        public void NonPlayerColliderCannotConsumeTheFirstVisit()
        {
            Invoke(_encounter, "OnTriggerEnter", _root.GetComponent<BoxCollider>());
            Assert.That(_encounter.HasEntered, Is.False);
            Assert.That(_character.activeSelf, Is.False);
        }

        private static void Invoke(object target, string name, params object[] arguments) =>
            target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, arguments);
    }

    public sealed class SmillyClassroomSceneTests
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        [UnityTearDown]
        public IEnumerator LeavePlayMode()
        {
            Time.captureFramerate = 0;
            if (Application.isPlaying) yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator NorthBIntroductionAndLightScareSupportBothEscapesAndAHit()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
            yield return new EnterPlayMode();
            yield return null;
            var localization = GameLocalization.InitializeAsync();
            while (!localization.IsCompleted) yield return null;
            Assert.That(localization.IsCompletedSuccessfully, Is.True);

            var bootstrapper = Object.FindAnyObjectByType<DayBootstrapper>();
            var shift = Object.FindAnyObjectByType<ShiftTimeManager>();
            var encounter = Object.FindAnyObjectByType<SmillyFirstEntryEncounter>();
            var marce = Object.FindAnyObjectByType<MarceClassroomEncounter>();
            Assert.That(encounter, Is.Not.Null);
            Assert.That(marce, Is.Not.Null);
            bootstrapper.GetType().GetMethod("EnterGameplay", Private).Invoke(bootstrapper, new object[] { false });
            Time.timeScale = 1f;
            Time.captureFramerate = 30;
            Set(shift, "_phase", ShiftPhase.PREPARING);
            shift.TryStartShift();
            Object.FindAnyObjectByType<AbnormalEventDirector>().SetGameplayPaused(true);
            Object.FindAnyObjectByType<ShiftStressProgression>().enabled = false;
            marce.enabled = false;

            var run = PlayerDataManager.Instance.Data.run;
            run.currentDay = 1;
            run.smillyClassroomVisited = true; // A legacy save could mark an unseen visit as consumed.
            run.smillyClassroomIntroductionSeen = false;
            encounter.ResetEncounter();
            Assert.That(encounter.transform.parent, Is.EqualTo(marce.transform.parent));
            var room = encounter.GetComponent<BoxCollider>().bounds;
            var marceRoom = Get<BoxCollider>(marce, "classroomZone").bounds;
            Assert.That(Vector3.Distance(room.center, marceRoom.center), Is.LessThan(0.001f));

            var player = Get<PlayerController>(encounter, "classroomPlayer");
            var roomSwitch = Get<LightSwitchInteract>(encounter, "classroomSwitch");
            var stress = Get<StressSystem>(encounter, "classroomStress");
            var model = Get<GameObject>(encounter, "smilly");
            var blur = Get<SleepyBlurController>(encounter, "scareBlur");
            var feet = new Vector3(room.center.x, room.min.y + 0.02f, room.center.z);
            var outside = feet + Vector3.right * (room.extents.x + 1f);
            Place(player, outside);
            roomSwitch.SetLights(true);
            yield return null;
            Assert.That(encounter.HasEntered, Is.False);

            Place(player, feet);
            yield return null;
            Assert.That(encounter.IsVisible, Is.True);
            Assert.That(model.activeInHierarchy, Is.True);
            Assert.That(Get<Light>(encounter, "_smillyLight"), Is.Null);
            Assert.That(Get<Transform>(encounter, "_smillyHead"), Is.Not.Null);
            Assert.That(room.Contains(model.transform.position), Is.True);
            Assert.That(model.transform.position.y, Is.EqualTo(room.min.y).Within(0.1f));
            Assert.That(model.transform.position.x, Is.GreaterThan(room.center.x));
            Vector3 towardsPlayer = Vector3.ProjectOnPlane(player.transform.position - model.transform.position, Vector3.up);
            Assert.That(Vector3.Dot(model.transform.forward, towardsPlayer.normalized), Is.GreaterThan(0.98f));
            Assert.That(roomSwitch.LightsOn, Is.False);
            Assert.That(run.smillyClassroomIntroductionSeen, Is.True);
            roomSwitch.Interact(player.gameObject);
            Assert.That(encounter.IsVisible, Is.False);
            for (int i = 0; i < 150 && Get<PlayerDialogueUI>(encounter, "_dialogue").IsPlaying; i++) yield return null;

            Assert.That(room.Contains(player.GetComponent<CharacterController>().bounds.center), Is.True,
                $"Player must still be in the classroom at {player.transform.position}.");
            Assert.That(roomSwitch.LightsOn, Is.True);
            stress.SetStress(30);
            Assert.That(encounter.HasEntered, Is.True);
            Assert.That(encounter.IsVisible, Is.False);
            Assert.That(bootstrapper.IsGameplayActive && !bootstrapper.IsGameplayPaused, Is.True);
            Assert.That(shift.CurrentPhase, Is.EqualTo(ShiftPhase.IN_PROGRESS));
            Assert.That(player.HasScriptedControls, Is.False);
            var hunt = Get<SmillyChaseEncounter>(encounter, "hunt");
            Assert.That(hunt.IsActive, Is.False, $"Unexpected hunt phase {hunt.Phase}.");
            var effects = Get<StressEffectsController>(encounter, "stressEffects");
            Assert.That(effects.IsFaintSequenceStarted || effects.IsGameOverVisible, Is.False);
            Set(encounter, "_untilNextScare", 0f);
            int fallingEdges = 0;
            bool wasLit = roomSwitch.LightsOn;
            for (int i = 0; i < 45 && !encounter.ShowLightWarning; i++)
            {
                yield return null;
                if (wasLit && !roomSwitch.LightsOn) fallingEdges++;
                wasLit = roomSwitch.LightsOn;
            }
            Assert.That(fallingEdges, Is.EqualTo(3), "Two flickers followed by the sustained blackout.");
            Assert.That(encounter.ShowLightWarning, Is.True);
            yield return null;
            var hud = Object.FindAnyObjectByType<SmillyChaseUI>(FindObjectsInactive.Include);
            var message = Get<TMPro.TextMeshProUGUI>(hud, "_classroomWarning");
            Assert.That(message.gameObject.activeInHierarchy, Is.True);
            Assert.That(message.color.r, Is.GreaterThan(message.color.g));
            Assert.That(roomSwitch.SwitchOn, Is.True, "The local flicker does not change the saved switch setting.");
            roomSwitch.Interact(player.gameObject);
            yield return null;
            yield return null;
            Assert.That(encounter.IsLightScareActive, Is.False);
            Assert.That(roomSwitch.LightsOn, Is.True);
            Assert.That(stress.CurrentStress, Is.EqualTo(30));

            Assert.That(Get<float>(encounter, "warningSeconds"), Is.GreaterThan(0f));
            Set(encounter, "warningSeconds", 1f);
            Set(encounter, "_untilNextScare", 0f);
            for (int i = 0; i < 45 && !encounter.ShowLightWarning; i++) yield return null;
            Assert.That(encounter.ShowLightWarning, Is.True);
            Place(player, outside);
            yield return null;
            yield return null;
            Assert.That(encounter.ShowLightWarning, Is.False);
            Assert.That(roomSwitch.LightsOn, Is.False);
            for (int i = 0; i < 60 && !roomSwitch.LightsOn; i++) yield return null;
            Assert.That(roomSwitch.LightsOn, Is.True);
            Assert.That(stress.CurrentStress, Is.EqualTo(30));

            Place(player, feet);
            Set(encounter, "_untilNextScare", 0f);
            for (int i = 0; i < 100 && !model.activeInHierarchy; i++) yield return null;
            Assert.That(model.activeInHierarchy, Is.True, "Smilly appears immediately in front of the camera.");
            Assert.That(player.HasScriptedControls, Is.True);
            var camera = Get<Camera>(encounter, "classroomCamera");
            var head = Get<Transform>(encounter, "_smillyHead");
            Vector3 faceInView = camera.WorldToViewportPoint(head.position);
            Assert.That(faceInView.x, Is.EqualTo(0.5f).Within(0.01f));
            Assert.That(faceInView.y, Is.EqualTo(0.5f).Within(0.01f));
            Assert.That(faceInView.z, Is.GreaterThan(camera.nearClipPlane));
            var scareSound = Get<AudioSource>(encounter, "sfxSource");
            var scareClip = Get<AudioClip>(encounter, "jumpscareSfx");
            float deadline = Time.realtimeSinceStartup + scareClip.length + 3f;
            while (model.activeInHierarchy && Time.realtimeSinceStartup < deadline)
            {
                Assert.That(stress.CurrentStress, Is.EqualTo(30));
                yield return null;
            }
            Assert.That(model.activeInHierarchy, Is.False, $"Scare should end with the lights on. Stress: {stress.CurrentStress}");
            Assert.That(scareSound.isPlaying, Is.False);
            Assert.That(roomSwitch.LightsOn, Is.True);
            Assert.That(stress.CurrentStress, Is.EqualTo(55));
            Assert.That(blur.CurrentStrength, Is.EqualTo(1f));
            Assert.That(player.HasScriptedControls, Is.True);
            for (int i = 0; i < 120 && player.HasScriptedControls; i++) yield return null;
            Assert.That(blur.CurrentStrength, Is.Zero);
            Assert.That(player.HasScriptedControls, Is.False);

            // The night scare can occur in a different classroom and keeps the blackout in force.
            run.theThingIntroductionComplete = true;
            run.theThingEscapedDay = 0;
            run.theThingBlackoutDay = 0;
            Set(hunt, "_ignoreSightUntil", float.PositiveInfinity);
            Vector3 otherClassroom = new(-559.9f, room.min.y + 0.02f, -253.54f);
            Place(player, otherClassroom);
            shift.DevSeekToHour(23.01f);
            yield return null;
            var otherShelter = Get<Bounds?>(encounter, "_huntRoom");
            Assert.That(otherShelter.HasValue, Is.True);
            Assert.That(otherShelter.Value.Contains(room.center), Is.False);
            Assert.That(Get<float>(encounter, "huntHideSeconds"), Is.EqualTo(20f));
            Set(encounter, "_huntRoomTime", 19f);
            yield return null;
            Assert.That(encounter.IsLightScareActive, Is.False);
            Place(player, new Vector3(-605f, room.min.y + 0.02f, -230f));
            yield return null;
            Assert.That(Get<float>(encounter, "_huntRoomTime"), Is.Zero);
            Place(player, otherClassroom);
            yield return null;
            ClassroomHidingDoor hidingDoor = null;
            foreach (var door in Get<ClassroomHidingDoor[]>(hunt, "_classroomDoors"))
            {
                if (!otherShelter.Value.Contains(door.Center + door.Inward)) continue;
                hidingDoor = door;
                break;
            }
            Assert.That(hidingDoor, Is.Not.Null);
            typeof(SmillyChaseEncounter).GetMethod("HoldHidingSpot", Private).Invoke(hunt, new object[] { hidingDoor, false });
            Assert.That(player.HasScriptedControls, Is.True, "The player starts in The Thing's hiding stance.");
            Set(encounter, "_huntRoomTime", 19f);
            typeof(SmillyChaseEncounter).GetMethod("StepBackFromDoor", Private).Invoke(hunt, null);
            Place(player, otherClassroom + Vector3.back * 4.5f);
            yield return null;
            Assert.That(player.HasScriptedControls, Is.False);
            Assert.That(Get<float>(encounter, "_huntRoomTime"), Is.GreaterThan(19f), "Stepping back keeps the same room timer.");
            Set(encounter, "_huntRoomTime", 19.95f);
            deadline = Time.realtimeSinceStartup + scareClip.length + 3f;
            while (stress.CurrentStress == 55 && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(stress.CurrentStress, Is.EqualTo(80));
            Assert.That(roomSwitch.LightsOn, Is.False, "Smilly cannot restore the hunt's power cut.");
            for (int i = 0; i < 120 && encounter.IsLightScareActive; i++) yield return null;
            Assert.That(encounter.IsLightScareActive, Is.False);
            Assert.That(Get<bool>(encounter, "_huntRoomScared"), Is.True);
        }

        private static void Place(PlayerController player, Vector3 feet)
        {
            var body = player.GetComponent<CharacterController>();
            body.enabled = false;
            player.transform.position = feet + Vector3.up * (body.height * 0.5f - body.center.y + 0.04f);
            body.enabled = true;
            player.GetComponent<PlayerMovement>().RestoreVelocity(Vector3.zero);
            Physics.SyncTransforms();
        }

        private static T Get<T>(object target, string field) =>
            (T)target.GetType().GetField(field, Private).GetValue(target);

        private static void Set(object target, string field, object value) =>
            target.GetType().GetField(field, Private).SetValue(target, value);
    }
}
