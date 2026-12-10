using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Displays a "Ca làm ngày X" (Shift, day X) splash when the shift clock starts, i.e. when the player steps out of
    /// the elevator onto the work floor, then auto-fades out. Called by DayBootstrapper on ShiftTimeManager.ShiftStarted.
    ///
    /// Setup: Place a Canvas with a CanvasGroup and a TMP_Text label.
    ///        The GameObject should start INACTIVE; Show() activates it.
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/UI/Day Splash UI")]
    public sealed class DaySplashUI : MonoBehaviour
    {
        [SerializeField] private TMP_Text    dayLabel;
        [SerializeField] private CanvasGroup canvasGroup;
        [SerializeField] private AudioClip transitionSfx;
        [SerializeField, Range(0f, 1f)] private float transitionVolume = 0.8f;

        [Tooltip("Seconds the splash stays fully visible before fading.")]
        [SerializeField, Min(0f)] private float holdDuration = 2f;

        [Tooltip("Seconds to fade from fully visible to hidden.")]
        [SerializeField, Min(0.1f)] private float fadeDuration = 1f;

        /// <summary>
        /// Activates the splash, sets the day label, and starts the auto-fade coroutine.
        /// </summary>
        private int currentDay;
        private void OnEnable() => NightShiftJanitor.Localization.GameLocalization.Changed += RefreshLanguage;
        private void OnDisable() => NightShiftJanitor.Localization.GameLocalization.Changed -= RefreshLanguage;
        private void RefreshLanguage()
        {
            if (dayLabel != null) dayLabel.text = string.Format(
                NightShiftJanitor.Localization.GameLocalization.Pair("Ca làm ngày {0}", "Shift · Day {0}"), currentDay);
        }

        private void Awake()
        {
            if (TryGetComponent(out Image backdrop))
            {
                backdrop.sprite = null;
                backdrop.overrideSprite = null;
                backdrop.type = Image.Type.Simple;
                backdrop.color = new Color32(12, 9, 10, 100);
                backdrop.rectTransform.offsetMin = new Vector2(-24f, -24f);
                backdrop.rectTransform.offsetMax = new Vector2(24f, 24f);
            }

            if (dayLabel == null) return;
            dayLabel.fontStyle |= FontStyles.Bold;
            dayLabel.enableAutoSizing = false;
            // "Ca làm ngày 1" is longer than "Ngày 1": a little smaller and wider so it stays on one line.
            dayLabel.fontSize = 104f;
            dayLabel.textWrappingMode = TextWrappingModes.NoWrap;
            dayLabel.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 1400f);
            dayLabel.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 220f);
        }

        public void Show(int day)
        {
            currentDay = day;
            RefreshLanguage();

            gameObject.SetActive(true);
            UITransitionAudio.Play(transitionSfx, transitionVolume);
            NightShiftJanitor.Audio.GameAudioDirector.PlayCue(NightShiftJanitor.Audio.MusicCue.DaySplash);

            if (canvasGroup != null)
                canvasGroup.alpha = 1f;

            StartCoroutine(FadeOutRoutine());
        }

        private IEnumerator FadeOutRoutine()
        {
            yield return new WaitForSecondsRealtime(holdDuration);

            if (canvasGroup != null)
            {
                float elapsed = 0f;
                while (elapsed < fadeDuration)
                {
                    elapsed += Time.unscaledDeltaTime;
                    canvasGroup.alpha = 1f - Mathf.Clamp01(elapsed / fadeDuration);
                    yield return null;
                }
                canvasGroup.alpha = 0f;
            }

            gameObject.SetActive(false);
        }
    }
}
