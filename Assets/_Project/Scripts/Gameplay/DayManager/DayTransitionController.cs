using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.UI;
using NightShiftJanitor.Save;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Orchestrates the day-transition sequence after the player ends a shift:
    ///   1. EndOfDayPanel shows immediately (via its own OnShiftEnded subscription).
    ///   2. Wait <see cref="delayBeforeFade"/> seconds (player reads results).
    ///   3. Fade screen to black.
    ///   4. Persist a fresh-day checkpoint without the finished shift's gameplay snapshot.
    ///   5a. If more days remain → reload the same scene into the next shift.
    ///   5b. If all days complete → return to the menu with a completion notice.
    ///
    /// Reaching the shift's end time does not invoke this controller automatically;
    /// ShiftTimeManager must receive an explicit EndShift request first.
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
        public bool IsTransitioning => _transitioning;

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

            PlayerDataManager manager = PlayerDataManager.Instance;
            DayBootstrapper bootstrapper = NightShiftJanitor.Core.SceneLookup.Find<DayBootstrapper>();
            if (manager == null || bootstrapper == null)
            {
                Debug.LogError("[DayTransitionController] Day checkpoint cannot be written because a required manager is missing.");
                yield break;
            }

            int nextDay = manager.Data.run.currentDay + 1;
            int maxDay = registry != null ? registry.MaxDay : int.MaxValue;
            bootstrapper.SaveBridge?.RecordCurrentDayProgress();

            if (nextDay > maxDay)
            {
                while (!manager.TrySaveDayCheckpoint(manager.Data.run.currentDay, true, out string finalError))
                {
                    bool retry = false;
                    bool returnWithoutSaving = false;
                    bootstrapper.ShowCheckpointSaveFailure(
                        () => retry = true,
                        () => returnWithoutSaving = true);
                    if (screenFader != null) yield return StartCoroutine(screenFader.FadeIn());
                    while (!retry && !returnWithoutSaving) yield return null;
                    if (returnWithoutSaving)
                    {
                        bootstrapper.ReturnToMenu();
                        yield break;
                    }
                    if (screenFader != null) yield return StartCoroutine(screenFader.FadeOut());
                    Debug.LogWarning($"[DayTransitionController] Final checkpoint failed: {finalError}. Retrying.");
                }

                PersistentWorldObject.ClearRemovedIds();
                bootstrapper.ReturnToMenu(true);
                yield break;
            }

            while (!manager.TrySaveDayCheckpoint(nextDay, false, out string checkpointError))
            {
                bool retry = false;
                bool returnWithoutSaving = false;
                bootstrapper.ShowCheckpointSaveFailure(
                    () => retry = true,
                    () => returnWithoutSaving = true);
                if (screenFader != null) yield return StartCoroutine(screenFader.FadeIn());
                while (!retry && !returnWithoutSaving) yield return null;
                if (returnWithoutSaving)
                {
                    bootstrapper.ReturnToMenu();
                    yield break;
                }
                if (screenFader != null) yield return StartCoroutine(screenFader.FadeOut());
                Debug.LogWarning($"[DayTransitionController] Day checkpoint failed: {checkpointError}. Retrying.");
            }

            PersistentWorldObject.ClearRemovedIds();
            DayBootstrapper.ContinueGameplayAfterSceneReload();
            Debug.Log($"[DayTransitionController] Advancing to Day {nextDay}. Reloading scene.");
            SceneManager.LoadScene(SceneManager.GetActiveScene().path);
        }
    }
}
