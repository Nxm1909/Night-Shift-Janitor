using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using NightShiftJanitor.UI;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Orchestrates the automatic day-transition sequence when a shift ends:
    ///   1. EndOfDayPanel shows immediately (via its own OnShiftEnded subscription).
    ///   2. Wait <see cref="delayBeforeFade"/> seconds (player reads results).
    ///   3. Fade screen to black.
    ///   4. Increment currentDay and persist via PlayerDataManager.
    ///   5a. If more days remain → reload scene (DayBootstrapper applies next config).
    ///   5b. If all days complete → log "All days complete" (hook up game-over here).
    ///
    /// No elevator interaction is required to end a day — transition is fully automatic.
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/TimeShift/Day Transition Controller")]
    public sealed class DayTransitionController : MonoBehaviour
    {
        [Header("Event Channel")]
        [SerializeField] private ShiftEventChannel eventChannel;

        [Header("Day Registry (for max-day check)")]
        [SerializeField] private DayConfigRegistry registry;

        [Header("Scene References")]
        [SerializeField] private EndOfDayPanel endOfDayPanel;
        [SerializeField] private ScreenFader   screenFader;

        [Header("Timing")]
        [Tooltip("Seconds the result panel stays visible before the screen fades to black.")]
        [SerializeField, Min(0f)] private float delayBeforeFade = 5f;

        private bool _transitioning;

        // ─── Lifecycle ────────────────────────────────────────────────────────

        private void Awake()
        {
            // Subscribe in Awake (not OnEnable) so we receive the event
            // even if the GameObject starts inactive.
            if (eventChannel != null)
                eventChannel.OnShiftEnded += OnShiftEnded;
        }

        private void OnDestroy()
        {
            if (eventChannel != null)
                eventChannel.OnShiftEnded -= OnShiftEnded;
        }

        // ─── Transition ───────────────────────────────────────────────────────

        private void OnShiftEnded()
        {
            if (_transitioning) return;
            _transitioning = true;
            StartCoroutine(TransitionRoutine());
        }

        private IEnumerator TransitionRoutine()
        {
            // 1. EndOfDayPanel is already shown by its own OnShiftEnded subscription.
            //    Wait so the player can read the results.
            yield return new WaitForSeconds(delayBeforeFade);

            // 2. Hide the result panel and fade to black.
            if (endOfDayPanel != null)
                endOfDayPanel.Hide();

            if (screenFader != null)
                yield return StartCoroutine(screenFader.FadeOut());

            // 3. Advance day and save.
            int nextDay = 1;
            if (PlayerDataManager.Instance != null)
            {
                PlayerDataManager.Instance.Data.run.currentDay++;
                nextDay = PlayerDataManager.Instance.Data.run.currentDay;

                bool saved = PlayerDataManager.Instance.SaveGame();
                if (!saved)
                    Debug.LogWarning("[DayTransitionController] SaveGame() failed — day progress may be lost.");
            }
            else
            {
                Debug.LogWarning("[DayTransitionController] PlayerDataManager not found — day not incremented.");
            }

            // 4. Check if there are more days to play.
            int maxDay = registry != null ? registry.MaxDay : int.MaxValue;

            if (nextDay > maxDay)
            {
                Debug.Log("[DayTransitionController] All days complete — game finished.");
                // TODO: Load a game-over / credits scene here.
                yield break;
            }

            // 5. Reload scene — DayBootstrapper will inject the correct config for nextDay.
            Debug.Log($"[DayTransitionController] Advancing to Day {nextDay}. Reloading scene.");
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }
    }
}
