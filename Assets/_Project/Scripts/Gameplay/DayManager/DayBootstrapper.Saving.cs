using System.Collections;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// When the game saves (slots: see <see cref="SaveManager"/>), as in most PC games:
    /// - autosave slot, overwritten by the game: start of each day, the moment the shift starts, every
    ///   <see cref="AutosaveIntervalSeconds"/> of unpaused play (once it is safe), "Lưu và thoát", closing the window;
    /// - three player slots, from the pause menu ("Lưu trò chơi").
    /// Saving always works. When the current moment cannot be saved (a chase, a scare, the elevator ride...), the last
    /// safe moment is saved instead: every few seconds of quiet play a snapshot is kept in memory (never written). With
    /// none yet, "Lưu và thoát" keeps the autosave as it is, and a player slot gets a copy of the autosave.
    /// Autosaves and player saves show "ĐANG LƯU…" on the HUD (<see cref="AutosaveIndicator"/>).
    /// </summary>
    public sealed partial class DayBootstrapper
    {
        const float ShiftStartSaveTimeoutSeconds = 60f;
        const float SafeSnapshotSeconds = 8f;
        /// <summary>5 minutes: the usual autosave interval of PC games that also have manual saves.</summary>
        const float AutosaveIntervalSeconds = 300f;

        /// <summary>What a save keeps right now.</summary>
        public enum SuspendPoint { Now, LastSafeMoment, Checkpoint }

        private static string _loadOnNextScene;
        private Coroutine _shiftStartSave, _safeSnapshots;
        private bool _saveFlowStarted;
        private PlayerSaveData _lastSafe;
        private int _lastSafeDay;
        private float _lastSafeTime;
        private float _playSinceAutosave;
        private AutosaveIndicator _autosaveIndicator;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSaveStatics() => _loadOnNextScene = null;

        private void BeginSaveFlow()
        {
            if (_saveFlowStarted) return;
            _saveFlowStarted = true;
            _lastSafe = null;
            _playSinceAutosave = 0f;
            if (shiftTimeManager != null) shiftTimeManager.ShiftStarted += OnShiftStartedSave;
            Application.quitting += SaveOnQuit;
            SaveManager.SavedAs += OnSaved;
            if (!TryGetComponent(out _autosaveIndicator)) _autosaveIndicator = gameObject.AddComponent<AutosaveIndicator>();
            _safeSnapshots = StartCoroutine(KeepSafeSnapshots());
            if (!string.IsNullOrEmpty(_loadOnNextScene)) StartCoroutine(LoadPendingCheckpoint());
        }

        private void EndSaveFlow()
        {
            if (!_saveFlowStarted) return;
            _saveFlowStarted = false;
            if (shiftTimeManager != null) shiftTimeManager.ShiftStarted -= OnShiftStartedSave;
            Application.quitting -= SaveOnQuit;
            SaveManager.SavedAs -= OnSaved;
            if (_safeSnapshots != null) StopCoroutine(_safeSnapshots);
            _safeSnapshots = null;
        }

        /// <summary>Any autosave restarts the interval; autosaves and player saves show "ĐANG LƯU…".</summary>
        private void OnSaved(SaveKind kind)
        {
            if (kind != SaveKind.Manual) ResetAutosaveTimer();
            if (kind != SaveKind.Suspend && _autosaveIndicator != null) _autosaveIndicator.Show();
        }

        private void ResetAutosaveTimer() => _playSinceAutosave = 0f;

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
                        Debug.Log($"[Save] Shift-start autosave written (day {GetCurrentDay()}).", this);
                    else Debug.LogWarning($"[Save] Shift-start autosave failed: {error}", this);
                    _shiftStartSave = null;
                    yield break;
                }
                yield return new WaitForSecondsRealtime(0.5f);
            }
            Debug.LogWarning($"[Save] No shift-start autosave today: saving stayed unavailable ({reason}).", this);
            _shiftStartSave = null;
        }

        // ── last safe moment and the timed autosave ───────────────────────────

        /// <summary>
        /// Counts unpaused play; every few seconds of quiet play keeps a snapshot in memory, and once the autosave
        /// interval has passed writes the autosave at the next safe moment.
        /// </summary>
        private IEnumerator KeepSafeSnapshots()
        {
            float nextSnapshot = 0f;
            while (true)
            {
                yield return null;
                if (!_gameplayActive || _paused) continue;
                _playSinceAutosave += Time.unscaledDeltaTime;
                bool autosaveDue = _playSinceAutosave >= AutosaveIntervalSeconds;
                if (!autosaveDue && Time.unscaledTime < nextSnapshot) continue;
                nextSnapshot = Time.unscaledTime + (autosaveDue ? 1f : SafeSnapshotSeconds);
                if (!CanSaveCurrent(out _)) continue;
                if (autosaveDue)
                {
                    if (SaveCurrent(SaveKind.Interval, out string error)) Debug.Log("[Save] Timed autosave written.", this);
                    else { Debug.LogWarning($"[Save] Timed autosave failed: {error}", this); ResetAutosaveTimer(); }
                }
                if (TryCaptureCurrent(out PlayerSaveData snapshot, out _))
                {
                    _lastSafe = snapshot;
                    _lastSafeDay = GetCurrentDay();
                    _lastSafeTime = Time.time;
                }
            }
        }

        private bool TryCaptureCurrent(out PlayerSaveData candidate, out string error)
        {
            candidate = null;
            PlayerDataManager manager = PlayerDataManager.Instance;
            if (manager == null || _saveBridge == null)
            {
                error = "The player data or the gameplay save bridge is unavailable.";
                return false;
            }
            candidate = manager.CreateSaveCandidate();
            return _saveBridge.TryCapture(candidate, out error);
        }

        /// <summary>What a save keeps at this moment: this exact spot, the last safe moment, or nothing newer than the autosave.</summary>
        public SuspendPoint GetSuspendPoint(out float secondsAgo)
        {
            secondsAgo = 0f;
            if (CanSaveCurrent(out _)) return SuspendPoint.Now;
            if (_lastSafe != null && _lastSafeDay == GetCurrentDay())
            {
                secondsAgo = Mathf.Max(0f, Time.time - _lastSafeTime);
                return SuspendPoint.LastSafeMoment;
            }
            return SuspendPoint.Checkpoint;
        }

        /// <summary>This moment if it can be saved, else the last safe moment, else null.</summary>
        private PlayerSaveData SnapshotToSave(out string error)
        {
            error = null;
            switch (GetSuspendPoint(out _))
            {
                case SuspendPoint.Now:
                    return TryCaptureCurrent(out PlayerSaveData now, out error) ? now : null;
                case SuspendPoint.LastSafeMoment:
                    return _lastSafe;
                default:
                    return null;
            }
        }

        // ── player slots ──────────────────────────────────────────────────────

        /// <summary>Pause menu "Lưu trò chơi": saves into player slot 1..3; the game goes on.</summary>
        public bool SaveToSlot(int slot, out string error)
        {
            PlayerDataManager manager = PlayerDataManager.Instance;
            if (manager == null) { error = "Player data manager is unavailable."; return false; }
            PlayerSaveData snapshot = SnapshotToSave(out error);
            if (snapshot == null)
            {
                if (!string.IsNullOrEmpty(error)) return false;
                snapshot = SaveManager.Load(SaveManager.AutosaveId);   // nothing newer than the autosave yet
                if (snapshot == null) { error = "There is nothing to save yet."; return false; }
            }
            return manager.TrySaveToSlot(snapshot, slot, out error);
        }

        // ── save and quit ──────────────────────────────────────────────────────

        /// <summary>Pause menu "Lưu và thoát": writes the autosave, then the title.</summary>
        public bool SuspendAndReturnToMenu(out string error)
        {
            if (!WriteSuspend(out error)) return false;
            ReturnToMenu();
            return true;
        }

        private bool WriteSuspend(out string error)
        {
            PlayerSaveData snapshot = SnapshotToSave(out error);
            if (snapshot == null) return string.IsNullOrEmpty(error);   // the autosave already holds everything there is
            PlayerDataManager manager = PlayerDataManager.Instance;
            if (manager == null) { error = "Player data manager is unavailable."; return false; }
            return manager.TrySaveGame(snapshot, SaveKind.Suspend, out error);
        }

        /// <summary>Closing the game window mid-shift keeps the session, like "Lưu và thoát".</summary>
        private void SaveOnQuit()
        {
            if (Application.isEditor) return;   // leaving Play mode is not a player quitting
            if (!_gameplayActive) return;
            if (!WriteSuspend(out string error)) Debug.LogWarning($"[Save] Save on quit failed: {error}");
        }

        // ── retry after Game Over ──────────────────────────────────────────────

        /// <summary>The autosave, when it belongs to the current day.</summary>
        public bool TryGetRetryPoint(out SaveSlotInfo slot)
        {
            slot = SaveManager.GetSlotLayout()[0];
            if (slot != null && !slot.Completed && slot.Day == GetCurrentDay()) return true;
            slot = null;
            return false;
        }

        /// <summary>Game Over: reloads the scene and loads the autosave of the day.</summary>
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
            if (LoadGame(saveId, out string error, out bool dayStartAvailable)) yield break;
            // The player asked to play this day again: when the autosave cannot be resumed, start the day over.
            if (!dayStartAvailable || !LoadGameAtDayStart(saveId, out error))
                Debug.LogWarning($"[Save] Could not load the autosave '{saveId}' to play again: {error}", this);
        }
    }
}
