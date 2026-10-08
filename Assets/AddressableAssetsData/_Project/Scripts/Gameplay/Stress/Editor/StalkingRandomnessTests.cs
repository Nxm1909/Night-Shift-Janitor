using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class StalkingRandomnessTests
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
                    Object.DestroyImmediate(clip);
                }
            }

            foreach (GameObject gameObject in _objects)
            {
                if (gameObject != null)
                {
                    Object.DestroyImmediate(gameObject);
                }
            }

            _clips.Clear();
            _objects.Clear();
        }

        [Test]
        public void SeededPreparationIsDeterministicAndStaysWithinInspectorBounds()
        {
            StalkingAudioAnimation animation = CreateAnimation(out _, out _, out _);
            AudioClip clip = CreateClip("Breathing");
            Set(animation, "clipPool", new List<AudioClip> { clip });
            Set(animation, "volumeMinimum", 0.85f);
            Set(animation, "volumeMaximum", 1f);
            Set(animation, "pitchMinimum", 0.95f);
            Set(animation, "pitchMaximum", 1.05f);
            Set(animation, "playbackDelayMinimum", 0.2f);
            Set(animation, "playbackDelayMaximum", 0.8f);

            Assert.That(animation.TryPrepare(default, new System.Random(12345)), Is.True);
            string firstEar = animation.PreparedEar;
            float firstVolume = animation.PreparedVolume;
            float firstPitch = animation.PreparedPitch;
            float firstDelay = animation.PreparedDelay;
            animation.ClearPreparedState();

            Assert.That(animation.TryPrepare(default, new System.Random(12345)), Is.True);
            Assert.That(animation.PreparedEar, Is.EqualTo(firstEar));
            Assert.That(animation.PreparedVolume, Is.EqualTo(firstVolume));
            Assert.That(animation.PreparedPitch, Is.EqualTo(firstPitch));
            Assert.That(animation.PreparedDelay, Is.EqualTo(firstDelay));
            Assert.That(animation.PreparedVolume, Is.InRange(0.85f, 1f));
            Assert.That(animation.PreparedPitch, Is.InRange(0.95f, 1.05f));
            Assert.That(animation.PreparedDelay, Is.InRange(0.2f, 0.8f));
        }

        [Test]
        public void EmptyClipPoolFallsBackToAuthoredAudioSourceClip()
        {
            StalkingAudioAnimation animation = CreateAnimation(out AudioSource source, out _, out _);
            AudioClip clip = CreateClip("AuthoredClip");
            source.clip = clip;
            Set(animation, "clipPool", new List<AudioClip>());

            Assert.That(animation.HasCandidates(default), Is.True);
            Assert.That(animation.TryPrepare(default, new System.Random(7)), Is.True);
            Assert.That(animation.PreparedClip, Is.SameAs(clip));
        }

        [Test]
        public void MissingClipOrEarAnchorAbortsGameplayPreparation()
        {
            StalkingAudioAnimation animation = CreateAnimation(out _, out _, out _);
            LogAssert.Expect(
                LogType.Error,
                "StalkingAudioAnimation needs an AudioSource with a clip (or clip pool) and distinct left/right ear anchors.");
            Assert.That(animation.HasCandidates(default), Is.False);
        }

        private StalkingAudioAnimation CreateAnimation(
            out AudioSource source,
            out Transform left,
            out Transform right)
        {
            GameObject audioObject = CreateObject("StalkingAudio");
            source = audioObject.AddComponent<AudioSource>();
            StalkingAudioAnimation animation = audioObject.AddComponent<StalkingAudioAnimation>();

            GameObject leftObject = CreateObject("LeftEar");
            GameObject rightObject = CreateObject("RightEar");
            left = leftObject.transform;
            right = rightObject.transform;
            Set(animation, "leftEarAnchor", left);
            Set(animation, "rightEarAnchor", right);
            return animation;
        }

        private AudioClip CreateClip(string clipName)
        {
            AudioClip clip = AudioClip.Create(clipName, 4410, 1, 44100, false);
            _clips.Add(clip);
            return clip;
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
