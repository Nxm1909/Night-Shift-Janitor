using System.Collections.Generic;
using System.Reflection;
using NightShiftJanitor.Gameplay.Stress;
using NUnit.Framework;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class AbnormalRandomnessTests
    {
        private readonly List<GameObject> _objects = new();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject gameObject in _objects)
            {
                if (gameObject != null)
                {
                    Object.DestroyImmediate(gameObject);
                }
            }

            _objects.Clear();
        }

        [Test]
        public void FixedSeedProducesTheSameWeightedSequence()
        {
            var candidates = new[] { "A", "B", "C" };
            var first = new System.Random(12345);
            var second = new System.Random(12345);

            for (int index = 0; index < 20; index++)
            {
                string left = AbnormalRandomSelection.ChooseWeighted(candidates, _ => 1f, first);
                string right = AbnormalRandomSelection.ChooseWeighted(candidates, _ => 1f, second);
                Assert.That(left, Is.EqualTo(right));
            }
        }

        [Test]
        public void NoEventChanceHonorsZeroAndOneBoundaries()
        {
            Assert.That(AbnormalRandomSelection.RollNoEvent(new System.Random(1), 0f), Is.False);
            Assert.That(AbnormalRandomSelection.RollNoEvent(new System.Random(1), 1f), Is.True);
        }

        [Test]
        public void HistorySoftensLastRecentAndFamilyRepetition()
        {
            AbnormalEvent first = CreateEvent("First", "Lighting");
            AbnormalEvent second = CreateEvent("Second", "Lighting");
            AbnormalEvent third = CreateEvent("Third", "Furniture");
            var history = new AbnormalSelectionHistory();
            history.Record(first, 3);
            history.Record(second, 3);

            Assert.That(history.GetMultiplier(second, 3, 0.2f, 0.5f, 0.5f), Is.EqualTo(0.2f));
            Assert.That(history.GetMultiplier(first, 3, 0.2f, 0.5f, 0.5f), Is.EqualTo(0.5f));
            Assert.That(history.GetMultiplier(CreateEvent("Other", "Lighting"), 3, 0.2f, 0.5f, 0.5f), Is.EqualTo(0.5f));
            Assert.That(history.GetMultiplier(third, 3, 0.2f, 0.5f, 0.5f), Is.EqualTo(1f));
        }

        private AbnormalEvent CreateEvent(string name, string family)
        {
            GameObject gameObject = new(name);
            _objects.Add(gameObject);
            AbnormalEvent abnormalEvent = gameObject.AddComponent<AbnormalEvent>();
            FieldInfo field = typeof(AbnormalEvent).GetField(
                "repetitionFamily",
                BindingFlags.Instance | BindingFlags.NonPublic);
            field.SetValue(abnormalEvent, family);
            return abnormalEvent;
        }
    }
}
