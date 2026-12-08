using System.Collections;
using System.Reflection;
using NightShiftJanitor.Audio;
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
        public void CinematicSwitchTargetRequiresReachAimAndClearLineOfSight()
        {
            var player = new GameObject("Interaction player");
            player.transform.SetParent(_root.transform);
            var view = new GameObject("Interaction camera").transform;
            view.SetParent(player.transform);
            var interaction = player.AddComponent<PlayerInteraction>();
            var settings = new SerializedObject(interaction);
            settings.FindProperty("playerCamera").objectReferenceValue = view;
            settings.FindProperty("interactionDistance").floatValue = 5f;
            settings.ApplyModifiedPropertiesWithoutUndo();
            _switch.gameObject.AddComponent<BoxCollider>().size = Vector3.one * 0.1f;
            _switch.transform.position = Vector3.forward * 3f;
            Physics.SyncTransforms();
            Assert.That(interaction.CanReachSwitch(_switch), Is.False, "Forced targets cannot extend the switch reach.");
            _switch.transform.position = Vector3.forward;
            Physics.SyncTransforms();
            Assert.That(interaction.CanReachSwitch(_switch), Is.True);
            view.rotation = Quaternion.Euler(0f, 180f, 0f);
            Assert.That(interaction.CanReachSwitch(_switch), Is.False, "The player must face the switch.");
            view.rotation = Quaternion.identity;
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.transform.SetParent(_root.transform);
            wall.transform.position = Vector3.forward * 0.5f;
            wall.transform.localScale = new Vector3(1f, 1f, 0.1f);
            Physics.SyncTransforms();
            Assert.That(interaction.CanReachSwitch(_switch), Is.False, "The player cannot press through a wall.");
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
            SessionState.SetBool("NSJ.CampusArrivalTests", false);
        }

        [UnityTest]
        public IEnumerator AllThreeScareApproachesEndOnTheFaceAndRestoreTheCamera()
        {
            SessionState.SetBool("NSJ.CampusArrivalTests", true);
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
            SessionState.SetBool("NSJ.CampusArrivalTests", true);
            EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
            yield return new EnterPlayMode();
            yield return null;
            Time.timeScale = 1f;
            AudioListener.pause = false;
            var gameSfx = Object.FindFirstObjectByType<GameSfx>();
            var npcAudio = Get<AudioSource>(gameSfx, "_flatUnpaused");
            npcAudio.Stop();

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
            Assert.That(audio.volume, Is.EqualTo(Get<float>(dialogue, "thoughtVolume")).Within(0.001f));
            Assert.That(audio.pitch, Is.EqualTo(Get<float>(dialogue, "dialoguePlaybackSpeed") * GameSettings.TextSpeedMultiplier).Within(0.001f));
            Assert.That(audio.isPlaying, Is.True);
            Assert.That(npcAudio.isPlaying, Is.False);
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
            const string npcText = "Can I have Humbie back?";
            PlayerDialogueUI.Show(npcLine);
            Assert.That(audio.isPlaying, Is.False);
            Assert.That(npcAudio.isPlaying, Is.True);
            Assert.That(label.maxVisibleCharacters, Is.Zero);
            Assert.That(frame.type, Is.EqualTo(Image.Type.Sliced));
            Assert.That(frame.color.a, Is.GreaterThan(0.85f));
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.That(audio.isPlaying, Is.False);
            Assert.That(label.maxVisibleCharacters, Is.InRange(1, npcText.Length - 1));
            deadline = Time.realtimeSinceStartup + 6f;
            while (label.maxVisibleCharacters < npcText.Length && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(label.maxVisibleCharacters, Is.GreaterThanOrEqualTo(npcText.Length));
            yield return new WaitForSecondsRealtime(1.65f);
            Assert.That(dialogue.IsPlaying, Is.True);
            yield return new WaitForSecondsRealtime(0.5f);
            Assert.That(dialogue.IsPlaying, Is.False);

            const string playerResponse = "I still have work to do.";
            const string marceResponse = "Just a little while.";
            PlayerDialogueUI.ShowConversation("Marce", (npcText, false), (playerResponse, true), (marceResponse, false));
            yield return new WaitForSecondsRealtime(0.15f);
            Assert.That(label.text, Is.EqualTo(npcText));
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
        public IEnumerator ClassroomDarknessWaitsPastTheOldDeadlineAndSwitchCancelsTheScare()
        {
            SessionState.SetBool("NSJ.CampusArrivalTests", true);
            EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
            yield return new EnterPlayMode();
            yield return null;
            var localization = GameLocalization.InitializeAsync();
            while (!localization.IsCompleted) yield return null;
            Assert.That(localization.IsCompletedSuccessfully, Is.True);

            var run = PlayerDataManager.Instance.Data.run;
            run.campusArrivalSeen = true;
            run.campusArrivalDay = run.currentDay;
            var bootstrapper = Object.FindFirstObjectByType<DayBootstrapper>();
            bootstrapper.GetType().GetMethod("EnterGameplay", Private).Invoke(bootstrapper, new object[] { false });
            var shift = Object.FindFirstObjectByType<ShiftTimeManager>();
            Set(shift, "_phase", ShiftPhase.PREPARING);
            shift.TryStartShift();
            Object.FindFirstObjectByType<AbnormalEventDirector>().SetGameplayPaused(true);
            Object.FindFirstObjectByType<MarceClassroomEncounter>().enabled = false;
            var encounter = Object.FindFirstObjectByType<SmillyFirstEntryEncounter>();
            var player = Get<PlayerController>(encounter, "classroomPlayer");
            var roomSwitch = Get<LightSwitchInteract>(encounter, "classroomSwitch");
            var smilly = Get<GameObject>(encounter, "smilly");
            var bounds = encounter.GetComponent<BoxCollider>().bounds;
            var center = new Vector3(bounds.center.x, bounds.min.y + .02f, bounds.center.z);
            Place(player, center);
            roomSwitch.SetLights(true);
            run.smillyClassroomIntroductionSeen = true;
            Set(encounter, "_hasEntered", true);
            Set(encounter, "_arrivalPlayed", true);
            Time.captureFramerate = 30;
            Set(encounter, "_untilNextScare", 0f);
            for (int i = 0; i < 45 && !encounter.ShowLightWarning; i++) yield return null;
            Assert.That(encounter.ShowLightWarning && !roomSwitch.LightsOn, Is.True);

            yield return new WaitForSeconds(9f);
            Assert.That(encounter.ShowLightWarning, Is.True);
            Assert.That(smilly.activeInHierarchy, Is.False);

            Vector3 approach = roomSwitch.transform.position + roomSwitch.transform.forward * .8f + roomSwitch.transform.right * .8f;
            approach.y = center.y;
            Place(player, approach);
            var camera = Get<Camera>(encounter, "classroomCamera");
            camera.transform.LookAt(roomSwitch.GetComponentInChildren<Collider>().bounds.center);
            Assert.That(player.GetComponent<PlayerInteraction>().CanReachSwitch(roomSwitch), Is.True);
            roomSwitch.Interact(player.gameObject);
            yield return null;
            Assert.That(roomSwitch.LightsOn, Is.True);
            Assert.That(encounter.IsLightScareActive, Is.False);

            Place(player, center);
            shift.DevSeekToHour(shift.CurrentGameHour + .1f);
            Set(encounter, "_untilNextScare", 0f);
            for (int i = 0; i < 45 && !encounter.ShowLightWarning; i++) yield return null;
            Assert.That(encounter.ShowLightWarning, Is.True);
            float blackoutStarted = Time.time;
            while (!smilly.activeInHierarchy && Time.time - blackoutStarted < 23f)
                yield return null;
            Assert.That(smilly.activeInHierarchy, Is.True);
            Assert.That(Time.time - blackoutStarted, Is.GreaterThanOrEqualTo(19.9f));
            encounter.GetType().GetMethod("CancelLightScare", Private).Invoke(encounter, null);
        }

        [UnityTest]
        public IEnumerator NorthBIntroductionAndLightScareSupportBothEscapesAndAHit()
        {
            SessionState.SetBool("NSJ.CampusArrivalTests", true);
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
            var run = PlayerDataManager.Instance.Data.run;
            run.campusArrivalSeen = true;
            run.campusArrivalDay = run.currentDay;
            bootstrapper.GetType().GetMethod("EnterGameplay", Private).Invoke(bootstrapper, new object[] { false });
            Time.timeScale = 1f;
            Time.captureFramerate = 30;
            Set(shift, "_phase", ShiftPhase.PREPARING);
            shift.TryStartShift();
            Object.FindAnyObjectByType<AbnormalEventDirector>().SetGameplayPaused(true);
            Object.FindAnyObjectByType<ShiftStressProgression>().enabled = false;
            marce.enabled = false;

            run.currentDay = 1;
            run.smillyClassroomVisited = true; // A legacy save could mark an unseen visit as consumed.
            run.smillyClassroomIntroductionSeen = false;
            encounter.ResetEncounter();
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
            Vector3 switchApproach = roomSwitch.transform.position + roomSwitch.transform.forward * .8f + roomSwitch.transform.right * .8f;
            switchApproach.y = feet.y;
            var introSwitchCollider=roomSwitch.GetComponentInChildren<Collider>();
            run.smillyClassroomIntroductionSeen=true;
            Set(encounter,"_hasEntered",true);Set(encounter,"_arrivalPlayed",true);
            Place(player,feet);roomSwitch.SetLights(true);yield return null;
            Assert.That(encounter.IsVisible,Is.False);
            Assert.That(player.HasScriptedControls,Is.False);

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
            var blackoutThought = Get<PlayerDialogueUI>(encounter, "_scareThought");
            Assert.That(blackoutThought != null && blackoutThought.IsPlaying, Is.True);
            Assert.That(roomSwitch.SwitchOn, Is.True, "The local flicker does not change the saved switch setting.");
            Place(player, switchApproach);
            playerView.transform.LookAt(introSwitchCollider.bounds.center);
            Assert.That(player.GetComponent<PlayerInteraction>().CanReachSwitch(roomSwitch), Is.True);
            roomSwitch.Interact(player.gameObject);
            yield return null;
            yield return null;
            Assert.That(encounter.IsLightScareActive, Is.False);
            Assert.That(roomSwitch.LightsOn, Is.True);
            Assert.That(stress.CurrentStress, Is.EqualTo(30));

            Assert.That(Get<float>(encounter, "warningSeconds"), Is.EqualTo(20f));
            Set(encounter, "warningSeconds", 1f);
            shift.DevSeekToHour(shift.CurrentGameHour + .1f);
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
            shift.DevSeekToHour(shift.CurrentGameHour + .1f);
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
            Set(Object.FindFirstObjectByType<SnatcherPowerOutage>(), "automatic", false);
            Set(hunt, "_ignoreSightUntil", float.PositiveInfinity);
            Vector3 otherClassroom = new(-559.9f, room.min.y + 0.02f, -253.54f);
            Place(player, otherClassroom);
            shift.DevSeekToHour(23.01f);
            for (int i = 0; i < 12 && !Get<Bounds?>(encounter, "_huntRoom").HasValue; i++) yield return null;
            var otherShelter = Get<Bounds?>(encounter, "_huntRoom");
            Assert.That(otherShelter.HasValue, Is.True);
            Assert.That(otherShelter.Value.Contains(room.center), Is.False);
            Assert.That(Get<float>(encounter, "huntHideSeconds"), Is.EqualTo(28f));
            Set(encounter, "_huntRoomTime", 27f);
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
            Set(encounter, "_huntRoomTime", 27f);
            typeof(SmillyChaseEncounter).GetMethod("StepBackFromDoor", Private).Invoke(hunt, null);
            Place(player, otherClassroom + Vector3.back * 4.5f);
            yield return null;
            Assert.That(player.HasScriptedControls, Is.False);
            Assert.That(Get<float>(encounter, "_huntRoomTime"), Is.GreaterThan(27f), "Stepping back keeps the same room timer.");
            Set(encounter, "_huntRoomTime", 27.95f);
            deadline = Time.realtimeSinceStartup + scareClip.length + 3f;
            while (stress.CurrentStress == 55 && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(stress.CurrentStress, Is.EqualTo(80));
            Assert.That(roomSwitch.LightsOn, Is.False, "Smilly cannot restore the hunt's power cut.");
            for (int i = 0; i < 120 && encounter.IsLightScareActive; i++) yield return null;
            Assert.That(encounter.IsLightScareActive, Is.False);
            Assert.That(Get<bool>(encounter, "_huntRoomScared"), Is.True);
        }

        [UnityTest]
        public IEnumerator SwitchAfterDarkRoomTutorialTurnsOnNormallyWithoutSmilly()
        {
            SessionState.SetBool("NSJ.CampusArrivalTests", true);
            EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
            yield return new EnterPlayMode();yield return null;
            var bootstrapper=Object.FindAnyObjectByType<DayBootstrapper>();
            bootstrapper.GetType().GetMethod("EnterGameplay",Private).Invoke(bootstrapper,new object[]{false});
            Object.FindAnyObjectByType<CampusArrivalCutscene>()?.Abort();
            Time.timeScale=1f;
            var shift=Object.FindAnyObjectByType<ShiftTimeManager>();Set(shift,"_phase",ShiftPhase.PREPARING);shift.TryStartShift();
            Object.FindAnyObjectByType<MarceClassroomEncounter>().enabled=false;
            Object.FindAnyObjectByType<AbnormalEventDirector>().SetGameplayPaused(true);
            var encounter=Object.FindAnyObjectByType<SmillyFirstEntryEncounter>();
            var run=PlayerDataManager.Instance.Data.run;run.currentDay=1;run.smillyClassroomIntroductionSeen=false;
            encounter.ResetEncounter();Set(encounter,"_arrivalPlayed",true);Set(encounter,"_hasEntered",true);run.smillyClassroomIntroductionSeen=true;
            var player=Get<PlayerController>(encounter,"classroomPlayer");
            var room=encounter.GetComponent<BoxCollider>().bounds;
            var lightSwitch=Get<LightSwitchInteract>(encounter,"classroomSwitch");lightSwitch.SetLights(false);
            Vector3 position=lightSwitch.transform.position+lightSwitch.transform.forward*.8f+lightSwitch.transform.right*.8f;
            position.y=room.min.y+.02f;Place(player,position);
            var view=Get<Camera>(encounter,"classroomCamera");
            var switchCollider=lightSwitch.GetComponentInChildren<Collider>();
            view.transform.LookAt(switchCollider!=null?switchCollider.bounds.center:lightSwitch.transform.position);
            Assert.That(player.GetComponent<PlayerInteraction>().CanReachSwitch(lightSwitch), Is.True,
                $"Camera {view.transform.position}, switch {switchCollider.bounds.center}; hits: " +
                string.Join(", ", System.Array.ConvertAll(Physics.RaycastAll(view.transform.position,
                    (switchCollider.bounds.center-view.transform.position).normalized,
                    Vector3.Distance(view.transform.position,switchCollider.bounds.center),
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore), hit => hit.collider.name + ":" + hit.distance)));
            // No intervening Update: the press and eligibility happen in the same frame.
            lightSwitch.Interact(player.gameObject);
            Assert.That(encounter.HasEntered,Is.True);
            Assert.That(encounter.IsVisible,Is.False);
            Assert.That(lightSwitch.LightsOn,Is.True,"The switch toggles normally after the room tutorial, without a reveal.");
            Assert.That(run.smillyClassroomIntroductionSeen,Is.True);
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator OpeningDarkClassroomShowsThoughtsWithoutLockingCamera()
        {
            SessionState.SetBool("NSJ.CampusArrivalTests",true);
            SessionState.SetBool("NSJ.CampusArrivalTests", true);
            EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");yield return new EnterPlayMode();yield return null;
            var localization=GameLocalization.InitializeAsync();while(!localization.IsCompleted)yield return null;
            var bootstrapper=Object.FindAnyObjectByType<DayBootstrapper>();
            bootstrapper.GetType().GetMethod("EnterGameplay",Private).Invoke(bootstrapper,new object[]{false});
            Object.FindAnyObjectByType<CampusArrivalCutscene>()?.Abort();Time.timeScale=1;
            var shift=Object.FindAnyObjectByType<ShiftTimeManager>();Set(shift,"_phase",ShiftPhase.PREPARING);shift.TryStartShift();
            Object.FindAnyObjectByType<AbnormalEventDirector>().SetGameplayPaused(true);
            Object.FindAnyObjectByType<MarceClassroomEncounter>().enabled=false;
            var encounter=Object.FindAnyObjectByType<SmillyFirstEntryEncounter>();
            var run=PlayerDataManager.Instance.Data.run;run.currentDay=1;run.smillyClassroomIntroductionSeen=false;encounter.ResetEncounter();
            var player=Object.FindAnyObjectByType<PlayerController>();
            var roomBox=encounter.GetComponent<BoxCollider>();Assert.That(roomBox,Is.Not.Null,encounter.name+" must retain its classroom trigger.");
            var room=roomBox.bounds;
            var settings=new SerializedObject(encounter);
            var roomSwitch=(LightSwitchInteract)settings.FindProperty("classroomSwitch").objectReferenceValue;roomSwitch.SetLights(false);
            var model=(GameObject)settings.FindProperty("smilly").objectReferenceValue;
            ClassroomHidingDoor door=null;
            foreach(var candidate in Object.FindObjectsByType<ClassroomHidingDoor>(FindObjectsSortMode.None))
                if((bool)typeof(ClassroomHidingDoor).GetProperty("HasPairedLeaf",Private).GetValue(candidate)&&room.Contains(candidate.Center+candidate.Inward*.6f)){door=candidate;break;}
            Assert.That(door,Is.Not.Null);
            Vector3 outside=door.Center-door.Inward*1.25f;outside.y=room.min.y+.02f;Place(player,outside);
            typeof(ClassroomHidingDoor).GetMethod("SetBothOpen",Private).Invoke(door,new object[]{false});
            typeof(ClassroomHidingDoor).GetMethod("ToggleForPlayer",Private).Invoke(door,new object[]{player.gameObject});yield return null;
            Assert.That(IntroPlaying(encounter),Is.True,"Opening the door starts the room tutorial before entering.");
            bool sawDark=false,sawSwitch=false;float deadline=Time.realtimeSinceStartup+20;
            while(IntroPlaying(encounter)&&Time.realtimeSinceStartup<deadline)
            {
                var texts=Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None);
                foreach(var text in texts){string content=text?(text.text??string.Empty):string.Empty;sawDark|=content.Contains("Sao tối thế nhỉ");sawSwitch|=content.Contains("Mình nên bật đèn lên");}
                Assert.That(encounter.IsVisible,Is.False);Assert.That(model.activeSelf,Is.False);
                Assert.That(player.IsScriptedLookLocked,Is.False,"The player can look around during both thoughts.");
                Assert.That(player.GetComponent<PlayerLook>().IsFocusing,Is.False,"The tutorial does not turn the camera toward the room or switch.");
                Assert.That(encounter.GetComponent<AudioSource>().isPlaying,Is.False);
                yield return null;
            }
            Assert.That(IntroPlaying(encounter),Is.False);Assert.That(sawDark&&sawSwitch,Is.True);
            Assert.That(run.smillyClassroomIntroductionSeen,Is.True);Assert.That(player.HasScriptedControls,Is.False);
            Assert.That(roomSwitch.LightsOn,Is.False,"The player still turns on the light manually.");
        }

        private static bool IntroPlaying(SmillyFirstEntryEncounter encounter) => Get<Coroutine>(encounter, "_introRoutine") != null;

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
