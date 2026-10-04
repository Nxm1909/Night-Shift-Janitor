using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace NightShiftJanitor.Gameplay.Stress.Editor
{
    public sealed class AbnormalEventSfxPlayModeTests
    {
        private GameObject _eventObject;
        private AudioClip _activationClip;
        private AudioClip _originalClip;
        private AudioListener _testListener;

        [UnityTest]
        public IEnumerator OneShotSfxUsesConfiguredVolumeAndRestoresAudioSourceAfterFade()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            CreateEvent(loopSfx: false);

            Assert.That(_event.TryActivate(null), Is.True);
            Assert.That(_source.isPlaying, Is.True);
            Assert.That(_source.clip, Is.SameAs(_activationClip));
            Assert.That(_source.loop, Is.False);
            Assert.That(_source.volume, Is.EqualTo(0.4f).Within(0.001f));
            Assert.That(_source.spatialBlend, Is.EqualTo(0.25f));

            _event.Stop();
            float cleanupDeadline = Time.realtimeSinceStartup + 1f;
            while ((_source.isPlaying || _source.clip != _originalClip)
                   && Time.realtimeSinceStartup < cleanupDeadline)
            {
                yield return null;
            }

            Assert.That(_source.isPlaying, Is.False);
            Assert.That(_source.clip, Is.SameAs(_originalClip));
            Assert.That(_source.volume, Is.EqualTo(0.8f).Within(0.001f));
            Assert.That(_source.loop, Is.True);
            Assert.That(_source.spatialBlend, Is.EqualTo(0.25f).Within(0.001f));

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator LoopSfxContinuesUntilEventStopsThenFadesOut()
        {
            yield return new EnterPlayMode();
            Time.timeScale = 1f;
            CreateEvent(loopSfx: true);

            Assert.That(_event.TryActivate(null), Is.True);
            yield return new WaitForSecondsRealtime(0.25f);
            Assert.That(_source.isPlaying, Is.True);
            Assert.That(_source.loop, Is.True);

            _event.Stop();
            float cleanupDeadline = Time.realtimeSinceStartup + 1f;
            while ((_source.isPlaying || _source.clip != _originalClip)
                   && Time.realtimeSinceStartup < cleanupDeadline)
            {
                yield return null;
            }

            Assert.That(_source.isPlaying, Is.False);
            Assert.That(_source.volume, Is.EqualTo(0.8f).Within(0.001f));

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator MissingAudioSourceReportsConfigurationErrorButStillActivatesEvent()
        {
            yield return new EnterPlayMode();

            _eventObject = new GameObject("Abnormal Event Missing SFX Source Test");
            LightFlickerAnimation presentation = _eventObject.AddComponent<LightFlickerAnimation>();
            _event = _eventObject.AddComponent<AbnormalEvent>();
            _activationClip = AudioClip.Create("Activation", 4410, 1, 44100, false);
            Set(_event, "requirePosition", false);
            Set(_event, "presentationBehaviour", presentation);
            Set(_event, "activationSfx", _activationClip);

            LogAssert.Expect(
                LogType.Error,
                "[AbnormalEvent] 'Abnormal Event Missing SFX Source Test' has an Activation SFX but no AudioSource.");
            Assert.That(_event.TryActivate(null), Is.True);
            Assert.That(_event.IsActive, Is.True);

            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator DisableStopsLoopImmediatelyAndRestoresAudioSource()
        {
            yield return new EnterPlayMode();
            CreateEvent(loopSfx: true);

            Assert.That(_event.TryActivate(null), Is.True);
            Assert.That(_source.isPlaying, Is.True);

            _eventObject.SetActive(false);

            Assert.That(_source.isPlaying, Is.False);
            Assert.That(_source.clip, Is.SameAs(_originalClip));
            Assert.That(_source.volume, Is.EqualTo(0.8f).Within(0.001f));
            Assert.That(_source.loop, Is.True);

            yield return new ExitPlayMode();
        }

        private AbnormalEvent _event;
        private AudioSource _source;

        private void CreateEvent(bool loopSfx)
        {
            _eventObject = new GameObject("Abnormal Event SFX Test");
            _source = _eventObject.AddComponent<AudioSource>();
            if (Object.FindFirstObjectByType<AudioListener>() == null)
            {
                _testListener = _eventObject.AddComponent<AudioListener>();
            }
            _source.playOnAwake = false;
            _source.volume = 0.8f;
            _source.loop = true;
            _source.spatialBlend = 0.25f;

            _originalClip = AudioClip.Create("Original", 44100, 1, 44100, false);
            _activationClip = AudioClip.Create("Activation", 4410, 1, 44100, false);
            _source.clip = _originalClip;

            LightFlickerAnimation presentation = _eventObject.AddComponent<LightFlickerAnimation>();
            _event = _eventObject.AddComponent<AbnormalEvent>();
            Set(_event, "requirePosition", false);
            Set(_event, "presentationBehaviour", presentation);
            Set(_event, "eventAudioSource", _source);
            Set(_event, "activationSfx", _activationClip);
            Set(_event, "sfxVolume", 0.5f);
            Set(_event, "loopSfxWhileActive", loopSfx);
            Set(_event, "sfxFadeOutSeconds", 0.05f);
        }

        private static void Set(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"Missing field {fieldName}");
            field.SetValue(target, value);
        }

        [TearDown]
        public void TearDown()
        {
            if (_eventObject != null)
            {
                Object.DestroyImmediate(_eventObject);
            }

            if (_activationClip != null)
            {
                Object.DestroyImmediate(_activationClip);
            }

            if (_originalClip != null)
            {
                Object.DestroyImmediate(_originalClip);
            }

            _eventObject = null;
            _activationClip = null;
            _originalClip = null;
            _source = null;
            _event = null;
            _testListener = null;
        }
    }
}
