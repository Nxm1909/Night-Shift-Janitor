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
            yield return Fade(0f, 1f);
        }

        /// <summary>Fade from black to transparent (use after a scene load).</summary>
        public IEnumerator FadeIn()
        {
            canvasGroup.alpha = 1f;
            yield return Fade(1f, 0f);
        }

        private IEnumerator Fade(float from, float to)
        {
            float elapsed = 0f;
            canvasGroup.alpha = from;

            while (elapsed < fadeDuration)
            {
                elapsed += Time.deltaTime;
                canvasGroup.alpha = Mathf.Lerp(from, to, elapsed / fadeDuration);
                yield return null;
            }

            canvasGroup.alpha = to;
        }
    }
}
