using System;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Loops the title track on an audio-clock boundary and keeps its final silence intact.
    /// An optional ambience bed loops underneath and is cut with the track, so each loop restarts the whole soundscape.
    /// </summary>
    [DefaultExecutionOrder(-9000)]
    [DisallowMultipleComponent]
    public sealed class MenuMusicTimeline : MonoBehaviour
    {
        [SerializeField, Min(1f)] private float loopDurationSeconds = 118.8f;
        [SerializeField, Min(0f)] private float silenceStartSeconds = 116.8f;
        [Tooltip("Music time where the title track cuts out (116.00 s); the ambience bed is cut here too, together with the menu screen.")]
        [SerializeField, Min(0f)] private float ambienceCutSeconds = 116f;

        private AudioSource _musicSource;
        private AudioSource _buttonSource;
        private AudioSource _ambienceSource;
        private double _cycleStartRealtime;
        private int _loopIndex;
        private int _sessionId;
        private bool _running;
        private bool _silenceApplied;
        private bool _hasObservedPlaybackClock;
        private bool _originalMusicMute;
        private bool _originalButtonMute;
        private bool _originalMusicIgnoreListenerPause;
        private bool _originalMusicLoop;
        private bool _originalMusicPlayOnAwake;
        private bool _ambienceCutApplied;
        private bool _originalAmbienceMute;
        private bool _originalAmbienceIgnoreListenerPause;
        private bool _originalAmbienceLoop;
        private bool _originalAmbiencePlayOnAwake;

        public bool IsRunning => _running;
        public int LoopIndex => _loopIndex;
        public int SessionId => _sessionId;

        public float PlaybackSeconds
        {
            get
            {
                if (!_running) return -1f;

                if (_musicSource != null && _musicSource.isPlaying && _musicSource.clip != null &&
                    _musicSource.clip.frequency > 0)
                {
                    double sampleTime = _musicSource.timeSamples / (double)_musicSource.clip.frequency;
                    if (sampleTime >= 0d && sampleTime < _musicSource.clip.length)
                        return Mathf.Clamp((float)sampleTime, 0f, loopDurationSeconds);
                }

                // The clip has ended (or Play has not reached its first audio update yet). The
                // unscaled clock carries the timeline through its deliberate silent tail.
                double elapsed = Time.realtimeSinceStartupAsDouble - _cycleStartRealtime;
                return Mathf.Clamp((float)Math.Max(0d, elapsed), 0f, loopDurationSeconds);
            }
        }

        public void Configure(AudioSource musicSource, AudioSource buttonSource, AudioSource ambienceSource = null)
        {
            if (_running) StopTimeline();
            _musicSource = musicSource;
            _buttonSource = buttonSource;
            _ambienceSource = ambienceSource != musicSource ? ambienceSource : null;
        }

        private bool HasAmbience => _ambienceSource != null && _ambienceSource.clip != null;

        public bool StartTimeline()
        {
            if (_musicSource == null || _musicSource.clip == null)
            {
                Debug.LogWarning("[MenuMusicTimeline] A menu music AudioSource and clip are required.", this);
                return false;
            }

            if (_running) StopTimeline();

            _originalMusicMute = _musicSource.mute;
            _originalButtonMute = _buttonSource != null && _buttonSource.mute;
            _originalMusicIgnoreListenerPause = _musicSource.ignoreListenerPause;
            _originalMusicLoop = _musicSource.loop;
            _originalMusicPlayOnAwake = _musicSource.playOnAwake;
            _musicSource.loop = false;
            _musicSource.playOnAwake = false;
            _musicSource.ignoreListenerPause = true;
            _musicSource.Stop();
            _musicSource.timeSamples = 0;

            if (HasAmbience)
            {
                _originalAmbienceMute = _ambienceSource.mute;
                _originalAmbienceIgnoreListenerPause = _ambienceSource.ignoreListenerPause;
                _originalAmbienceLoop = _ambienceSource.loop;
                _originalAmbiencePlayOnAwake = _ambienceSource.playOnAwake;
                _ambienceSource.loop = true;
                _ambienceSource.playOnAwake = false;
                _ambienceSource.ignoreListenerPause = true;
            }

            _loopIndex = 0;
            _sessionId++;
            _cycleStartRealtime = Time.realtimeSinceStartupAsDouble;
            _hasObservedPlaybackClock = false;
            _running = true;
            // PlayScheduled is tied to dspTime, which does not advance while the menu listener
            // is paused. Play immediately and use the source's sample clock while audio is active.
            _musicSource.Play();
            RestartAmbience();
            return true;
        }

        public void StopTimeline()
        {
            if (_running)
            {
                if (_musicSource != null)
                {
                    _musicSource.Stop();
                    _musicSource.ignoreListenerPause = _originalMusicIgnoreListenerPause;
                    _musicSource.loop = _originalMusicLoop;
                    _musicSource.playOnAwake = _originalMusicPlayOnAwake;
                }
                if (HasAmbience)
                {
                    _ambienceSource.Stop();
                    _ambienceSource.ignoreListenerPause = _originalAmbienceIgnoreListenerPause;
                    _ambienceSource.loop = _originalAmbienceLoop;
                    _ambienceSource.playOnAwake = _originalAmbiencePlayOnAwake;
                }
                RestoreMuteState();
            }
            _running = false;
            _loopIndex = 0;
            _cycleStartRealtime = 0d;
            _hasObservedPlaybackClock = false;
        }

        private void Update()
        {
            if (!_running) return;
            if (_musicSource == null || _musicSource.clip == null)
            {
                StopTimeline();
                return;
            }

            double now = Time.realtimeSinceStartupAsDouble;
            if (!_hasObservedPlaybackClock && _musicSource.isPlaying && _musicSource.clip.frequency > 0)
            {
                double sourceTime = _musicSource.timeSamples / (double)_musicSource.clip.frequency;
                _cycleStartRealtime = now - sourceTime;
                _hasObservedPlaybackClock = true;
            }

            double elapsed = now - _cycleStartRealtime;
            if (elapsed >= loopDurationSeconds)
            {
                int completedLoops = Mathf.Max(1, (int)Math.Floor(elapsed / loopDurationSeconds));
                _loopIndex += completedLoops;
                _cycleStartRealtime += completedLoops * (double)loopDurationSeconds;
                _musicSource.Stop();
                _musicSource.timeSamples = 0;
                _musicSource.Play();
                RestartAmbience();
                _hasObservedPlaybackClock = false;
            }

            float playback = PlaybackSeconds;
            SetAmbienceCut(playback >= ambienceCutSeconds);
            SetSilence(playback >= silenceStartSeconds);
        }

        private void RestartAmbience()
        {
            if (!HasAmbience) return;
            _ambienceCutApplied = false;
            _ambienceSource.mute = _originalAmbienceMute;
            _ambienceSource.Stop();
            _ambienceSource.timeSamples = 0;
            _ambienceSource.Play();
        }

        private void SetAmbienceCut(bool cut)
        {
            if (!HasAmbience || cut == _ambienceCutApplied) return;
            _ambienceCutApplied = cut;
            _ambienceSource.mute = cut || _originalAmbienceMute;
        }

        private void SetSilence(bool silence)
        {
            if (silence == _silenceApplied) return;
            _silenceApplied = silence;

            if (_musicSource != null)
                _musicSource.mute = silence || _originalMusicMute;
            if (_buttonSource != null)
                _buttonSource.mute = silence || _originalButtonMute;
        }

        private void RestoreMuteState()
        {
            _silenceApplied = false;
            _ambienceCutApplied = false;
            if (_musicSource != null) _musicSource.mute = _originalMusicMute;
            if (HasAmbience) _ambienceSource.mute = _originalAmbienceMute;
            if (_buttonSource != null) _buttonSource.mute = _originalButtonMute;
        }

        private void OnDisable() => StopTimeline();
    }
}
