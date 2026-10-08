using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class AbnormalPreparationTests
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
        public void PreparedActivationAbortsWithoutCandidateAndDoesNotCount()
        {
            GameObject eventObject = CreateObject("Prepared Event");
            FleetingEntityAnimation presentation = eventObject.AddComponent<FleetingEntityAnimation>();
            AbnormalEvent abnormalEvent = eventObject.AddComponent<AbnormalEvent>();
            Set(abnormalEvent, "presentationBehaviour", presentation);
            Set(abnormalEvent, "requirePosition", false);

            Assert.That(abnormalEvent.TryActivate(null, default, new System.Random(1)), Is.False);
            Assert.That(abnormalEvent.ActivationCount, Is.EqualTo(0));
            Assert.That(abnormalEvent.IsActive, Is.False);
        }

        [Test]
        public void PreparedActivationResetsAndReleasesLockAfterStop()
        {
            GameObject eventObject = CreateObject("Prepared Event");
            GameObject visualObject = CreateObject("Visual");
            FleetingEntityAnimation presentation = eventObject.AddComponent<FleetingEntityAnimation>();
            AbnormalEvent abnormalEvent = eventObject.AddComponent<AbnormalEvent>();
            Set(presentation, "visualTarget", visualObject);
            Set(abnormalEvent, "presentationBehaviour", presentation);
            Set(abnormalEvent, "requirePosition", false);
            Set(abnormalEvent, "activeDuration", 1f);

            Assert.That(abnormalEvent.TryActivate(null, default, new System.Random(1)), Is.True);
            Assert.That(abnormalEvent.IsActive, Is.True);

            abnormalEvent.Stop();

            Assert.That(abnormalEvent.IsActive, Is.False);
            Assert.That(abnormalEvent.IsResetComplete, Is.True);
            Assert.That(visualObject.activeSelf, Is.False);
        }

        private GameObject CreateObject(string objectName)
        {
            GameObject gameObject = new(objectName);
            _objects.Add(gameObject);
            return gameObject;
        }

        private static void Set(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"Missing field {fieldName}");
            field.SetValue(target, value);
        }
    }
}
