using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NightShiftJanitor.Core;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class StressEffectsControllerTests
    {
        private readonly List<Object> _owned = new();
        private GameObject _harness;
        private StressSystem _stressSystem;
        private StressEffectsController _controller;
        private Camera _camera;
        private AudioSource _breathingSource;
        private AudioSource _heartbeatSource;
        private CanvasGroup _blinkOverlay;
        private CanvasGroup _gameOverPanel;
        private PlayerController _playerController;
        private PlayerInputs _playerInputs;
        private PlayerInputs _previousPlayerInputsInstance;
        private float _sleepyBlurStrengthBeforeTest;
        private float _timeScaleBeforeTest;

        [SetUp]
        public void SetUp()
        {
            _sleepyBlurStrengthBeforeTest = Shader.GetGlobalFloat("_SleepyBlurStrength");
            _timeScaleBeforeTest = Time.timeScale;
        }

        [TearDown]
        public void TearDown()
        {
            CleanupHarness();
            SetPlayerInputsInstance(_previousPlayerInputsInstance);
            Time.timeScale = _timeScaleBeforeTest;
            Shader.SetGlobalFloat("_SleepyBlurStrength", _sleepyBlurStrengthBeforeTest);
        }

        [UnityTest]
        public IEnumerator StressRestoredAtTheTitleScreenCannotRestartShiftOver()
        {
            // Run in an empty scene: MainScene's own menu and systems change time scale and effects.
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            CreateHarness(initialStress: 0);
            ConfigureShortFaintSequence();
            _controller.UseMenuGameOver();

            _stressSystem.SetStress(100);
            yield return null;
            Assert.That(_controller.IsFaintSequenceStarted, Is.False);
            Assert.That(_controller.IsGameOverVisible, Is.False);

            _stressSystem.SetStress(0);
            _controller.SetGameplaySessionActive(true);
            _stressSystem.SetStress(100);
            Assert.That(_controller.IsFaintSequenceStarted, Is.True);
            yield return new ExitPlayMode();
            CleanupHarness();
        }

        private void CreateHarness(int initialStress)
        {
            _previousPlayerInputsInstance = PlayerInputs.Instance;
            SetPlayerInputsInstance(null);

            StressSettings settings = ScriptableObject.CreateInstance<StressSettings>();
            _owned.Add(settings);
            _harness = new GameObject("StressEffectsTestHarness");
            _harness.SetActive(false);
            _camera = _harness.AddComponent<Camera>();
            _breathingSource = _harness.AddComponent<AudioSource>();
            _heartbeatSource = _harness.AddComponent<AudioSource>();
            _playerController = _harness.AddComponent<PlayerController>();
            _playerInputs = _harness.GetComponent<PlayerInputs>();

            AudioClip testClip = AudioClip.Create("StressEffectsTestClip", 4410, 1, 44100, false);
            _owned.Add(testClip);

            SerializedObject look = new(_harness.GetComponent<PlayerLook>());
            look.FindProperty("playerCamera").objectReferenceValue = _camera.transform;
            look.FindProperty("lockCursorOnStart").boolValue = false;
            look.ApplyModifiedPropertiesWithoutUndo();

            SerializedObject interaction = new(_harness.GetComponent<PlayerInteraction>());
            interaction.FindProperty("playerCamera").objectReferenceValue = _camera.transform;
            interaction.ApplyModifiedPropertiesWithoutUndo();

            _stressSystem = _harness.AddComponent<StressSystem>();
            SerializedObject stress = new(_stressSystem);
            stress.FindProperty("settings").objectReferenceValue = settings;
            stress.FindProperty("initialStress").intValue = initialStress;
            stress.ApplyModifiedPropertiesWithoutUndo();

            _blinkOverlay = CreateCanvasGroup("BlinkOverlay");
            _gameOverPanel = CreateCanvasGroup("GameOverPanel");
            _controller = _harness.AddComponent<StressEffectsController>();
            SerializedObject effects = new(_controller);
            effects.FindProperty("stressSystem").objectReferenceValue = _stressSystem;
            effects.FindProperty("playerCamera").objectReferenceValue = _camera;
            effects.FindProperty("playerController").objectReferenceValue = _playerController;
            effects.FindProperty("playerInputs").objectReferenceValue = _playerInputs;
            effects.FindProperty("breathingAudioSource").objectReferenceValue = _breathingSource;
            effects.FindProperty("heartbeatAudioSource").objectReferenceValue = _heartbeatSource;
            effects.FindProperty("breathingClip").objectReferenceValue = testClip;
            effects.FindProperty("heartbeatClip").objectReferenceValue = testClip;
            effects.FindProperty("blinkOverlay").objectReferenceValue = _blinkOverlay;
            effects.FindProperty("gameOverPanel").objectReferenceValue = _gameOverPanel;
            effects.ApplyModifiedPropertiesWithoutUndo();

            SetPlayerInputsInstance(null);
            _harness.SetActive(true);
        }

        private CanvasGroup CreateCanvasGroup(string objectName)
        {
            var child = new GameObject(objectName);
            child.transform.SetParent(_harness.transform, false);
            return child.AddComponent<CanvasGroup>();
        }

        private void ConfigureShortFaintSequence()
        {
            SerializedObject effects = new(_controller);
            effects.FindProperty("blinkCloseSeconds").floatValue = 0.25f;
            effects.FindProperty("blinkHoldSeconds").floatValue = 0.1f;
            effects.FindProperty("blinkOpenSeconds").floatValue = 0.25f;
            effects.FindProperty("fallDurationSeconds").floatValue = 0.45f;
            effects.FindProperty("finalFadeSeconds").floatValue = 0.2f;
            effects.ApplyModifiedPropertiesWithoutUndo();
        }

        private void CleanupHarness()
        {
            if (_harness != null)
            {
                Object.DestroyImmediate(_harness);
                _harness = null;
            }

            for (int i = _owned.Count - 1; i >= 0; i--)
            {
                if (_owned[i] != null)
                {
                    Object.DestroyImmediate(_owned[i]);
                }
            }

            _owned.Clear();
            _stressSystem = null;
            _controller = null;
            _camera = null;
            _breathingSource = null;
            _heartbeatSource = null;
            _blinkOverlay = null;
            _gameOverPanel = null;
            _playerController = null;
            _playerInputs = null;
        }

        private static void SetPlayerInputsInstance(PlayerInputs value)
        {
            PropertyInfo property = typeof(PlayerInputs).GetProperty(nameof(PlayerInputs.Instance));
            property?.GetSetMethod(true)?.Invoke(null, new object[] { value });
        }
    }
}
