using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class StressEventDefinitionTests
    {
        private StressEventDefinition _definition;

        [SetUp]
        public void SetUp()
        {
            _definition = ScriptableObject.CreateInstance<StressEventDefinition>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_definition);
        }

        [Test]
        public void InitialTickDelay_DefaultsToZeroAndCanBeConfigured()
        {
            Assert.That(_definition.InitialTickDelay, Is.Zero);

            var serializedDefinition = new SerializedObject(_definition);
            serializedDefinition.FindProperty("initialTickDelay").floatValue = 1f;
            serializedDefinition.ApplyModifiedPropertiesWithoutUndo();

            Assert.That(_definition.InitialTickDelay, Is.EqualTo(1f));
        }
    }
}
