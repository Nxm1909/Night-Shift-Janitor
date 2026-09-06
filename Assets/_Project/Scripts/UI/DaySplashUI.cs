using System.Collections;
using TMPro;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Displays a "Day X" splash at the start of each scene, then auto-fades out.
    /// Called by DayBootstrapper.Start() after InjectConfig() so the correct day
    /// number is already known.
    ///
    /// Setup: Place a Canvas with a CanvasGroup and a TMP_Text label.
    ///        The GameObject should start INACTIVE; Show() activates it.
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/UI/Day Splash UI")]
    public sealed class DaySplashUI : MonoBehaviour
    {
        [SerializeField] private TMP_Text    dayLabel;
        [SerializeField] private CanvasGroup canvasGroup;

        [Tooltip("Seconds the splash stays fully visible before fading.")]
        [SerializeField, Min(0f)] private float holdDuration = 2f;

        [Tooltip("Seconds to fade from fully visible to hidden.")]
        [SerializeField, Min(0.1f)] private float fadeDuration = 1f;

        /// <summary>
        /// Activates the splash, sets the day label, and starts the auto-fade coroutine.
        /// </summary>
        public void Show(int day)
        {
            if (dayLabel != null)
                dayLabel.text = $"Day {day}";

            gameObject.SetActive(true);

            if (canvasGroup != null)
                canvasGroup.alpha = 1f;

            StartCoroutine(FadeOutRoutine());
        }

        private IEnumerator FadeOutRoutine()
        {
            yield return new WaitForSeconds(holdDuration);

            if (canvasGroup != null)
            {
                float elapsed = 0f;
                while (elapsed < fadeDuration)
                {
                    elapsed += Time.deltaTime;
                    canvasGroup.alpha = 1f - Mathf.Clamp01(elapsed / fadeDuration);
                    yield return null;
                }
                canvasGroup.alpha = 0f;
            }

            gameObject.SetActive(false);
        }
    }
}
