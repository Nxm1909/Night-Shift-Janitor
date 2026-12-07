using System.Collections;
using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Items;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using TMPro;
using UnityEngine.UI;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class SmillyFirstEntryEncounterTests
    {
        private GameObject _root;
        private GameObject _character;
        private LightSwitchInteract _switch;
        private SmillyFirstEntryEncounter _encounter;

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
            SerializedObject settings = new SerializedObject(_encounter);
            settings.FindProperty("smilly").objectReferenceValue = _character;
            settings.FindProperty("classroomSwitch").objectReferenceValue = _switch;
            settings.FindProperty("sfxSource").objectReferenceValue = _root.GetComponent<AudioSource>();
            settings.ApplyModifiedPropertiesWithoutUndo();
            _root.GetComponent<AudioSource>().mute = true;
            _root.SetActive(true);
            Invoke(_switch, "Awake");
            Invoke(_encounter, "Awake");
        }

        [TearDown]
        public void TearDown()
        {
            Invoke(_encounter, "OnDisable");
            Object.DestroyImmediate(_root);
        }

        [Test]
        public void DarkFirstVisitIsRecordedOnceWithoutSmilly()
        {
            Assert.That(_encounter.TryEnterClassroom(), Is.True);
            Assert.That(_encounter.HasEntered, Is.True);
            Assert.That(_character.activeSelf, Is.False, "Smilly does not appear on the first visit.");
            Assert.That(_switch.LightsOn, Is.False);
            Assert.That(_encounter.TryEnterClassroom(), Is.False);
        }

        [Test]
        public void FirstVisitWithLightsOnKeepsTheLightsOn()
        {
            _switch.SetLights(true);
            Assert.That(_encounter.TryEnterClassroom(), Is.True);
            Assert.That(_switch.LightsOn, Is.True);
            Assert.That(_character.activeSelf, Is.False);
        }

        [Test]
        public void SavedVisitRestoresAndOldRevealSavesKeepSmillyHidden()
        {
            _encounter.TryEnterClassroom();
            SmillyEncounterSaveData saved = JsonUtility.FromJson<SmillyEncounterSaveData>(
                JsonUtility.ToJson(_encounter.CaptureSaveData()));
            Assert.That(saved.visible, Is.False);
            _encounter.ResetEncounter();
            Assert.That(_encounter.RestoreSaveData(saved), Is.True);
            Assert.That(_encounter.HasEntered, Is.True);
            Assert.That(_encounter.TryEnterClassroom(), Is.False);

            var legacyReveal = new SmillyEncounterSaveData
            {
                encounterId = _encounter.EncounterId, hasEntered = true, visible = true, introductionSeen = true
            };
            _encounter.ResetEncounter();
            Assert.That(_encounter.RestoreSaveData(legacyReveal), Is.True);
            Assert.That(_encounter.HasEntered, Is.True);
            Assert.That(_character.activeSelf, Is.False);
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
        public IEnumerator AllThreeScareApproachesEndOnTheFaceAndRestoreTheCamera()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            var encounter = Object.FindAnyObjectByType<SmillyFirstEntryEncounter>();
            encounter.enabled = false;
            var camera = Get<Camera>(encounter, "classroomCamera");
            var player = Get<PlayerController>(encounter, "classroomPlayer");
            var head = Get<Transform>(encounter, "_smillyHead");
            var model = Get<GameObject>(encounter, "smilly");
            float originalFov = camera.fieldOfView;
            Quaternion originalBody = player.transform.rotation;
            Quaternion originalView = camera.transform.localRotation;
            var randomState = Random.state;
            for (int variant = 0; variant < 3; variant++)
            {
                int seed = 0;
                for (; seed < 1000; seed++)
                {
                    Random.InitState(seed);
                    if (Random.Range(0, 3) == variant) break;
                }
                Random.InitState(seed);
                yield return (IEnumerator)typeof(SmillyFirstEntryEncounter)
                    .GetMethod("PlayScareApproach", Private).Invoke(encounter, null);
                Vector3 face = camera.WorldToViewportPoint(head.position);
                Assert.That(face.x, Is.EqualTo(0.5f).Within(0.03f));
                Assert.That(face.y, Is.EqualTo(0.5f).Within(0.06f));
                Assert.That(face.z, Is.InRange(camera.nearClipPlane, 1.8f));
                Assert.That(camera.fieldOfView, Is.EqualTo(48f));
                foreach (string side in new[] { ".L", ".R" })
                {
                    Transform shoulder = null, hand = null;
                    foreach (Transform bone in model.GetComponentsInChildren<Transform>(true))
                    {
                        if (bone.name == "Arm" + side) shoulder = bone;
                        if (bone.name == "Hand" + side) hand = bone;
                    }
                    Assert.That(shoulder, Is.Not.Null);
                    Assert.That(hand, Is.Not.Null);
                    float shoulderSide = Vector3.Dot(shoulder.position - head.position, camera.transform.right);
                    float handSide = Vector3.Dot(hand.position - head.position, camera.transform.right);
                    Assert.That(shoulderSide * handSide, Is.GreaterThan(0f), "The hand must stay on its own shoulder's side of the face.");
                }
                if (variant == 0)
                {
                    Assert.That(camera.transform.forward.y, Is.GreaterThan(0.9f));
                    Assert.That(Vector3.Dot(model.transform.up, camera.transform.up), Is.LessThan(-0.9f));
                }
                if (variant == 1) Assert.That(Quaternion.Angle(originalBody, player.transform.rotation), Is.GreaterThan(170f));
                typeof(SmillyFirstEntryEncounter).GetMethod("FinishLightScare", Private).Invoke(encounter, null);
                Assert.That(camera.fieldOfView, Is.EqualTo(originalFov));
                Assert.That(Quaternion.Angle(originalView, camera.transform.localRotation), Is.LessThan(0.1f));
                Assert.That(Quaternion.Angle(originalBody, player.transform.rotation), Is.LessThan(0.1f));
                Assert.That(model.activeSelf, Is.False);
            }
            Random.state = randomState;
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator AllDialogueRevealsProgressivelyButOnlyThoughtsPlayTypingAudio()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
            yield return new EnterPlayMode();
            yield return null;
            Time.timeScale = 1f;
            AudioListener.pause = false;

            const string thought = "I should check the lights before leaving.";
            PlayerDialogueUI dialogue = PlayerDialogueUI.ShowThought(thought);
            var label = dialogue.GetComponentInChildren<TextMeshProUGUI>();
            var audio = dialogue.GetComponent<AudioSource>();
            var frame = label.GetComponentInParent<Image>();
            Assert.That(frame.type, Is.EqualTo(Image.Type.Sliced));
            Assert.That(frame.color.a, Is.GreaterThan(0.85f));
            Assert.That(label.maxVisibleCharacters, Is.Zero);

            yield return new WaitForSecondsRealtime(0.3f);
            Assert.That(audio.clip.name, Is.EqualTo("dialog SFX"));
            Assert.That(audio.volume, Is.EqualTo(0.3f).Within(0.001f));
            Assert.That(audio.pitch, Is.EqualTo(1.25f).Within(0.001f));
            Assert.That(audio.isPlaying, Is.True);
            Assert.That(label.maxVisibleCharacters, Is.InRange(1, thought.Length - 1));

            AudioListener.pause = true;
            int visibleBeforePause = label.maxVisibleCharacters;
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.That(label.maxVisibleCharacters, Is.EqualTo(visibleBeforePause));
            AudioListener.pause = false;

            float deadline = Time.realtimeSinceStartup + 6f;
            while (audio.isPlaying && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(audio.isPlaying, Is.False);
            Assert.That(label.maxVisibleCharacters, Is.GreaterThanOrEqualTo(thought.Length));
            Assert.That(dialogue.IsPlaying, Is.True);
            yield return new WaitForSecondsRealtime(1.65f);
            Assert.That(dialogue.IsPlaying, Is.True);
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(dialogue.IsPlaying, Is.False);

            PlayerDialogueUI.ShowThought(thought);
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.That(audio.isPlaying, Is.True);
            const string npcLine = "Marce: Can I have Humbie back?";
            PlayerDialogueUI.Show(npcLine);
            Assert.That(audio.isPlaying, Is.False);
            Assert.That(label.maxVisibleCharacters, Is.Zero);
            Assert.That(frame.type, Is.EqualTo(Image.Type.Sliced));
            Assert.That(frame.color.a, Is.GreaterThan(0.85f));
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.That(audio.isPlaying, Is.False);
            Assert.That(label.maxVisibleCharacters, Is.InRange(1, npcLine.Length - 1));
            deadline = Time.realtimeSinceStartup + 6f;
            while (label.maxVisibleCharacters < npcLine.Length && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(label.maxVisibleCharacters, Is.GreaterThanOrEqualTo(npcLine.Length));
            yield return new WaitForSecondsRealtime(1.65f);
            Assert.That(dialogue.IsPlaying, Is.True);
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(dialogue.IsPlaying, Is.False);

            const string playerResponse = "I still have work to do.";
            const string marceResponse = "Marce: Just a little while.";
            PlayerDialogueUI.ShowConversation((npcLine, false), (playerResponse, true), (marceResponse, false));
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.That(label.text, Is.EqualTo(npcLine));
            Assert.That(audio.isPlaying, Is.False);

            deadline = Time.realtimeSinceStartup + 6f;
            while (!audio.isPlaying && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(label.text, Is.EqualTo(playerResponse));
            Assert.That(audio.isPlaying, Is.True);

            deadline = Time.realtimeSinceStartup + 6f;
            while (label.text != marceResponse && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(label.text, Is.EqualTo(marceResponse));
            Assert.That(audio.isPlaying, Is.False);
            dialogue.Clear();
            yield return new ExitPlayMode();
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
            Object.FindAnyObjectByType<CampusArrivalCutscene>()?.Abort();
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
            var playerItems = player.GetComponent<PlayerItemUseController>();
            var roomSwitch = Get<LightSwitchInteract>(encounter, "classroomSwitch");
            var stress = Get<StressSystem>(encounter, "classroomStress");
            var model = Get<GameObject>(encounter, "smilly");
            var blur = Get<SleepyBlurController>(encounter, "scareBlur");
            var ceiling = GameObject.Find("X10 Classroom Ceiling Colliders");
            var ceilingSlabs = ceiling.GetComponents<BoxCollider>();
            Assert.That(ceilingSlabs, Has.Length.EqualTo(12));
            foreach (var slab in ceilingSlabs)
            {
                Vector3 below = slab.bounds.center + new Vector3(slab.bounds.extents.x - 0.4f, -2f,
                    slab.bounds.extents.z - 0.4f);
                Assert.That(slab.Raycast(new Ray(below, Vector3.up), out _, 3f), Is.True);
            }

            var body = player.GetComponent<CharacterController>();
            var look = player.GetComponent<PlayerLook>();
            var playerView = Get<Camera>(encounter, "classroomCamera");
            Place(player, new Vector3(room.center.x, room.max.y - body.height - 0.08f, room.center.z));
            Physics.SyncTransforms();
            Vector3 eyeOffset = player.transform.InverseTransformPoint(playerView.transform.position);
            look.RestoreCameraPitch(-80f);
            Assert.That(body.Move(Vector3.up * 2f).HasFlag(CollisionFlags.Above), Is.True);
            Vector3 eyeAfterImpact = player.transform.InverseTransformPoint(playerView.transform.position);
            Assert.That(Vector3.Distance(eyeOffset, eyeAfterImpact), Is.LessThan(0.001f));
            var nearCorners = new Vector3[4];
            playerView.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), playerView.nearClipPlane,
                Camera.MonoOrStereoscopicEye.Mono, nearCorners);
            foreach (Vector3 corner in nearCorners)
                Assert.That(playerView.transform.TransformPoint(corner).y, Is.LessThan(room.max.y));
            look.RestoreCameraPitch(0f);

            var feet = new Vector3(room.center.x, room.min.y + 0.02f, room.center.z);
            var outside = feet + Vector3.right * (room.extents.x + 1f);
            Place(player, outside);
            roomSwitch.SetLights(false);
            yield return null;
            Assert.That(encounter.HasEntered, Is.False);

            Place(player, feet);
            yield return null;
            Assert.That(encounter.HasEntered, Is.True, "The first visit is recorded once the player is inside.");
            Assert.That(model.activeInHierarchy, Is.False, "Smilly does not appear on the first visit.");
            Assert.That(player.HasScriptedControls, Is.False, "The first visit never locks the player.");
            Assert.That(Get<bool>(playerItems, "_flashlightSuppressed"), Is.False);
            Assert.That(run.smillyClassroomIntroductionSeen, Is.True);
            Assert.That(Get<Transform>(encounter, "_smillyHead"), Is.Not.Null);
            Assert.That(room.Contains(model.transform.position), Is.True);
            Assert.That(model.transform.position.y, Is.EqualTo(room.min.y).Within(0.1f));
            Assert.That(model.transform.position.x, Is.GreaterThan(room.center.x));
            roomSwitch.Interact(player.gameObject);

            Assert.That(room.Contains(player.GetComponent<CharacterController>().bounds.center), Is.True,
                $"Player must still be in the classroom at {player.transform.position}.");
            Assert.That(roomSwitch.LightsOn, Is.True);
            stress.SetStress(30);
            Assert.That(encounter.HasEntered, Is.True);
            Assert.That(bootstrapper.IsGameplayActive && !bootstrapper.IsGameplayPaused, Is.True);
            Assert.That(shift.CurrentPhase, Is.EqualTo(ShiftPhase.IN_PROGRESS));
            Assert.That(player.HasScriptedControls, Is.False);
            Place(player, feet);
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
            Assert.That(model.activeInHierarchy, Is.True, "Smilly begins one of the three approach animations.");
            for (int i = 0; i < 60 && !Get<bool>(encounter, "_showingScare"); i++) yield return null;
            Assert.That(Get<bool>(encounter, "_showingScare"), Is.True);
            Assert.That(player.HasScriptedControls, Is.True);
            Assert.That(GameObject.Find("Smilly face light"), Is.Null);
            Assert.That(Get<bool>(playerItems, "_flashlightSuppressed"), Is.True);
            var camera = Get<Camera>(encounter, "classroomCamera");
            var head = Get<Transform>(encounter, "_smillyHead");
            Vector3 faceInView = camera.WorldToViewportPoint(head.position);
            Assert.That(faceInView.x, Is.EqualTo(0.5f).Within(0.01f));
            Assert.That(faceInView.y, Is.EqualTo(0.5f).Within(0.06f));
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
            Assert.That(scareSound.isPlaying, Is.EqualTo(Get<AudioClip>(encounter, "tinnitusSfx") != null),
                "The scream has finished; tinnitus may continue on the shared source during the stun.");
            Assert.That(roomSwitch.LightsOn, Is.True);
            Assert.That(stress.CurrentStress, Is.EqualTo(55));
            Assert.That(blur.CurrentStrength, Is.EqualTo(1f));
            Assert.That(Get<bool>(playerItems, "_flashlightSuppressed"), Is.False);
            Assert.That(player.IsScriptedLookLocked, Is.True);
            Assert.That(player.IsScriptedMovementLocked, Is.False);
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

        [UnityTest]
        public IEnumerator DarkFirstEntryThoughtStaysUntilTheLightsAreOn()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
            yield return new EnterPlayMode();
            yield return null;
            var localization = GameLocalization.InitializeAsync();
            while (!localization.IsCompleted) yield return null;

            var bootstrapper = Object.FindAnyObjectByType<DayBootstrapper>();
            var shift = Object.FindAnyObjectByType<ShiftTimeManager>();
            var encounter = Object.FindAnyObjectByType<SmillyFirstEntryEncounter>();
            var guidance = Object.FindAnyObjectByType<DayGuidance>();
            var mission = Object.FindAnyObjectByType<MissionSystem>();
            bootstrapper.GetType().GetMethod("EnterGameplay", Private).Invoke(bootstrapper, new object[] { false });
            Object.FindAnyObjectByType<CampusArrivalCutscene>()?.Abort();
            Time.timeScale = 1f;
            Time.captureFramerate = 0;
            Set(shift, "_phase", ShiftPhase.PREPARING);
            shift.TryStartShift();
            Object.FindAnyObjectByType<AbnormalEventDirector>().SetGameplayPaused(true);
            Object.FindAnyObjectByType<ShiftStressProgression>().enabled = false;
            Object.FindAnyObjectByType<MarceClassroomEncounter>().enabled = false;

            var run = PlayerDataManager.Instance.Data.run;
            run.currentDay = 1;
            run.smillyClassroomIntroductionSeen = false;
            encounter.ResetEncounter();
            Assert.That(mission.AcceptMission(), Is.True);
            guidance.RestoreStage(4); // Classroom stage: the player has ridden to floor 10.

            var roomSwitch = Get<LightSwitchInteract>(encounter, "classroomSwitch");
            Assert.That(Get<LightSwitchInteract>(guidance, "classroomLightSwitch"), Is.SameAs(roomSwitch));
            roomSwitch.SetLights(false);
            var player = Get<PlayerController>(encounter, "classroomPlayer");
            var room = encounter.GetComponent<BoxCollider>().bounds;
            var feet = new Vector3(room.center.x, room.min.y + 0.02f, room.center.z);
            Place(player, feet);
            Vector3 away = Vector3.ProjectOnPlane(feet - roomSwitch.transform.position, Vector3.up).normalized;
            player.transform.rotation = Quaternion.LookRotation(away);
            PlayerDialogueUI line = null;
            float deadline = Time.realtimeSinceStartup + 3f;
            while (line == null && Time.realtimeSinceStartup < deadline)
            {
                yield return null;
                line = Get<PlayerDialogueUI>(guidance, "_classroomDialogue");
            }
            Assert.That(line, Is.Not.Null, "Entering the dark classroom shows the line.");
            Assert.That(guidance.Stage, Is.EqualTo(6), "The guidance now waits for the light switch.");
            Assert.That(encounter.HasEntered, Is.True);
            Assert.That(Get<GameObject>(encounter, "smilly").activeInHierarchy, Is.False, "No Smilly on the first visit.");
            Assert.That(player.HasScriptedControls, Is.False, "The player keeps control during the line.");

            Assert.That(line.IsPlaying, Is.True);

            // Well past the normal read time, the thought is still up while the room stays dark.
            yield return new WaitForSecondsRealtime(6f);
            Assert.That(line.IsPlaying, Is.True, "The dark-room thought stays until the lights are on.");
            Assert.That(guidance.Stage, Is.EqualTo(6));
            Assert.That(player.HasScriptedControls, Is.False);

            roomSwitch.SetLights(true);
            deadline = Time.realtimeSinceStartup + 1f;
            while (line.IsPlaying && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(line.IsPlaying, Is.False, "Turning the lights on ends the thought.");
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
