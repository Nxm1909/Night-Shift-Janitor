using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class StressLifecycleTests
    {
        private GameObject _systemObject;
        private GameObject _emitterObject;
        private StressSettings _settings;
        private StressEventDefinition _definition;

        [UnityTest]
        public IEnumerator ContinuousEmitterStartsOnceAndStopsCleanly()
        {
            yield return new EnterPlayMode();
            yield return null;

            _settings = ScriptableObject.CreateInstance<StressSettings>();
            _definition = ScriptableObject.CreateInstance<StressEventDefinition>();

            var serializedDefinition = new SerializedObject(_definition);
            serializedDefinition.FindProperty("stressDelta").intValue = 1;
            serializedDefinition.FindProperty("mode").enumValueIndex = (int)StressEventMode.Continuous;
            serializedDefinition.FindProperty("activationDelay").floatValue = 0f;
            serializedDefinition.FindProperty("initialTickDelay").floatValue = 0f;
            serializedDefinition.FindProperty("tickInterval").floatValue = 0.05f;
            serializedDefinition.ApplyModifiedPropertiesWithoutUndo();

            _systemObject = new GameObject("StressLifecycleSystem");
            _systemObject.SetActive(false);
            StressSystem system = _systemObject.AddComponent<StressSystem>();
            var serializedSystem = new SerializedObject(system);
            serializedSystem.FindProperty("settings").objectReferenceValue = _settings;
            serializedSystem.ApplyModifiedPropertiesWithoutUndo();
            _systemObject.SetActive(true);

            _emitterObject = new GameObject("StressLifecycleEmitter");
            _emitterObject.SetActive(false);
            StressEmitter emitter = _emitterObject.AddComponent<StressEmitter>();
            var serializedEmitter = new SerializedObject(emitter);
            serializedEmitter.FindProperty("stressSystem").objectReferenceValue = system;
            serializedEmitter.FindProperty("definition").objectReferenceValue = _definition;
            serializedEmitter.ApplyModifiedPropertiesWithoutUndo();
            _emitterObject.SetActive(true);

            emitter.BeginContinuous();
            emitter.BeginContinuous();
            yield return null;

            Assert.That(emitter.Phase, Is.EqualTo(StressEmitterPhase.Ticking));
            int stressAfterFirstTick = system.CurrentStress;

            emitter.EndContinuous();
            Assert.That(emitter.Phase, Is.EqualTo(StressEmitterPhase.Idle));
            yield return new WaitForSeconds(0.12f);
            Assert.That(system.CurrentStress, Is.EqualTo(stressAfterFirstTick));

            yield return new ExitPlayMode();
            Cleanup();
        }

        [TearDown]
        public void TearDown()
        {
            Cleanup();
        }

        private void Cleanup()
        {
            if (_emitterObject != null)
            {
                Object.DestroyImmediate(_emitterObject);
                _emitterObject = null;
            }

            if (_systemObject != null)
            {
                Object.DestroyImmediate(_systemObject);
                _systemObject = null;
            }

            if (_definition != null)
            {
                Object.DestroyImmediate(_definition);
                _definition = null;
            }

            if (_settings != null)
            {
                Object.DestroyImmediate(_settings);
                _settings = null;
            }
        }
    }
}
