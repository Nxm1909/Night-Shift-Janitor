using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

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
        public void FirstVisitWithLightsOnDoesNotAppearLater()
        {
            _switch.SetLights(true);
            Assert.That(_encounter.TryEnterClassroom(), Is.False);
            Assert.That(_encounter.HasEntered, Is.True);
            _switch.SetLights(false);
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
}
