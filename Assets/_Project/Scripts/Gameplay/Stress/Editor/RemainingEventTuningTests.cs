using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class RemainingEventTuningTests
    {
        [Test]
        public void FleetingDefaultsShowImmediatelyAndResetHidesTheVisual()
        {
            GameObject root = new("FleetingTuningTest");
            GameObject visual = new("Visual");
            visual.SetActive(false);
            FleetingEntityAnimation animation = root.AddComponent<FleetingEntityAnimation>();
            SerializedObject settings = new(animation);
            settings.FindProperty("visualTarget").objectReferenceValue = visual;
            settings.ApplyModifiedPropertiesWithoutUndo();

            Assert.That(animation.AppearanceDelay, Is.Zero);
            Assert.That(animation.VisibleDuration, Is.Zero);
            animation.Play();
            Assert.That(visual.activeSelf, Is.True);

            animation.ResetToInitialState();
            Assert.That(visual.activeSelf, Is.False);
            Object.DestroyImmediate(root);
            Object.DestroyImmediate(visual);
        }

        [Test]
        public void StalkingDefaultsPreserveTheExistingImmediateAudioValues()
        {
            GameObject audioObject = new("StalkingTuningTest");
            audioObject.AddComponent<AudioSource>();
            StalkingAudioAnimation animation = audioObject.AddComponent<StalkingAudioAnimation>();

            Assert.That(animation.Volume, Is.EqualTo(1f));
            Assert.That(animation.Pitch, Is.EqualTo(1f));
            Assert.That(animation.FadeInDuration, Is.Zero);
            Assert.That(animation.FadeOutDuration, Is.Zero);
            Object.DestroyImmediate(audioObject);
        }

        [Test]
        public void SampleSceneWiresSceneLocalStalkingAndFleetingControllers()
        {
            string scene = File.ReadAllText("Assets/Scenes/SampleScene.unity");

            Assert.That(scene, Does.Contain("Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.StalkingAudioAnimation"));
            Assert.That(scene, Does.Contain("Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.FleetingEntityAnimation"));
            Assert.That(scene, Does.Contain("m_MethodName: ResetToInitialState"));
            Assert.That(scene, Does.Not.Contain("m_Target: {fileID: 942363329}\n        m_TargetAssemblyTypeName: UnityEngine.GameObject, UnityEngine\n        m_MethodName: SetActive"));
        }
    }
}
