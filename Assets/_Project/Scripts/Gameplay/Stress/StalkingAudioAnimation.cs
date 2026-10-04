using System.Collections;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Scene-local audio response for the Stalking trigger.
    /// </summary>
    public sealed class StalkingAudioAnimation : MonoBehaviour, ITriggerEventAnimation, IAbnormalPreparedPresentation
    {
        [SerializeField] private AudioSource targetAudio;
        [SerializeField] private Transform leftEarAnchor;
        [SerializeField] private Transform rightEarAnchor;
        [SerializeField, Range(0f, 1f)] private float volume = 1f;
        [SerializeField, Range(-3f, 3f)] private float pitch = 1f;
        [SerializeField, Min(0f)] private float fadeInDuration;
        [SerializeField, Min(0f)] private float fadeOutDuration;

        private Coroutine _fadeRoutine;
        private Transform _originalParent;
        private Vector3 _originalLocalPosition;
        private Quaternion _originalLocalRotation;
        private Vector3 _originalLocalScale;
        private float _originalSpatialBlend;
        private float _originalPanStereo;
        private Transform _activeEarAnchor;
        private bool _hasOriginalTransform;
        private bool _hasOriginalAudioState;
        private bool _earAnchorErrorReported;
        private bool _prepared;

        public AudioSource TargetAudio => targetAudio;
        public Transform LeftEarAnchor => leftEarAnchor;
        public Transform RightEarAnchor => rightEarAnchor;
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

            CacheOriginalTransform();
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
            AttachToRandomEar();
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
        public bool IsResetComplete => _fadeRoutine == null;

        public bool HasCandidates(in AbnormalContext context) => targetAudio != null;

        public bool TryPrepare(in AbnormalContext context, System.Random random)
        {
            _prepared = HasCandidates(context);
            return _prepared;
        }

        public bool TryPlayPrepared()
        {
            if (!_prepared)
            {
                return false;
            }

            _prepared = false;
            Play();
            return targetAudio != null;
        }

        public void ClearPreparedState() => _prepared = false;

        public void SetPaused(bool paused) { }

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
            RestoreOriginalTransform();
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

        private void CacheOriginalTransform()
        {
            if (_hasOriginalTransform || targetAudio == null)
            {
                return;
            }

            Transform audioTransform = targetAudio.transform;
            _originalParent = audioTransform.parent;
            _originalLocalPosition = audioTransform.localPosition;
            _originalLocalRotation = audioTransform.localRotation;
            _originalLocalScale = audioTransform.localScale;
            _originalSpatialBlend = targetAudio.spatialBlend;
            _originalPanStereo = targetAudio.panStereo;
            _hasOriginalTransform = true;
            _hasOriginalAudioState = true;
        }

        private void AttachToRandomEar()
        {
            CacheOriginalTransform();
            RestoreOriginalTransform();

            if (leftEarAnchor == null || rightEarAnchor == null || leftEarAnchor == rightEarAnchor)
            {
                if (!_earAnchorErrorReported)
                {
                    _earAnchorErrorReported = true;
                    Debug.LogError(
                        "StalkingAudioAnimation requires distinct left and right ear anchors. Falling back to the authored AudioSource position.",
                        this);
                }

                return;
            }

            _activeEarAnchor = Random.value < 0.5f ? leftEarAnchor : rightEarAnchor;
            targetAudio.transform.SetParent(_activeEarAnchor, false);
            targetAudio.transform.localPosition = Vector3.zero;
            targetAudio.transform.localRotation = Quaternion.identity;
            targetAudio.transform.localScale = Vector3.one;
            targetAudio.spatialBlend = 1f;
            targetAudio.panStereo = 0f;
        }

        private void RestoreOriginalTransform()
        {
            if (targetAudio == null || !_hasOriginalTransform)
            {
                _activeEarAnchor = null;
                return;
            }

            Transform audioTransform = targetAudio.transform;
            audioTransform.SetParent(_originalParent, false);
            audioTransform.localPosition = _originalLocalPosition;
            audioTransform.localRotation = _originalLocalRotation;
            audioTransform.localScale = _originalLocalScale;
            if (_hasOriginalAudioState)
            {
                targetAudio.spatialBlend = _originalSpatialBlend;
                targetAudio.panStereo = _originalPanStereo;
            }
            _activeEarAnchor = null;
        }
    }
}
