using NUnit.Framework;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class StressStateTests
    {
        private StressSettings _settings;

        [SetUp]
        public void SetUp()
        {
            _settings = ScriptableObject.CreateInstance<StressSettings>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_settings);
        }

        [Test]
        public void StressIsClampedAndUsesStrictStrongThreshold()
        {
            var state = new StressState(_settings);

            Assert.That(state.Add(25).CurrentLevel, Is.EqualTo(StressLevel.Warning));
            Assert.That(state.Set(70).CurrentLevel, Is.EqualTo(StressLevel.Warning));
            Assert.That(state.Add(1).CurrentLevel, Is.EqualTo(StressLevel.Strong));
            Assert.That(state.Set(100).CurrentLevel, Is.EqualTo(StressLevel.Fainted));
            Assert.That(state.Set(-100).Current, Is.Zero);
        }
    }
}
