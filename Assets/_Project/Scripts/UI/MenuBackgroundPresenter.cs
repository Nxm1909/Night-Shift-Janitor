using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace NightShiftJanitor.UI
{
    /// <summary>Shows the menu still and optionally replaces it with a prepared gameplay video.</summary>
    [DisallowMultipleComponent]
    public sealed class MenuBackgroundPresenter : MonoBehaviour
    {
        [SerializeField] private Image fallbackImage;
        [SerializeField] private RawImage videoImage;
        [SerializeField] private VideoPlayer videoPlayer;
        [SerializeField] private Sprite fallbackSprite;
        [SerializeField] private VideoClip videoClip;
        [SerializeField] private bool preferVideo;
        [SerializeField, Min(1f)] private float prepareTimeoutSeconds = 10f;

        private Coroutine _prepareRoutine;
        private RenderTexture _renderTexture;
        private bool _requestedVisible;
        private bool _loggedFailure;
        private bool _destroying;
        private bool _liveBackground;

        public void SetLiveBackground(bool live)
        {
            _liveBackground = live;
            Image background = GetComponent<Image>();
            if (background != null) background.enabled = !live;
            if (live)
            {
                if (_prepareRoutine != null) StopCoroutine(_prepareRoutine);
                _prepareRoutine = null;
                StopAndReleaseVideo();
                if (fallbackImage != null) fallbackImage.enabled = false;
                if (videoImage != null) videoImage.enabled = false;
            }
            else ApplyFallback();
        }

        public void Configure(Image still, RawImage videoSurface, VideoPlayer player,
            Sprite stillSprite, VideoClip clip, bool enableVideo, float timeout)
        {
            fallbackImage = still;
            videoImage = videoSurface;
            videoPlayer = player;
            fallbackSprite = stillSprite;
            videoClip = clip;
            preferVideo = enableVideo;
            prepareTimeoutSeconds = Mathf.Max(1f, timeout);
            ApplyFallback();
        }

        private void Awake()
        {
            if (videoImage != null) videoImage.enabled = false;
            ApplyFallback();
            if (videoPlayer != null)
            {
                videoPlayer.playOnAwake = false;
                videoPlayer.isLooping = true;
                videoPlayer.source = VideoSource.VideoClip;
                videoPlayer.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
                videoPlayer.audioOutputMode = VideoAudioOutputMode.None;
                videoPlayer.renderMode = VideoRenderMode.RenderTexture;
            }
        }

        private void OnEnable()
        {
            if (videoPlayer != null) videoPlayer.errorReceived += HandleVideoError;
            if (_requestedVisible) SetMenuVisible(true);
        }

        public void SetMenuVisible(bool visible)
        {
            _requestedVisible = visible;
            if (_liveBackground)
            {
                if (fallbackImage != null) fallbackImage.enabled = false;
                if (videoImage != null) videoImage.enabled = false;
                return;
            }
            if (!visible || !preferVideo || videoPlayer == null || videoClip == null || _destroying)
            {
                if (videoPlayer != null && videoPlayer.isPlaying) videoPlayer.Pause();
                if (videoImage != null) videoImage.enabled = false;
                if (visible) ApplyFallback();
                return;
            }

            if (videoPlayer.isPrepared && _renderTexture != null)
            {
                videoPlayer.Play();
                if (videoImage != null)
                {
                    videoImage.texture = _renderTexture;
                    videoImage.enabled = true;
                }
                return;
            }

            if (_prepareRoutine == null) _prepareRoutine = StartCoroutine(PrepareAndPlay());
        }

        private IEnumerator PrepareAndPlay()
        {
            _loggedFailure = false;
            videoPlayer.Stop();
            ReleaseRenderTexture();
            videoPlayer.clip = videoClip;
            GetTargetSize(videoClip.width, videoClip.height, out int width, out int height);
            _renderTexture = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32)
            {
                name = "MenuBackgroundRuntimeRT",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            _renderTexture.Create();
            videoPlayer.targetTexture = _renderTexture;
            videoPlayer.Prepare();

            float deadline = Time.realtimeSinceStartup + prepareTimeoutSeconds;
            while (!videoPlayer.isPrepared && !_loggedFailure && Time.realtimeSinceStartup < deadline)
                yield return null;

            if (!videoPlayer.isPrepared || _loggedFailure || !_requestedVisible)
            {
                if (!_loggedFailure) LogVideoFailure("prepare timeout");
                StopAndReleaseVideo();
                _prepareRoutine = null;
                yield break;
            }

            videoPlayer.Play();
            deadline = Time.realtimeSinceStartup + 3f;
            while (videoPlayer.frame < 0 && videoPlayer.isPlaying && !_loggedFailure && Time.realtimeSinceStartup < deadline)
                yield return null;

            if (videoPlayer.frame >= 0 && _requestedVisible && videoImage != null)
            {
                videoImage.texture = _renderTexture;
                videoImage.enabled = true;
            }
            else
            {
                if (!_loggedFailure) LogVideoFailure("first frame timeout");
                StopAndReleaseVideo();
            }

            _prepareRoutine = null;
        }

        private void HandleVideoError(VideoPlayer _, string message)
        {
            LogVideoFailure(message);
            StopAndReleaseVideo();
        }

        private void LogVideoFailure(string reason)
        {
            if (_loggedFailure) return;
            _loggedFailure = true;
            Debug.LogWarning("[MenuBackgroundPresenter] Menu video unavailable; using the still image. " + reason);
        }

        private void ApplyFallback()
        {
            if (fallbackImage != null)
            {
                if (fallbackSprite != null) fallbackImage.sprite = fallbackSprite;
                fallbackImage.enabled = true;
            }
            if (videoImage != null) videoImage.enabled = false;
        }

        private static void GetTargetSize(ulong sourceWidth, ulong sourceHeight, out int width, out int height)
        {
            float ratio = sourceWidth > 0 && sourceHeight > 0 ? (float)sourceWidth / sourceHeight : 16f / 9f;
            width = ratio >= 1f ? 1920 : Mathf.Max(16, Mathf.RoundToInt(1080f * ratio));
            height = ratio >= 1f ? Mathf.Max(16, Mathf.RoundToInt(1920f / ratio)) : 1080;
        }

        private void OnDisable()
        {
            if (_prepareRoutine != null) StopCoroutine(_prepareRoutine);
            _prepareRoutine = null;
            if (videoPlayer != null) videoPlayer.errorReceived -= HandleVideoError;
            StopAndReleaseVideo();
        }

        private void OnDestroy()
        {
            _destroying = true;
            if (videoPlayer != null)
            {
                videoPlayer.errorReceived -= HandleVideoError;
                videoPlayer.Stop();
                videoPlayer.targetTexture = null;
            }
            ReleaseRenderTexture();
        }

        private void StopAndReleaseVideo()
        {
            if (videoPlayer != null)
            {
                videoPlayer.Stop();
                videoPlayer.targetTexture = null;
            }
            if (videoImage != null) videoImage.texture = null;
            ReleaseRenderTexture();
            ApplyFallback();
        }

        private void ReleaseRenderTexture()
        {
            if (_renderTexture == null) return;
            _renderTexture.Release();
            Destroy(_renderTexture);
            _renderTexture = null;
        }
    }
}
