using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class LightRandomnessTests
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
        public void LightGroupPreparesAThreeLightSubsetAndSamplesPatterns()
        {
            GameObject eventObject = CreateObject("Light Flicker Event");
            LightFlickerAnimation animation = eventObject.AddComponent<LightFlickerAnimation>();
            AbnormalLightGroup group = eventObject.AddComponent<AbnormalLightGroup>();
            var candidates = new List<AbnormalLightGroup.LightCandidate>();
            for (int index = 0; index < 3; index++)
            {
                Light light = CreateLight($"CeilingLight-{index}", new Vector3(index * 2f + 2f, 0f, 0f));
                candidates.Add(new AbnormalLightGroup.LightCandidate { light = light });
            }

            Set(group, "candidates", candidates);
            Set(animation, "lightGroups", new List<AbnormalLightGroup> { group });
            Set(animation, "minimumAffectedLights", 3);
            Set(animation, "maximumAffectedLights", 3);

            var patterns = new HashSet<string>();
            for (int seed = 0; seed < 12; seed++)
            {
                Assert.That(animation.TryPrepare(default, new System.Random(seed)), Is.True);
                FieldInfo preparedLights = typeof(LightFlickerAnimation).GetField(
                    "_preparedLights", BindingFlags.Instance | BindingFlags.NonPublic);
                FieldInfo preparedPattern = typeof(LightFlickerAnimation).GetField(
                    "_preparedPattern", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(preparedLights.GetValue(animation), Is.Not.Null);
                patterns.Add(preparedPattern.GetValue(animation).ToString());
                animation.ClearPreparedState();
            }

            Assert.That(patterns.Count, Is.GreaterThanOrEqualTo(2));
        }

        [Test]
        public void ProtectedLightsAreExcludedFromPreparedSubset()
        {
            GameObject eventObject = CreateObject("Light Flicker Event");
            LightFlickerAnimation animation = eventObject.AddComponent<LightFlickerAnimation>();
            AbnormalLightGroup group = eventObject.AddComponent<AbnormalLightGroup>();
            Light protectedLight = CreateLight("ProtectedLight", new Vector3(2f, 0f, 0f));
            Light allowedLight = CreateLight("AllowedLight", new Vector3(4f, 0f, 0f));
            Set(group, "candidates", new List<AbnormalLightGroup.LightCandidate>
            {
                new() { light = protectedLight, protectedLight = true },
                new() { light = allowedLight }
            });
            Set(animation, "lightGroups", new List<AbnormalLightGroup> { group });
            Set(animation, "minimumAffectedLights", 1);
            Set(animation, "maximumAffectedLights", 1);

            Assert.That(animation.TryPrepare(default, new System.Random(11)), Is.True);
            FieldInfo preparedLights = typeof(LightFlickerAnimation).GetField(
                "_preparedLights", BindingFlags.Instance | BindingFlags.NonPublic);
            var prepared = (System.Collections.ICollection)preparedLights.GetValue(animation);
            Assert.That(prepared.Count, Is.EqualTo(1));
            animation.ClearPreparedState();
            Assert.That(protectedLight.enabled, Is.False);
            Assert.That(allowedLight.enabled, Is.False);
        }

        private Light CreateLight(string objectName, Vector3 position)
        {
            GameObject gameObject = CreateObject(objectName);
            gameObject.transform.position = position;
            Light light = gameObject.AddComponent<Light>();
            light.enabled = false;
            return light;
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
