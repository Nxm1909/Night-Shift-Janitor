using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Scene-local audio response for the Stalking trigger.
    /// Gameplay activation prepares a bounded, seeded ear/audio variation before playback.
    /// </summary>
    public sealed class StalkingAudioAnimation : MonoBehaviour, ITriggerEventAnimation, IAbnormalPreparedPresentation
    {
        private enum EarSide
        {
            None,
            Left,
            Right
        }

        [SerializeField] private AudioSource targetAudio;
        [SerializeField] private Transform leftEarAnchor;
        [SerializeField] private Transform rightEarAnchor;
        [SerializeField, Range(0f, 1f)] private float volume = 1f;
        [SerializeField, Range(-3f, 3f)] private float pitch = 1f;
        [SerializeField, Min(0f)] private float fadeInDuration;
        [SerializeField, Min(0f)] private float fadeOutDuration;

        [Header("Controlled Variation")]
        [SerializeField] private List<AudioClip> clipPool = new();
        [SerializeField, Range(0.85f, 1f)] private float volumeMinimum = 0.85f;
        [SerializeField, Range(0.85f, 1f)] private float volumeMaximum = 1f;
        [SerializeField, Range(0.95f, 1.05f)] private float pitchMinimum = 0.95f;
        [SerializeField, Range(0.95f, 1.05f)] private float pitchMaximum = 1.05f;
        [SerializeField, Min(0f)] private float playbackDelayMinimum = 0.2f;
        [SerializeField, Min(0f)] private float playbackDelayMaximum = 0.8f;
        [SerializeField, Range(0f, 1f)] private float recentEarMultiplier = 0.25f;
        [SerializeField, Range(0f, 1f)] private float recentClipMultiplier = 0.25f;

        private Coroutine _fadeRoutine;
        private Coroutine _delayRoutine;
        private Transform _originalParent;
        private Vector3 _originalLocalPosition;
        private Quaternion _originalLocalRotation;
        private Vector3 _originalLocalScale;
        private float _originalSpatialBlend;
        private float _originalPanStereo;
        private AudioClip _originalClip;
        private float _originalVolume;
        private float _originalPitch;
        private bool _originalLoop;
        private bool _originalPlayOnAwake;
        private Transform _activeEarAnchor;
        private bool _hasOriginalTransform;
        private bool _hasOriginalAudioState;
        private bool _earAnchorErrorReported;
        private bool _audioConfigurationErrorReported;
        private bool _prepared;
        private EarSide _preparedEarSide;
        private AudioClip _preparedClip;
        private float _preparedVolume;
        private float _preparedPitch;
        private float _preparedDelay;
        private EarSide _lastEarSide;
        private AudioClip _lastClip;

        public AudioSource TargetAudio => targetAudio;
        public Transform LeftEarAnchor => leftEarAnchor;
        public Transform RightEarAnchor => rightEarAnchor;
        public float Volume => Mathf.Clamp01(volume);
        public float Pitch => Mathf.Clamp(pitch, -3f, 3f);
        public float FadeInDuration => Mathf.Max(0f, fadeInDuration);
        public float FadeOutDuration => Mathf.Max(0f, fadeOutDuration);
        public bool IsPlaying => targetAudio != null && targetAudio.isPlaying;
        public Transform ActiveEarAnchor => _activeEarAnchor;
        public AudioClip PreparedClip => _preparedClip;
        public float PreparedVolume => _preparedVolume;
        public float PreparedPitch => _preparedPitch;
        public float PreparedDelay => _preparedDelay;
        public string PreparedEar => _preparedEarSide.ToString();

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

            CacheOriginalAudioState();
        }

        private void OnDisable()
        {
            StopAndRestore();
        }

        /// <summary>Visual-only Inspector preview. Director gameplay uses the seeded prepared path.</summary>
        public void Play()
        {
            if (targetAudio == null)
            {
                Debug.LogError("StalkingAudioAnimation requires an AudioSource.", this);
                return;
            }

            StopPlaybackRoutines();
            AttachToEar(UnityEngine.Random.value < 0.5f ? EarSide.Left : EarSide.Right);
            targetAudio.clip = OriginalClipOrCurrent();
            targetAudio.pitch = Pitch;
            targetAudio.volume = FadeInDuration > 0f ? 0f : Volume;
            targetAudio.Play();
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

            StopDelayRoutine();
            StopFadeRoutine();
            if (!targetAudio.isPlaying || FadeOutDuration <= 0f)
            {
                StopAndRestore();
                return;
            }

            _fadeRoutine = StartCoroutine(FadeVolume(targetAudio.volume, 0f, FadeOutDuration, true));
        }

        public bool CanResetNow() => true;
        public bool IsResetComplete => _fadeRoutine == null && _delayRoutine == null;

        public bool HasCandidates(in AbnormalContext context)
        {
            bool valid = targetAudio != null
                && HasDistinctEarAnchors()
                && GetAvailableClips().Count > 0;
            if (!valid)
            {
                ReportAudioConfigurationError();
            }

            return valid;
        }

        public bool TryPrepare(in AbnormalContext context, System.Random random)
        {
            ClearPreparedState();
            if (random == null || !HasCandidates(context))
            {
                ReportAudioConfigurationError();
                return false;
            }

            _preparedEarSide = ChooseEar(random);
            List<AudioClip> clips = GetAvailableClips();
            _preparedClip = AbnormalRandomSelection.ChooseWeighted(
                clips,
                candidate => candidate == _lastClip ? Mathf.Clamp01(recentClipMultiplier) : 1f,
                random);
            _preparedVolume = AbnormalRandomSelection.Range(
                random, Mathf.Clamp(volumeMinimum, 0.85f, 1f), Mathf.Clamp(volumeMaximum, 0.85f, 1f));
            _preparedPitch = AbnormalRandomSelection.Range(
                random, Mathf.Clamp(pitchMinimum, 0.95f, 1.05f), Mathf.Clamp(pitchMaximum, 0.95f, 1.05f));
            _preparedDelay = AbnormalRandomSelection.Range(
                random, Mathf.Max(0f, playbackDelayMinimum), Mathf.Max(0f, playbackDelayMaximum));
            _prepared = _preparedClip != null;
            return _prepared;
        }

        public bool TryPlayPrepared()
        {
            if (!_prepared || _preparedClip == null || !AttachToEar(_preparedEarSide))
            {
                ClearPreparedState();
                return false;
            }

            _prepared = false;
            _lastEarSide = _preparedEarSide;
            _lastClip = _preparedClip;
            StopPlaybackRoutines();
            if (_preparedDelay > 0f)
            {
                _delayRoutine = StartCoroutine(PlayPreparedAfterDelay(
                    _preparedClip, _preparedVolume, _preparedPitch, _preparedDelay));
            }
            else
            {
                BeginPreparedPlayback(_preparedClip, _preparedVolume, _preparedPitch);
            }

            return true;
        }

        public void ClearPreparedState()
        {
            _prepared = false;
            _preparedEarSide = EarSide.None;
            _preparedClip = null;
            _preparedVolume = 0f;
            _preparedPitch = 0f;
            _preparedDelay = 0f;
        }

        public void SetPaused(bool paused)
        {
            if (targetAudio == null || _delayRoutine != null)
            {
                return;
            }

            if (paused)
            {
                targetAudio.Pause();
            }
            else if (!targetAudio.isPlaying && targetAudio.clip != null)
            {
                targetAudio.UnPause();
            }
        }

        private IEnumerator PlayPreparedAfterDelay(AudioClip clip, float sampledVolume, float sampledPitch, float delay)
        {
            yield return new WaitForSeconds(delay);
            _delayRoutine = null;
            if (targetAudio != null && _activeEarAnchor != null)
            {
                BeginPreparedPlayback(clip, sampledVolume, sampledPitch);
            }
        }

        private void BeginPreparedPlayback(AudioClip clip, float sampledVolume, float sampledPitch)
        {
            if (targetAudio == null || clip == null)
            {
                return;
            }

            targetAudio.clip = clip;
            targetAudio.pitch = sampledPitch;
            targetAudio.volume = FadeInDuration > 0f ? 0f : sampledVolume;
            targetAudio.Play();
            if (FadeInDuration > 0f)
            {
                _fadeRoutine = StartCoroutine(FadeVolume(0f, sampledVolume, FadeInDuration, false));
            }
        }

        private IEnumerator FadeVolume(float from, float to, float duration, bool stopWhenComplete)
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                if (targetAudio != null)
                {
                    targetAudio.volume = Mathf.Lerp(from, to, elapsed / duration);
                }

                yield return null;
            }

            _fadeRoutine = null;
            if (stopWhenComplete)
            {
                StopAndRestore();
            }
            else if (targetAudio != null)
            {
                targetAudio.volume = to;
            }
        }

        private void StopAndRestore()
        {
            StopPlaybackRoutines();
            if (targetAudio == null)
            {
                return;
            }

            targetAudio.Stop();
            RestoreOriginalAudioState();
            RestoreOriginalTransform();
            ClearPreparedState();
        }

        private void StopPlaybackRoutines()
        {
            StopDelayRoutine();
            StopFadeRoutine();
        }

        private void StopDelayRoutine()
        {
            if (_delayRoutine == null)
            {
                return;
            }

            StopCoroutine(_delayRoutine);
            _delayRoutine = null;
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

        private void CacheOriginalAudioState()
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
            _originalClip = targetAudio.clip;
            _originalVolume = targetAudio.volume;
            _originalPitch = targetAudio.pitch;
            _originalLoop = targetAudio.loop;
            _originalPlayOnAwake = targetAudio.playOnAwake;
            _hasOriginalTransform = true;
            _hasOriginalAudioState = true;
        }

        private AudioClip OriginalClipOrCurrent() => _hasOriginalAudioState ? _originalClip : targetAudio.clip;

        private bool HasDistinctEarAnchors()
        {
            return leftEarAnchor != null && rightEarAnchor != null && leftEarAnchor != rightEarAnchor;
        }

        private List<AudioClip> GetAvailableClips()
        {
            var clips = new List<AudioClip>();
            if (clipPool != null)
            {
                foreach (AudioClip clip in clipPool)
                {
                    if (clip != null && !clips.Contains(clip))
                    {
                        clips.Add(clip);
                    }
                }
            }

            if (clips.Count == 0 && targetAudio != null && targetAudio.clip != null)
            {
                clips.Add(targetAudio.clip);
            }

            return clips;
        }

        private EarSide ChooseEar(System.Random random)
        {
            float leftWeight = _lastEarSide == EarSide.Left ? Mathf.Clamp01(recentEarMultiplier) : 1f;
            float rightWeight = _lastEarSide == EarSide.Right ? Mathf.Clamp01(recentEarMultiplier) : 1f;
            return AbnormalRandomSelection.ChooseWeighted(
                new[] { EarSide.Left, EarSide.Right },
                side => side == EarSide.Left ? leftWeight : rightWeight,
                random);
        }

        private bool AttachToEar(EarSide side)
        {
            CacheOriginalAudioState();
            RestoreOriginalTransform();
            if (!HasDistinctEarAnchors())
            {
                if (!_earAnchorErrorReported)
                {
                    _earAnchorErrorReported = true;
                    Debug.LogError("StalkingAudioAnimation requires distinct left and right ear anchors.", this);
                }

                return false;
            }

            _activeEarAnchor = side == EarSide.Left ? leftEarAnchor : rightEarAnchor;
            targetAudio.transform.SetParent(_activeEarAnchor, false);
            targetAudio.transform.localPosition = Vector3.zero;
            targetAudio.transform.localRotation = Quaternion.identity;
            targetAudio.transform.localScale = Vector3.one;
            targetAudio.spatialBlend = 1f;
            targetAudio.panStereo = 0f;
            return true;
        }

        private void ReportAudioConfigurationError()
        {
            if (_audioConfigurationErrorReported)
            {
                return;
            }

            _audioConfigurationErrorReported = true;
            Debug.LogError(
                "StalkingAudioAnimation needs an AudioSource with a clip (or clip pool) and distinct left/right ear anchors.",
                this);
        }

        private void RestoreOriginalAudioState()
        {
            if (targetAudio == null || !_hasOriginalAudioState)
            {
                return;
            }

            targetAudio.clip = _originalClip;
            targetAudio.volume = _originalVolume;
            targetAudio.pitch = _originalPitch;
            targetAudio.loop = _originalLoop;
            targetAudio.playOnAwake = _originalPlayOnAwake;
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
