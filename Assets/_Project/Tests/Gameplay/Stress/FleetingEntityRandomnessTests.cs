using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using NightShiftJanitor.Gameplay.TimeShift;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class FleetingEntityRandomnessTests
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
        public void AuthoredCandidateMustPassDistanceAndPeripheralContext()
        {
            FleetingEntityAnimation animation = CreateAnimation();
            Transform anchor = CreateObject("PeripheralAnchor").transform;
            anchor.position = new Vector3(3f, 0f, 3f);
            var candidate = new FleetingEntityAnimation.SpawnCandidate
            {
                stableId = "A",
                anchor = anchor,
                minimumDistance = 2f,
                maximumDistance = 6f,
                visibilityMode = FleetingEntityAnimation.VisibilityMode.PeripheralGlimpse
            };
            SetField(animation, "spawnCandidates", new List<FleetingEntityAnimation.SpawnCandidate> { candidate });

            Assert.That(animation.HasCandidates(CreateContext(Vector3.zero)), Is.True);
            Assert.That(animation.HasCandidates(CreateContext(new Vector3(20f, 0f, 20f))), Is.False);
        }

        [Test]
        public void TryPrepareSelectsOnlyAuthoredCandidatesAndCanVaryAcrossSeeds()
        {
            FleetingEntityAnimation animation = CreateAnimation();
            var candidates = new List<FleetingEntityAnimation.SpawnCandidate>();
            for (int index = 0; index < 3; index++)
            {
                Transform anchor = CreateObject($"Anchor{index}").transform;
                anchor.position = new Vector3(2f + index, 0f, 3f + index);
                candidates.Add(new FleetingEntityAnimation.SpawnCandidate
                {
                    stableId = $"Candidate-{index}",
                    anchor = anchor,
                    minimumDistance = 1f,
                    maximumDistance = 10f,
                    visibilityMode = index % 2 == 0
                        ? FleetingEntityAnimation.VisibilityMode.PeripheralGlimpse
                        : FleetingEntityAnimation.VisibilityMode.PartiallyOccluded,
                    occludedSample = index % 2 == 0 ? null : anchor
                });
            }

            // The partially-occluded fixture intentionally has no blocker, so it is
            // excluded; the two peripheral candidates remain valid and selectable.
            SetField(animation, "spawnCandidates", candidates);
            var selectedIds = new HashSet<string>();
            for (int seed = 1; seed <= 12; seed++)
            {
                if (!animation.TryPrepare(CreateContext(Vector3.zero), new System.Random(seed)))
                {
                    continue;
                }

                selectedIds.Add(animation.PreparedCandidate.stableId);
                animation.ClearPreparedState();
            }

            Assert.That(selectedIds.Count, Is.GreaterThanOrEqualTo(2));
        }

        [Test]
        public void MissingAnchorIsAValidPreparationFailure()
        {
            FleetingEntityAnimation animation = CreateAnimation();
            SetField(
                animation,
                "spawnCandidates",
                new List<FleetingEntityAnimation.SpawnCandidate>
                {
                    new() { stableId = "Missing", anchor = null }
                });

            Assert.That(animation.HasCandidates(CreateContext(Vector3.zero)), Is.False);
            Assert.That(animation.TryPrepare(CreateContext(Vector3.zero), new System.Random(1)), Is.False);
        }

        private FleetingEntityAnimation CreateAnimation()
        {
            GameObject root = CreateObject("FleetingEntity");
            GameObject visual = CreateObject("Visual");
            visual.SetActive(false);
            var animation = root.AddComponent<FleetingEntityAnimation>();
            SetField(animation, "visualTarget", visual);
            return animation;
        }

        private GameObject CreateObject(string name)
        {
            var gameObject = new GameObject(name);
            _objects.Add(gameObject);
            return gameObject;
        }

        private static AbnormalContext CreateContext(Vector3 playerPosition)
        {
            return new AbnormalContext(
                1,
                ShiftPhase.IN_PROGRESS,
                20f,
                0.5f,
                playerPosition,
                Vector3.zero,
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
