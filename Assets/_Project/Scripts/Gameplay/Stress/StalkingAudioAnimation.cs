using System.Collections;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Scene-local audio response for the Stalking trigger.
    /// </summary>
    public sealed class StalkingAudioAnimation : MonoBehaviour, ITriggerEventAnimation
    {
        [SerializeField] private AudioSource targetAudio;
        [SerializeField, Range(0f, 1f)] private float volume = 1f;
        [SerializeField, Range(-3f, 3f)] private float pitch = 1f;
        [SerializeField, Min(0f)] private float fadeInDuration;
        [SerializeField, Min(0f)] private float fadeOutDuration;

        private Coroutine _fadeRoutine;

        public AudioSource TargetAudio => targetAudio;
        public float Volume => Mathf.Clamp01(volume);
        public float Pitch => Mathf.Clamp(pitch, -3f, 3f);
        public float FadeInDuration => Mathf.Max(0f, fadeInDuration);
        public float FadeOutDuration => Mathf.Max(0f, fadeOutDuration);
        public bool IsPlaying => targetAudio != null && targetAudio.isPlaying;

        private void Reset()
        {
            targetAudio = GetComponent<AudioSource>();
        }

        private void Awake()
        {
            if (targetAudio == null)
            {
                targetAudio = GetComponent<AudioSource>();
            }
        }

        private void OnDisable()
        {
            StopAndRestore();
        }

        public void Play()
        {
            if (targetAudio == null)
            {
                Debug.LogError("StalkingAudioAnimation requires an AudioSource.", this);
                return;
            }

            StopFadeRoutine();
            targetAudio.pitch = Pitch;
            targetAudio.volume = FadeInDuration > 0f ? 0f : Volume;

            if (!targetAudio.isPlaying)
            {
                targetAudio.Play();
            }

            if (FadeInDuration > 0f)
            {
                _fadeRoutine = StartCoroutine(FadeVolume(0f, Volume, FadeInDuration, false));
            }
        }

        public void ResetToInitialState()
        {
            if (targetAudio == null)
            {
                return;
            }

            StopFadeRoutine();
            if (!targetAudio.isPlaying || FadeOutDuration <= 0f)
            {
                StopAndRestore();
                return;
            }

            _fadeRoutine = StartCoroutine(FadeVolume(targetAudio.volume, 0f, FadeOutDuration, true));
        }

        public bool CanResetNow() => true;

        private IEnumerator FadeVolume(float from, float to, float duration, bool stopWhenComplete)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                targetAudio.volume = Mathf.Lerp(from, to, elapsed / duration);
                yield return null;
            }

            _fadeRoutine = null;
            if (stopWhenComplete)
            {
                StopAndRestore();
            }
            else
            {
                targetAudio.volume = Volume;
            }
        }

        private void StopAndRestore()
        {
            StopFadeRoutine();
            if (targetAudio == null)
            {
                return;
            }

            targetAudio.Stop();
            targetAudio.volume = Volume;
            targetAudio.pitch = Pitch;
        }

        private void StopFadeRoutine()
        {
            if (_fadeRoutine == null)
            {
                return;
            }

            StopCoroutine(_fadeRoutine);
            _fadeRoutine = null;
        }
    }
}
