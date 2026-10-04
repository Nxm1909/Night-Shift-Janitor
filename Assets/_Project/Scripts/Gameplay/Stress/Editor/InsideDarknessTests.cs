using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.TimeShift;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class InsideDarknessTests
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
        }

        [Test]
        public void HasCandidatesRequiresAnAuthoredRegionAndTwoAffectedLights()
        {
            InsideDarknessAnimation animation = CreateAnimation(out AbnormalLightGroup group);
            SetField(group, "candidates", new List<AbnormalLightGroup.LightCandidate>
            {
                new() { light = CreateLight("A") },
                new() { light = CreateLight("B") }
            });

            var region = new InsideDarknessAnimation.DarknessRegion
            {
                stableId = "Room",
                bounds = new List<Bounds> { new(Vector3.zero, new Vector3(4f, 2f, 4f)) },
                lightGroups = new List<AbnormalLightGroup> { group },
                minimumAffectedLights = 2
            };
            SetField(animation, "darknessRegions", new List<InsideDarknessAnimation.DarknessRegion> { region });

            Assert.That(animation.HasCandidates(CreateContext(Vector3.zero)), Is.True);
            Assert.That(animation.HasCandidates(CreateContext(new Vector3(10f, 0f, 10f))), Is.False);
        }

        [Test]
        public void ProtectedLightsAreNotEligibleForDarkness()
        {
            InsideDarknessAnimation animation = CreateAnimation(out AbnormalLightGroup group);
            SetField(group, "candidates", new List<AbnormalLightGroup.LightCandidate>
            {
                new() { light = CreateLight("Protected"), protectedLight = true },
                new() { light = CreateLight("Other") }
            });
            var region = new InsideDarknessAnimation.DarknessRegion
            {
                bounds = new List<Bounds> { new(Vector3.zero, new Vector3(4f, 2f, 4f)) },
                lightGroups = new List<AbnormalLightGroup> { group },
                minimumAffectedLights = 2
            };
            SetField(animation, "darknessRegions", new List<InsideDarknessAnimation.DarknessRegion> { region });

            Assert.That(animation.HasCandidates(CreateContext(Vector3.zero)), Is.False);
        }

        [Test]
        public void ContainsAffectedPositionUsesTheSelectedRegion()
        {
            InsideDarknessAnimation animation = CreateAnimation(out _);
            var region = new InsideDarknessAnimation.DarknessRegion
            {
                bounds = new List<Bounds> { new(Vector3.zero, new Vector3(4f, 2f, 4f)) }
            };
            SetField(animation, "_lastRegion", region);

            Assert.That(animation.ContainsAffectedPosition(Vector3.zero), Is.True);
            Assert.That(animation.ContainsAffectedPosition(new Vector3(3f, 0f, 0f)), Is.False);
        }

        private InsideDarknessAnimation CreateAnimation(out AbnormalLightGroup group)
        {
            GameObject animationObject = CreateObject("Darkness");
            InsideDarknessAnimation animation = animationObject.AddComponent<InsideDarknessAnimation>();
            group = animationObject.AddComponent<AbnormalLightGroup>();
            return animation;
        }

        private Light CreateLight(string name)
        {
            GameObject lightObject = CreateObject(name);
            return lightObject.AddComponent<Light>();
        }

        private GameObject CreateObject(string name)
        {
            var gameObject = new GameObject(name);
            _objects.Add(gameObject);
            return gameObject;
        }

        private static AbnormalContext CreateContext(Vector3 position)
        {
            return new AbnormalContext(
                1,
                ShiftPhase.IN_PROGRESS,
                20f,
                0.5f,
                position,
                position,
                Vector3.forward,
                null,
                true,
                null,
                50,
                null);
        }

        private static void SetField(object target, string name, object value)
        {
            FieldInfo field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"Missing field {name}");
            field.SetValue(target, value);
        }
    }
}
