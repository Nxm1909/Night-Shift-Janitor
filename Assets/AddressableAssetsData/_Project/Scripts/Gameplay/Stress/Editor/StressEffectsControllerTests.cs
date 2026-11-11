using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NightShiftJanitor.Core;
using NUnit.Framework;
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
        public IEnumerator StressEffectsUseStrictBoundariesAndRecover()
        {
            yield return new EnterPlayMode();
            CreateHarness(initialStress: 0);
            yield return null;

            Assert.That(_controller.IsBreathingActive, Is.False, "50 and below must not trigger breathing.");
            _stressSystem.SetStress(50);
            Assert.That(_controller.IsBreathingActive, Is.False);
            _stressSystem.SetStress(51);
            Assert.That(_controller.IsBreathingActive, Is.True, "51 must trigger breathing.");
            yield return new WaitForSecondsRealtime(0.05f);
            Assert.That(_breathingSource.isPlaying, Is.True);

            _stressSystem.SetStress(80);
            Assert.That(_controller.IsHeartbeatActive, Is.False, "80 must not trigger heartbeat or narrowed FOV.");
            Assert.That(_controller.IsFovNarrowed, Is.False);
            _stressSystem.SetStress(81);
            Assert.That(_controller.IsHeartbeatActive, Is.True, "81 must trigger heartbeat.");
            Assert.That(_controller.IsFovNarrowed, Is.True);
            yield return new WaitForSecondsRealtime(0.9f);
            Assert.That(_camera.fieldOfView, Is.EqualTo(40f).Within(1f));
            Assert.That(_heartbeatSource.isPlaying, Is.True);

            _stressSystem.SetStress(80);
            Assert.That(_controller.IsHeartbeatActive, Is.False);
            yield return new WaitForSecondsRealtime(0.9f);
            Assert.That(_camera.fieldOfView, Is.EqualTo(60f).Within(1f));
            Assert.That(_heartbeatSource.isPlaying, Is.False);
            Assert.That(_controller.IsBreathingActive, Is.True, "Breathing remains active above 50 after the higher effects recover.");

            _stressSystem.SetStress(90);
            Assert.That(_controller.IsStressVisionActive, Is.False, "90 must not enable stress vision.");
            _stressSystem.SetStress(91);
            Assert.That(_controller.IsStressVisionActive, Is.True, "91 must enable stress vision.");
            yield return new WaitForSecondsRealtime(0.9f);
            Assert.That(_controller.CurrentBlurStrength, Is.EqualTo(0.4f).Within(0.001f));
            Assert.That(_controller.CurrentDistortionStrength, Is.EqualTo(1f).Within(0.001f));
            Assert.That(Shader.GetGlobalFloat("_StressVisionBlurStrength"), Is.EqualTo(0.4f).Within(0.001f));
            Assert.That(Shader.GetGlobalFloat("_StressVisionDistortionStrength"), Is.EqualTo(1f).Within(0.001f));
            Assert.That(Shader.GetGlobalFloat("_SleepyBlurStrength"), Is.EqualTo(_sleepyBlurStrengthBeforeTest).Within(0.001f),
                "Stress vision must not alter the separate Python Sleepy shader state.");

            _stressSystem.SetStress(90);
            Assert.That(_controller.IsStressVisionActive, Is.False);
            yield return new WaitForSecondsRealtime(0.9f);
            Assert.That(_controller.CurrentBlurStrength, Is.Zero.Within(0.001f));
            Assert.That(_controller.CurrentDistortionStrength, Is.Zero.Within(0.001f));
            Assert.That(Shader.GetGlobalFloat("_StressVisionBlurStrength"), Is.Zero.Within(0.001f));

            SerializedObject vision = new(_controller);
            vision.FindProperty("enableStressBlur").boolValue = false;
            vision.FindProperty("enableStressDistortion").boolValue = true;
            vision.ApplyModifiedPropertiesWithoutUndo();
            _stressSystem.SetStress(91);
            yield return new WaitForSecondsRealtime(0.9f);
            Assert.That(_controller.CurrentBlurStrength, Is.Zero.Within(0.001f));
            Assert.That(_controller.CurrentDistortionStrength, Is.EqualTo(1f).Within(0.001f));

            _stressSystem.SetStress(90);
            yield return new WaitForSecondsRealtime(0.9f);
            vision.FindProperty("enableStressBlur").boolValue = true;
            vision.FindProperty("enableStressDistortion").boolValue = false;
            vision.ApplyModifiedPropertiesWithoutUndo();
            _stressSystem.SetStress(91);
            yield return new WaitForSecondsRealtime(0.9f);
            Assert.That(_controller.CurrentBlurStrength, Is.EqualTo(0.4f).Within(0.001f));
            Assert.That(_controller.CurrentDistortionStrength, Is.Zero.Within(0.001f));

            _stressSystem.SetStress(90);
            yield return new WaitForSecondsRealtime(0.9f);
            vision.FindProperty("enableStressBlur").boolValue = false;
            vision.FindProperty("enableStressDistortion").boolValue = false;
            vision.ApplyModifiedPropertiesWithoutUndo();
            _stressSystem.SetStress(91);
            Assert.That(_controller.IsStressVisionActive, Is.False, "Both disabled vision toggles must keep the pass inactive.");
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(Shader.GetGlobalFloat("_StressVisionBlurStrength"), Is.Zero.Within(0.001f));
            Assert.That(Shader.GetGlobalFloat("_StressVisionDistortionStrength"), Is.Zero.Within(0.001f));

            yield return new ExitPlayMode();
            CleanupHarness();
            Shader.SetGlobalFloat("_SleepyBlurStrength", _sleepyBlurStrengthBeforeTest);
        }

        [UnityTest]
        public IEnumerator StressEffectsStackIndependentlyAtEachThreshold()
        {
            yield return new EnterPlayMode();
            CreateHarness(initialStress: 0);
            yield return null;

            _stressSystem.SetStress(51);
            Assert.That(_controller.IsBreathingActive, Is.True, "The >50 tier always enables breathing.");
            Assert.That(_controller.IsHeartbeatActive, Is.False);

            _stressSystem.SetStress(81);
            Assert.That(_controller.IsBreathingActive, Is.True, "Stacking is enabled by default at >80.");
            Assert.That(_controller.IsHeartbeatActive, Is.True);
            Assert.That(_controller.IsFovNarrowed, Is.True);

            _stressSystem.SetStress(91);
            Assert.That(_controller.IsBreathingActive, Is.True, "Stacking is enabled by default at >90.");
            Assert.That(_controller.IsHeartbeatActive, Is.True);
            Assert.That(_controller.IsFovNarrowed, Is.True);
            Assert.That(_controller.IsStressVisionActive, Is.True);

            SerializedObject stacking = new(_controller);
            stacking.FindProperty("includeBreathingAtNarrowedFovTier").boolValue = false;
            stacking.ApplyModifiedPropertiesWithoutUndo();
            _stressSystem.SetStress(80);
            _stressSystem.SetStress(81);
            Assert.That(_controller.IsBreathingActive, Is.False, "Disabling >80 stacking leaves heartbeat/FOV active alone.");
            Assert.That(_controller.IsHeartbeatActive, Is.True);
            Assert.That(_controller.IsFovNarrowed, Is.True);

            _stressSystem.SetStress(90);
            Assert.That(_controller.IsHeartbeatActive, Is.True);
            stacking.FindProperty("includeBreathingAtStressVisionTier").boolValue = false;
            stacking.FindProperty("includeHeartbeatAndFovAtStressVisionTier").boolValue = true;
            stacking.ApplyModifiedPropertiesWithoutUndo();
            _stressSystem.SetStress(91);
            Assert.That(_controller.IsBreathingActive, Is.False, "The >90 breathing option is independent from the >80 option.");
            Assert.That(_controller.IsHeartbeatActive, Is.True);
            Assert.That(_controller.IsFovNarrowed, Is.True);
            Assert.That(_controller.IsStressVisionActive, Is.True);

            _stressSystem.SetStress(90);
            stacking.FindProperty("includeBreathingAtStressVisionTier").boolValue = true;
            stacking.FindProperty("includeHeartbeatAndFovAtStressVisionTier").boolValue = false;
            stacking.ApplyModifiedPropertiesWithoutUndo();
            _stressSystem.SetStress(91);
            Assert.That(_controller.IsBreathingActive, Is.True, "The >90 tier can keep breathing while suppressing heartbeat/FOV.");
            Assert.That(_controller.IsHeartbeatActive, Is.False);
            Assert.That(_controller.IsFovNarrowed, Is.False);
            Assert.That(_controller.IsStressVisionActive, Is.True);

            _stressSystem.SetStress(90);
            stacking.FindProperty("includeBreathingAtStressVisionTier").boolValue = false;
            stacking.ApplyModifiedPropertiesWithoutUndo();
            _stressSystem.SetStress(91);
            Assert.That(_controller.IsBreathingActive, Is.False);
            Assert.That(_controller.IsHeartbeatActive, Is.False);
            Assert.That(_controller.IsStressVisionActive, Is.True, "The >90 vision effect remains active independently.");

            _stressSystem.SetStress(81);
            Assert.That(_controller.IsBreathingActive, Is.False);
            Assert.That(_controller.IsHeartbeatActive, Is.True);
            _stressSystem.SetStress(51);
            Assert.That(_controller.IsBreathingActive, Is.True, "Dropping below higher tiers restores the >50 effect.");
            Assert.That(_controller.IsHeartbeatActive, Is.False);
            _stressSystem.SetStress(50);
            Assert.That(_controller.IsBreathingActive, Is.False, "50 remains below the strict threshold.");

            yield return new ExitPlayMode();
            CleanupHarness();
        }

        [UnityTest]
        public IEnumerator InitialFaintedStressRunsOneTerminalSequenceAndRestoresTimeScaleOnCleanup()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 0.65f;
            CreateHarness(initialStress: 100);
            ConfigureShortFaintSequence();

            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(_controller.IsFaintSequenceStarted, Is.True, "A serialized stress value of 100 must start the sequence.");
            Assert.That(_playerController.enabled, Is.False);
            Assert.That(_playerInputs.enabled, Is.False);
            Assert.That(_gameOverPanel.alpha, Is.Zero);
            Assert.That(_controller.IsBreathingActive, Is.False);
            Assert.That(_controller.IsHeartbeatActive, Is.False);
            Assert.That(_controller.IsFovNarrowed, Is.False);
            Assert.That(_controller.IsStressVisionActive, Is.False);
            Assert.That(Time.timeScale, Is.EqualTo(0.65f).Within(0.001f), "World time remains active during the presentation sequence.");

            _stressSystem.SetStress(99);
            _stressSystem.SetStress(100);
            Assert.That(_breathingSource.isPlaying, Is.False);
            Assert.That(_heartbeatSource.isPlaying, Is.False);
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(_controller.IsGameOverVisible, Is.False, "Repeated faint notifications must not restart or skip the sequence.");
            Assert.That(Time.timeScale, Is.EqualTo(0.65f).Within(0.001f));

            float endingDeadline = Time.realtimeSinceStartup + 3f;
            while (!_controller.IsGameOverVisible && Time.realtimeSinceStartup < endingDeadline)
                yield return null;
            Assert.That(_controller.IsGameOverVisible, Is.True);
            Assert.That(_controller.GameOverHint, Is.Not.Empty);
            Assert.That(_gameOverPanel.alpha, Is.EqualTo(1f));
            Assert.That(_gameOverPanel.blocksRaycasts, Is.True);
            Assert.That(_blinkOverlay.alpha, Is.EqualTo(1f), "The final blink must cover the screen before the panel is revealed.");
            Assert.That(_playerController.enabled, Is.False);
            Assert.That(_playerInputs.enabled, Is.False);
            Assert.That(Time.timeScale, Is.Zero, "World time pauses only after the terminal panel is revealed.");
            Assert.That(Quaternion.Angle(_camera.transform.localRotation, Quaternion.Euler(85f, 0f, 0f)), Is.LessThan(1f));

            _controller.enabled = false;
            Assert.That(Time.timeScale, Is.EqualTo(0.65f).Within(0.001f), "Disabling the controller restores the captured time scale.");

            Time.timeScale = _timeScaleBeforeTest;
            yield return new ExitPlayMode();
            CleanupHarness();
        }

        [UnityTest]
        public IEnumerator StressRestoredAtTheTitleScreenCannotRestartShiftOver()
        {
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
