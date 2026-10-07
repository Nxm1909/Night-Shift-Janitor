using System.Collections;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Stateless fullscreen black overlay used for scene transitions.
    /// Attach to a Canvas > Image (black, raycast off) with a CanvasGroup.
    /// Used by DayBootstrapper (FadeIn on scene start) and DayTransitionController (FadeOut).
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/UI/Screen Fader")]
    public sealed class ScreenFader : MonoBehaviour
    {
        [SerializeField] private CanvasGroup canvasGroup;
        [SerializeField, Min(0.1f)] private float fadeDuration = 1f;

        private void Awake()
        {
            if (canvasGroup == null)
                canvasGroup = GetComponent<CanvasGroup>();
        }

        /// <summary>Fade from transparent to black (use before a scene load).</summary>
        public IEnumerator FadeOut()
        {
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            yield return Fade(0f, 1f);
        }

        /// <summary>Fade from black to transparent (use after a scene load).</summary>
        public IEnumerator FadeIn()
        {
            if (canvasGroup == null) yield break;
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            canvasGroup.alpha = 1f;
            yield return Fade(1f, 0f);
            gameObject.SetActive(false);
        }

        private IEnumerator Fade(float from, float to)
        {
            if (canvasGroup == null)
            {
                canvasGroup = GetComponent<CanvasGroup>();
                if (canvasGroup == null) yield break;
            }
            float elapsed = 0f;
            canvasGroup.alpha = from;

            while (elapsed < fadeDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                canvasGroup.alpha = Mathf.Lerp(from, to, elapsed / fadeDuration);
                yield return null;
            }

            canvasGroup.alpha = to;
        }

        public void SetImmediate(float alpha)
        {
            if (canvasGroup == null)
                canvasGroup = GetComponent<CanvasGroup>();
            if (canvasGroup != null)
                canvasGroup.alpha = Mathf.Clamp01(alpha);
        }
    }
}
