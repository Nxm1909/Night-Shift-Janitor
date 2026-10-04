using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NightShiftJanitor.Gameplay.TimeShift;
using NUnit.Framework;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    /// <summary>
    /// Small deterministic production-path samples. These are acceptance fixtures, not a runtime statistics system.
    /// </summary>
    public sealed class AbnormalRandomnessSamplingTests
    {
        private readonly List<GameObject> _objects = new();
        private readonly List<AudioClip> _clips = new();

        [TearDown]
        public void TearDown()
        {
            foreach (AudioClip clip in _clips)
            {
                if (clip != null)
                {
                    UnityEngine.Object.DestroyImmediate(clip);
                }
            }

            foreach (GameObject gameObject in _objects)
            {
                if (gameObject != null)
                {
                    UnityEngine.Object.DestroyImmediate(gameObject);
                }
            }

            _objects.Clear();
            _clips.Clear();
        }

        [Test]
        public void SchedulerNoEventSamplingMatchesConfiguredChance()
        {
            const int sampleCount = 10000;
            int noEvents = 0;
            var random = new System.Random(20261004);
            for (int index = 0; index < sampleCount; index++)
            {
                if (AbnormalRandomSelection.RollNoEvent(random, 0.35f))
                {
                    noEvents++;
                }
            }

            float ratio = noEvents / (float)sampleCount;
            Assert.That(ratio, Is.InRange(0.33f, 0.37f));
        }

        [Test]
        public void WeightedSamplingMatchesConfiguredRelativeWeights()
        {
            const int sampleCount = 10000;
            var candidates = new[] { "Weight1", "Weight2", "Weight3" };
            var counts = new Dictionary<string, int>
            {
                [candidates[0]] = 0,
                [candidates[1]] = 0,
                [candidates[2]] = 0
            };
            var random = new System.Random(20261004);
            for (int index = 0; index < sampleCount; index++)
            {
                string selected = AbnormalRandomSelection.ChooseWeighted(
                    candidates,
                    candidate => candidate == candidates[0] ? 1f : candidate == candidates[1] ? 2f : 3f,
                    random);
                counts[selected]++;
            }

            Assert.That(counts[candidates[0]] / (float)sampleCount, Is.InRange(0.136f, 0.197f));
            Assert.That(counts[candidates[1]] / (float)sampleCount, Is.InRange(0.303f, 0.363f));
            Assert.That(counts[candidates[2]] / (float)sampleCount, Is.InRange(0.47f, 0.53f));
        }

        [Test]
        public void EventHistoryPenaltyReducesImmediateRepetitionWithoutBanningIt()
        {
            AbnormalEvent[] events =
            {
                CreateEvent("Event-A", "A"),
                CreateEvent("Event-B", "B"),
                CreateEvent("Event-C", "C")
            };
            int baselineRepeats = CountRepeats(events, useHistory: false, 7001);
            int penalizedRepeats = CountRepeats(events, useHistory: true, 7001);

            Assert.That(penalizedRepeats, Is.GreaterThan(0), "Soft penalties must not hard-ban repeats.");
            Assert.That(penalizedRepeats, Is.LessThan(baselineRepeats * 0.7f));
        }

        [Test]
        public void MovingTableSamplingReachesEveryAuthoredGroupAndVariant()
        {
            MovingTableAnimation animation = CreateMovingTableFixture(out Transform[] targets);
            var groups = new HashSet<string>();
            var variants = new HashSet<string>();
            FieldInfo preparedParts = typeof(MovingTableAnimation).GetField(
                "_preparedParts", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo preparedVariant = typeof(MovingTableAnimation).GetField(
                "_preparedVariant", BindingFlags.Instance | BindingFlags.NonPublic);

            for (int seed = 0; seed < 1000; seed++)
            {
                Assert.That(animation.TryPrepare(CreateContext(Vector3.zero), new System.Random(seed)), Is.True);
                Transform[] selected = (Transform[])preparedParts.GetValue(animation);
                Assert.That(selected, Has.Length.EqualTo(1));
                groups.Add(selected[0].name);
                variants.Add(preparedVariant.GetValue(animation).ToString());
                animation.ClearPreparedState();
            }

            Assert.That(groups, Is.EquivalentTo(new[] { targets[0].name, targets[1].name, targets[2].name }));
            Assert.That(variants, Is.SupersetOf(new[] { "Slide", "Rotate", "LiftHover" }));
        }

        [Test]
        public void MovingTableUnsafeFixtureAlwaysAbortsBeforeExecution()
        {
            GameObject eventObject = CreateObject("Unsafe Moving Table Event");
            MovingTableAnimation animation = eventObject.AddComponent<MovingTableAnimation>();
            GameObject target = CreateFurniture("UnsafeTarget", new Vector3(3f, 0f, 0f));
            CreateFurniture("BlockingFurniture", target.transform.position);
            SetFurnitureGroups(animation, target.transform);
            Physics.SyncTransforms();

            for (int seed = 0; seed < 20; seed++)
            {
                Assert.That(animation.TryPrepare(CreateContext(Vector3.zero), new System.Random(seed)), Is.False);
                animation.ClearPreparedState();
            }
        }

        [Test]
        public void LightSamplingVariesGroupQuantityAndPattern()
        {
            LightFlickerAnimation animation = CreateLightFixture(out List<AbnormalLightGroup> groups);
            FieldInfo preparedGroup = typeof(LightFlickerAnimation).GetField(
                "_reservedGroup", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo preparedPattern = typeof(LightFlickerAnimation).GetField(
                "_preparedPattern", BindingFlags.Instance | BindingFlags.NonPublic);
            FieldInfo preparedCandidates = typeof(LightFlickerAnimation).GetField(
                "_preparedCandidates", BindingFlags.Instance | BindingFlags.NonPublic);
            var selectedGroups = new HashSet<string>();
            var patterns = new HashSet<string>();
            var quantities = new HashSet<int>();

            for (int seed = 0; seed < 1000; seed++)
            {
                Assert.That(animation.TryPrepare(CreateContext(Vector3.zero), new System.Random(seed)), Is.True);
                selectedGroups.Add(((AbnormalLightGroup)preparedGroup.GetValue(animation)).StableId);
                patterns.Add(preparedPattern.GetValue(animation).ToString());
                quantities.Add(((ICollection)preparedCandidates.GetValue(animation)).Count);
                animation.ClearPreparedState();
            }

            Assert.That(selectedGroups, Is.EquivalentTo(new[] { groups[0].StableId, groups[1].StableId }));
            Assert.That(patterns, Is.SupersetOf(new[] { "UnevenFlicker", "Cascade", "BlackoutBeat" }));
            Assert.That(quantities, Is.SupersetOf(new[] { 1, 2, 3 }));
        }

        [Test]
        public void StalkingSamplingUsesBothEarsAndSoftensImmediateRepeats()
        {
            StalkingAudioAnimation animation = CreateStalkingFixture();
            var ears = new Dictionary<string, int> { ["Left"] = 0, ["Right"] = 0 };
            int repeats = 0;
            string previous = null;
            for (int seed = 0; seed < 1000; seed++)
            {
                Assert.That(animation.TryPrepare(default, new System.Random(seed)), Is.True);
                string prepared = animation.PreparedEar;
                ears[prepared]++;
                if (prepared == previous)
                {
                    repeats++;
                }

                previous = prepared;
                Assert.That(animation.TryPlayPrepared(), Is.True);
                animation.ResetToInitialState();
            }

            Assert.That(ears["Left"], Is.GreaterThan(0));
            Assert.That(ears["Right"], Is.GreaterThan(0));
            Assert.That(repeats, Is.LessThan(300));
        }

        private int CountRepeats(AbnormalEvent[] events, bool useHistory, int seed)
        {
            var history = new AbnormalSelectionHistory();
            var random = new System.Random(seed);
            AbnormalEvent previous = null;
            int repeats = 0;
            for (int index = 0; index < 5000; index++)
            {
                AbnormalEvent selected = AbnormalRandomSelection.ChooseWeighted(
                    events,
                    candidate => useHistory
                        ? history.GetMultiplier(candidate, 3, 0.2f, 0.5f, 0.5f)
                        : 1f,
                    random);
                if (selected == previous)
                {
                    repeats++;
                }

                previous = selected;
                if (useHistory)
                {
                    history.Record(selected, 3);
                }
            }

            return repeats;
        }

        private MovingTableAnimation CreateMovingTableFixture(out Transform[] targets)
        {
            GameObject eventObject = CreateObject("Moving Table Sampling Event");
            MovingTableAnimation animation = eventObject.AddComponent<MovingTableAnimation>();
            targets = new Transform[3];
            for (int index = 0; index < targets.Length; index++)
            {
                targets[index] = CreateFurniture($"Furniture-{index}", new Vector3(3f, 0f, index * 5f)).transform;
            }

            Type groupType = typeof(MovingTableAnimation).GetNestedType("FurnitureGroup", BindingFlags.NonPublic);
            Type memberType = typeof(MovingTableAnimation).GetNestedType("FurnitureMember", BindingFlags.NonPublic);
            IList groupList = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(groupType));
            foreach (Transform target in targets)
            {
                IList members = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(memberType));
                object member = Activator.CreateInstance(memberType);
                Set(member, "target", target);
                members.Add(member);
                object group = Activator.CreateInstance(groupType);
                Set(group, "stableId", target.name);
                Set(group, "members", members);
                Set(group, "minimumTargetCount", 1);
                Set(group, "maximumTargetCount", 1);
                Set(group, "slideDirections", new List<Vector3> { Vector3.right });
                groupList.Add(group);
            }

            Set(animation, "furnitureGroups", groupList);
            return animation;
        }

        private LightFlickerAnimation CreateLightFixture(out List<AbnormalLightGroup> groups)
        {
            GameObject eventObject = CreateObject("Light Sampling Event");
            LightFlickerAnimation animation = eventObject.AddComponent<LightFlickerAnimation>();
            groups = new List<AbnormalLightGroup>();
            for (int groupIndex = 0; groupIndex < 2; groupIndex++)
            {
                GameObject groupObject = CreateObject($"LightGroup-{groupIndex}");
                AbnormalLightGroup group = groupObject.AddComponent<AbnormalLightGroup>();
                Set(group, "stableId", $"Group-{groupIndex}");
                var candidates = new List<AbnormalLightGroup.LightCandidate>();
                for (int lightIndex = 0; lightIndex < 3; lightIndex++)
                {
                    GameObject lightObject = CreateObject($"Light-{groupIndex}-{lightIndex}");
                    lightObject.transform.position = new Vector3(2f + lightIndex, 0f, groupIndex * 5f);
                    Light light = lightObject.AddComponent<Light>();
                    candidates.Add(new AbnormalLightGroup.LightCandidate { light = light });
                }

                Set(group, "candidates", candidates);
                groups.Add(group);
            }

            Set(animation, "lightGroups", groups);
            Set(animation, "minimumAffectedLights", 1);
            Set(animation, "maximumAffectedLights", 3);
            return animation;
        }

        private StalkingAudioAnimation CreateStalkingFixture()
        {
            GameObject audioObject = CreateObject("Stalking Sampling Event");
            AudioSource source = audioObject.AddComponent<AudioSource>();
            AudioClip clip = AudioClip.Create("StalkingSample", 4410, 1, 44100, false);
            _clips.Add(clip);
            source.clip = clip;
            GameObject leftObject = CreateObject("Left Ear");
            GameObject rightObject = CreateObject("Right Ear");
            StalkingAudioAnimation animation = audioObject.AddComponent<StalkingAudioAnimation>();
            Set(animation, "leftEarAnchor", leftObject.transform);
            Set(animation, "rightEarAnchor", rightObject.transform);
            Set(animation, "playbackDelayMinimum", 0f);
            Set(animation, "playbackDelayMaximum", 0f);
            return animation;
        }

        private AbnormalEvent CreateEvent(string name, string family)
        {
            AbnormalEvent abnormalEvent = CreateObject(name).AddComponent<AbnormalEvent>();
            Set(abnormalEvent, "repetitionFamily", family);
            return abnormalEvent;
        }

        private GameObject CreateFurniture(string name, Vector3 position)
        {
            GameObject furniture = GameObject.CreatePrimitive(PrimitiveType.Cube);
            furniture.name = name;
            furniture.transform.position = position;
            _objects.Add(furniture);
            return furniture;
        }

        private GameObject CreateObject(string name)
        {
            GameObject gameObject = new(name);
            _objects.Add(gameObject);
            return gameObject;
        }

        private static AbnormalContext CreateContext(Vector3 playerPosition)
        {
            return new AbnormalContext(
                1,
                ShiftPhase.IN_PROGRESS,
                21.5f,
                0.5f,
                playerPosition,
                Vector3.zero,
                Vector3.forward,
                null,
                true,
                null,
                60,
                null);
        }

        private static void Set(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"Missing field {fieldName}");
            field.SetValue(target, value);
        }

        private static void SetFurnitureGroups(MovingTableAnimation animation, Transform target)
        {
            Type groupType = typeof(MovingTableAnimation).GetNestedType("FurnitureGroup", BindingFlags.NonPublic);
            Type memberType = typeof(MovingTableAnimation).GetNestedType("FurnitureMember", BindingFlags.NonPublic);
            IList members = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(memberType));
            object member = Activator.CreateInstance(memberType);
            Set(member, "target", target);
            members.Add(member);
            object group = Activator.CreateInstance(groupType);
            Set(group, "members", members);
            Set(group, "minimumTargetCount", 1);
            Set(group, "maximumTargetCount", 1);
            Set(group, "slideDirections", new List<Vector3> { Vector3.right });
            IList groups = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(groupType));
            groups.Add(group);
            Set(animation, "furnitureGroups", groups);
        }
    }
}
