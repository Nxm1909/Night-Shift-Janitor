using System.Collections;
using System.Linq;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// When the game saves (see <see cref="SaveKind"/>), modelled on shift-based horror games:
    /// - start of each day: the day checkpoint (PlayerDataManager.TrySaveDayCheckpoint, new game);
    /// - as soon as the shift starts on the work floor: the shift-start checkpoint, the retry point after dying;
    /// - "save and quit" from the pause menu, or closing the game window: one suspend save, deleted when it is loaded,
    ///   so it can pause a session but not be reloaded to retry a dangerous moment.
    /// There is no free save mid-shift any more. Game Over offers to play again from the latest checkpoint of the day.
    /// </summary>
    public sealed partial class DayBootstrapper
    {
        const float ShiftStartSaveTimeoutSeconds = 60f;

        private static string _loadOnNextScene;
        private Coroutine _shiftStartSave;
        private bool _saveFlowStarted;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSaveStatics() => _loadOnNextScene = null;

        private void BeginSaveFlow()
        {
            if (_saveFlowStarted) return;
            _saveFlowStarted = true;
            if (shiftTimeManager != null) shiftTimeManager.ShiftStarted += OnShiftStartedSave;
            Application.quitting += SaveOnQuit;
            if (!string.IsNullOrEmpty(_loadOnNextScene)) StartCoroutine(LoadPendingCheckpoint());
        }

        private void EndSaveFlow()
        {
            if (!_saveFlowStarted) return;
            _saveFlowStarted = false;
            if (shiftTimeManager != null) shiftTimeManager.ShiftStarted -= OnShiftStartedSave;
            Application.quitting -= SaveOnQuit;
        }

        // ── shift-start checkpoint ─────────────────────────────────────────────

        /// <summary>Only a real shift start (leaving the elevator) saves; restoring a save mid-shift does not.</summary>
        private void OnShiftStartedSave()
        {
            if (_shiftStartSave != null) StopCoroutine(_shiftStartSave);
            _shiftStartSave = StartCoroutine(SaveWhenShiftStartSettles());
        }

        /// <summary>Saves as soon as saving is allowed (not paused, no scare or cutscene running), for up to a minute.</summary>
        private IEnumerator SaveWhenShiftStartSettles()
        {
            float until = Time.unscaledTime + ShiftStartSaveTimeoutSeconds;
            string reason = null;
            while (Time.unscaledTime < until)
            {
                if (_gameplayActive && !_paused && CanSaveCurrent(out reason))
                {
                    if (SaveCurrent(SaveKind.ShiftStart, out string error))
                        Debug.Log($"[Save] Shift-start checkpoint written (day {GetCurrentDay()}).", this);
                    else Debug.LogWarning($"[Save] Shift-start checkpoint failed: {error}", this);
                    _shiftStartSave = null;
                    yield break;
                }
                yield return new WaitForSecondsRealtime(0.5f);
            }
            Debug.LogWarning($"[Save] No shift-start checkpoint today: saving stayed unavailable ({reason}).", this);
            _shiftStartSave = null;
        }

        // ── save and quit ──────────────────────────────────────────────────────

        /// <summary>Pause menu "save and quit": one suspend save, then back to the title.</summary>
        public bool SuspendAndReturnToMenu(out string error)
        {
            if (!SaveCurrent(SaveKind.Suspend, out error)) return false;
            ReturnToMenu();
            return true;
        }

        /// <summary>Closing the game window mid-shift keeps the session, like "save and quit".</summary>
        private void SaveOnQuit()
        {
            if (Application.isEditor) return;   // leaving Play mode is not a player quitting
            if (!_gameplayActive || !CanSaveCurrent(out _)) return;
            if (!SaveCurrent(SaveKind.Suspend, out string error)) Debug.LogWarning($"[Save] Save on quit failed: {error}");
        }

        /// <summary>A suspend save is used once: it is deleted as soon as it has been loaded.</summary>
        private static void ConsumeIfSuspend(string saveId, SaveKind kind)
        {
            if (kind != SaveKind.Suspend) return;
            if (SaveManager.Delete(saveId)) Debug.Log($"[Save] Suspend save '{saveId}' loaded and removed (one use).");
        }

        // ── retry after Game Over ──────────────────────────────────────────────

        /// <summary>The newest checkpoint of the current day (shift start, else start of the day), if any.</summary>
        public bool TryGetRetryPoint(out SaveSlotInfo slot)
        {
            int day = GetCurrentDay();
            slot = SaveManager.GetSaveSlots().FirstOrDefault(s => !s.Completed && s.Day == day &&
                (s.Kind == SaveKind.ShiftStart || s.Kind == SaveKind.DayStart));
            return slot != null;
        }

        /// <summary>Game Over: reloads the scene and loads the latest checkpoint of the day.</summary>
        public void RetryFromCheckpoint()
        {
            _loadOnNextScene = TryGetRetryPoint(out SaveSlotInfo slot) ? slot.SaveId : null;
            ReturnToMenu();
        }

        private IEnumerator LoadPendingCheckpoint()
        {
            yield return null;   // every Start has run, as when the player picks a save on the title screen
            string saveId = _loadOnNextScene;
            _loadOnNextScene = null;
            if (_gameplayActive || string.IsNullOrEmpty(saveId)) yield break;
            if (!LoadGame(saveId, out string error))
                Debug.LogWarning($"[Save] Could not load the checkpoint '{saveId}' to play again: {error}", this);
        }
    }
}
