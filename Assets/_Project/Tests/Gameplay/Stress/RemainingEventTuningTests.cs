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
        public void StalkingMovesAudioToOneEarAndRestoresItsAuthoredParent()
        {
            GameObject audioObject = new("StalkingEarAudioTest");
            AudioSource source = audioObject.AddComponent<AudioSource>();
            source.clip = AudioClip.Create("StalkingEarClip", 4410, 1, 44100, false);
            source.spatialBlend = 0.25f;
            source.panStereo = 0.4f;

            GameObject anchorRoot = new("EarAnchors");
            GameObject left = new("LeftEar");
            GameObject right = new("RightEar");
            left.transform.SetParent(anchorRoot.transform);
            right.transform.SetParent(anchorRoot.transform);

            StalkingAudioAnimation animation = audioObject.AddComponent<StalkingAudioAnimation>();
            SerializedObject settings = new(animation);
            settings.FindProperty("leftEarAnchor").objectReferenceValue = left.transform;
            settings.FindProperty("rightEarAnchor").objectReferenceValue = right.transform;
            settings.ApplyModifiedPropertiesWithoutUndo();

            animation.Play();

            Assert.That(
                source.transform.parent == left.transform || source.transform.parent == right.transform,
                Is.True);
            Assert.That(source.spatialBlend, Is.EqualTo(1f));
            Assert.That(source.panStereo, Is.Zero);

            animation.ResetToInitialState();

            Assert.That(source.transform.parent, Is.Null);
            Assert.That(source.transform.localPosition, Is.EqualTo(Vector3.zero));
            Assert.That(source.transform.localRotation, Is.EqualTo(Quaternion.identity));
            Assert.That(source.spatialBlend, Is.EqualTo(0.25f).Within(0.001f));
            Assert.That(source.panStereo, Is.EqualTo(0.4f).Within(0.001f));

            Object.DestroyImmediate(source.clip);
            Object.DestroyImmediate(audioObject);
            Object.DestroyImmediate(anchorRoot);
        }

        [Test]
        public void MainSceneWiresFleetingControllerWithoutStalkingEvent()
        {
            string scene = File.ReadAllText("Assets/Scenes/MainScene.unity");

            // Stalking-Event was removed from MainScene; the component stays only for prototype scenes.
            Assert.That(scene, Does.Not.Contain("Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.StalkingAudioAnimation"));
            Assert.That(scene, Does.Not.Contain("m_Name: Stalking-Event"));
            Assert.That(scene, Does.Contain("Assembly-CSharp::NightShiftJanitor.Gameplay.Stress.FleetingEntityAnimation"));
            Assert.That(scene, Does.Contain("presentationBehaviour: {fileID: 1281753255}"));
            Assert.That(scene, Does.Contain("presentationBehaviour: {fileID: 619412979}"));
            Assert.That(scene, Does.Not.Contain("m_Target: {fileID: 942363329}\n        m_TargetAssemblyTypeName: UnityEngine.GameObject, UnityEngine\n        m_MethodName: SetActive"));
        }
    }
}
