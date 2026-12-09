using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace NightShiftJanitor.UI
{
    public static class DeathVideoUI
    {
        private static GameObject _activeRoot;
        private static RenderTexture _activeTexture;

        public static void Stop()
        {
            if (_activeRoot != null)
            {
                var player = _activeRoot.GetComponent<VideoPlayer>();
                if (player != null) { player.Stop(); player.targetTexture = null; }
                Object.Destroy(_activeRoot);
            }
            if (_activeTexture != null) { _activeTexture.Release(); Object.Destroy(_activeTexture); }
            _activeRoot = null;
            _activeTexture = null;
        }

        public static IEnumerator Play(VideoClip clip, Material greenScreen, System.Action onHandsFinished = null)
        {
            Stop();
            int startFrame=Time.frameCount;
            bool Skip()=>Time.frameCount>startFrame&&(NightShiftJanitor.Core.TouchControls.PrimaryPressedThisFrame()||NightShiftJanitor.Core.TouchControls.ScreenHoldSeconds>.5f);
            var root = new GameObject("Marcile Death Hands", typeof(RectTransform), typeof(Canvas));
            _activeRoot = root;
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 90;
            var picture = new GameObject("Hands", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
            picture.transform.SetParent(root.transform, false);
            var rect = picture.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var fit = picture.GetComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fit.aspectRatio = clip.height > 0 ? (float)clip.width / clip.height : 16f / 9f;
            var image = picture.GetComponent<RawImage>();
            image.material = greenScreen;
            image.raycastTarget = false;
            image.enabled = false;
            var texture = new RenderTexture(Mathf.Max(16, (int)clip.width), Mathf.Max(16, (int)clip.height), 0, RenderTextureFormat.ARGB32);
            texture.Create();
            _activeTexture = texture;
            image.texture = texture;
            var video = root.AddComponent<VideoPlayer>();
            video.playOnAwake = false;
            video.source = VideoSource.VideoClip;
            video.clip = clip;
            video.renderMode = VideoRenderMode.RenderTexture;
            video.targetTexture = texture;
            video.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            video.isLooping = false;
            video.audioOutputMode = VideoAudioOutputMode.Direct;
            bool ended = false;
            bool failed = false;
            bool handsFinished = false;
            video.loopPointReached += _ => ended = true;
            video.errorReceived += (_, message) => { failed = true; Debug.LogWarning("[Marcile Death] " + message); };
            try
            {
                video.Prepare();
                float deadline = Time.realtimeSinceStartup + 10f;
                while (!video.isPrepared && !failed && !Skip() && Time.realtimeSinceStartup < deadline) yield return null;
                if (!video.isPrepared || failed) yield break;
                video.Play();
                deadline = Time.realtimeSinceStartup + (float)clip.length + 5f;
                while (!ended && !failed && !Skip() && Time.realtimeSinceStartup < deadline)
                {
                    if (!handsFinished && video.time >= 8.0)
                    {
                        handsFinished = true;
                        image.enabled = false;
                        onHandsFinished?.Invoke();
                    }
                    // Avoid showing an uninitialized render texture before the first decoded frame.
                    if (!handsFinished && video.frame >= 0) image.enabled = true;
                    yield return null;
                }
            }
            finally
            {
                if (_activeRoot == root) Stop();
            }
        }
    }
}
