using UnityEngine;
using NightShiftJanitor.UI;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Gameplay.Items;
using NightShiftJanitor.Save;
using System.Collections.Generic;
using System.Collections;
using System;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Runs once at scene start (Start) to wire the correct per-day ShiftConfig
    /// into ShiftTimeManager, then kicks off the Day splash and screen fade-in.
    ///
    /// Execution order guarantee:
    ///   All Awake() calls finish first (ShiftTimeManager caches eventChannel, _clock stays null).
    ///   DayBootstrapper.Start() → InjectConfig() → _clock is built.
    ///   Player can only interact with TempShiftTrigger / Elevator after the splash fades
    ///   (~3 s), so TryStartShift() is always called after InjectConfig().
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/TimeShift/Day Bootstrapper")]
    [DefaultExecutionOrder(-10000)]
    public sealed class DayBootstrapper : MonoBehaviour
    {
        [Header("Day Configuration")]
        [SerializeField] private DayConfigRegistry registry;

        [Header("Scene References")]
        [SerializeField] private ShiftTimeManager shiftTimeManager;
        [SerializeField] private DaySplashUI      daySplashUI;
        [SerializeField] private ScreenFader      screenFader;

        [Header("Menu Audio")]
        [SerializeField] private MenuScreenView menuViewPrefab;
        [SerializeField] private AudioClip menuAmbientClip;
        [SerializeField] private AudioClip menuButtonHoverClip;
        [SerializeField] private AudioClip menuButtonClickClip;
        [SerializeField] private AudioSource menuMusicSource;
        [SerializeField] private AudioSource menuButtonSource;

        private MenuScreenController _menu;
        private PlayerController _player;
        private PlayerMovement _movement;
        private StressEffectsController _stressEffects;
        private AbnormalEventDirector _abnormalDirector;
        private InventorySystem _inventory;
        private MissionSystem _mission;
        private GameplaySaveBridge _saveBridge;
        private float _timeScaleBeforePause = 1f;
        private bool _gameplayActive;
        private bool _paused;
        private static bool _startGameplayOnNextLoad;
        private static bool _showCompletionNoticeOnNextMenu;
        private bool _gameOverMenuShown;
        private Coroutine _resumeRoutine;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetTransientStatics()
        {
            _startGameplayOnNextLoad = false;
            _showCompletionNoticeOnNextMenu = false;
        }

        public bool IsGameplayActive => _gameplayActive;
        public bool IsGameplayPaused => _paused;
        public GameplaySaveBridge SaveBridge => _saveBridge;
        public event Action GameplaySessionStarted;
        public static bool StartGameplayOnNextLoad => _startGameplayOnNextLoad;

        private void Awake()
        {
            _timeScaleBeforePause = Time.timeScale > 0f ? Time.timeScale : 1f;
            PlayerInputs.MenuEntryRequested = !_startGameplayOnNextLoad;
            Time.timeScale = 0f;
            AudioListener.pause = true;
        }

        private void Start()
        {
            _player = FindAnyObjectByType<PlayerController>();
            _movement = FindAnyObjectByType<PlayerMovement>();
            _stressEffects = FindAnyObjectByType<StressEffectsController>();
            _abnormalDirector = FindAnyObjectByType<AbnormalEventDirector>();
            _inventory = FindAnyObjectByType<InventorySystem>();
            _mission = FindAnyObjectByType<MissionSystem>();
            _menu = new GameObject("MenuScreenUI").AddComponent<MenuScreenController>();
            _menu.transform.SetParent(transform, false);
            _menu.ConfigureViewPrefab(menuViewPrefab);
            _menu.ConfigureAudio(menuAmbientClip, menuButtonHoverClip, menuButtonClickClip,
                menuMusicSource, menuButtonSource);
            _menu.Initialize(this);
            GameObject bridgeObject = new GameObject("GameplaySaveBridge");
            bridgeObject.transform.SetParent(transform, false);
            _saveBridge = bridgeObject.AddComponent<GameplaySaveBridge>();
            _saveBridge.Initialize(this);
            if (_showCompletionNoticeOnNextMenu)
            {
                _showCompletionNoticeOnNextMenu = false;
                _menu.ShowCompletionNotice();
            }

            int day = GetCurrentDay();
            InjectDay(day);

            if (_startGameplayOnNextLoad)
            {
                _startGameplayOnNextLoad = false;
                EnterGameplay(true);
            }
            else
            {
                if (PlayerInputs.Instance != null) PlayerInputs.Instance.SwitchUIActionMap();
                if (_stressEffects != null) _stressEffects.SetGameplayPaused(true);
                if (_abnormalDirector != null) _abnormalDirector.SetGameplayPaused(true);
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        private void Update()
        {
            if (_stressEffects != null && (_stressEffects.IsFaintSequenceStarted || _stressEffects.IsGameOverVisible))
                _abnormalDirector?.SetGameplayPaused(true);
            if (!_gameOverMenuShown && _stressEffects != null && _stressEffects.IsGameOverVisible)
            {
                _gameOverMenuShown = true;
                _menu?.ShowGameOver();
            }
        }

        private void InjectDay(int day)
        {
            ShiftConfig config = registry != null ? registry.GetConfig(day) : null;
            if (config != null && shiftTimeManager != null) shiftTimeManager.InjectConfig(config);
            else Debug.LogWarning("[DayBootstrapper] Day configuration or ShiftTimeManager is missing.", this);
        }

        public bool BeginNewGame(out string error)
        {
            PlayerDataManager manager = PlayerDataManager.Instance;
            if (manager == null)
            {
                error = "Player data manager is unavailable.";
                return false;
            }
            if (!manager.TryNewGame(out error)) return false;
            _saveBridge?.ResetForNewGame();
            InjectDay(1);
            EnterGameplay(true);
            return true;
        }

        public bool LoadGame(string saveId, out string error)
        {
            PlayerDataManager manager = PlayerDataManager.Instance;
            if (manager == null)
            {
                error = "Player data manager is unavailable.";
                return false;
            }
            if (!manager.TryLoadGame(saveId, out error)) return false;
            if (manager.Data.run != null && manager.Data.run.completed)
            {
                manager.CancelPendingRestore();
                error = "This run is already completed and cannot be resumed.";
                return false;
            }
            InjectDay(manager.Data.run.currentDay);
            if (manager.Data.gameplay.hasResumeState && (_saveBridge == null || !_saveBridge.TryRestore(manager.Data, out error)))
            {
                manager.CancelPendingRestore();
                return false;
            }
            manager.CompletePendingRestore();
            EnterGameplay(!manager.Data.gameplay.hasResumeState);
            return true;
        }

        public bool SaveCurrent(out string error)
        {
            PlayerDataManager manager = PlayerDataManager.Instance;
            if (manager == null)
            {
                error = "Player data manager is unavailable.";
                return false;
            }

            if (_saveBridge == null)
            {
                error = "The gameplay save bridge is unavailable.";
                return false;
            }
            PlayerSaveData candidate = manager.CreateSaveCandidate();
            if (!_saveBridge.TryCapture(candidate, out error)) return false;
            return manager.TrySaveGame(candidate, out error);
        }

        public bool CanSaveCurrent(out string reason)
        {
            if (_saveBridge == null)
            {
                reason = "The gameplay save bridge is unavailable.";
                return false;
            }
            return _saveBridge.CanSave(out reason);
        }

        public bool CanPauseGameplay
        {
            get
            {
                if (!_gameplayActive || _paused || (_stressEffects != null &&
                    (_stressEffects.IsFaintSequenceStarted || _stressEffects.IsGameOverVisible))) return false;
                return FindAnyObjectByType<DayTransitionController>()?.IsTransitioning != true;
            }
        }

        private void EnterGameplay(bool showDaySplash)
        {
            _gameplayActive = true;
            _paused = false;
            PlayerInputs.MenuEntryRequested = false;
            if (_menu != null) _menu.SetGameplayVisible(true);
            if (_player != null) _player.enabled = true;
            if (PlayerInputs.Instance != null) PlayerInputs.Instance.SwitchPlayerActionMap();
            if (_stressEffects != null) _stressEffects.SetGameplayPaused(false);
            if (_abnormalDirector != null) _abnormalDirector.SetGameplayPaused(false);
            AudioListener.pause = false;
            Time.timeScale = _timeScaleBeforePause > 0f ? _timeScaleBeforePause : 1f;
            if (showDaySplash && daySplashUI != null) daySplashUI.Show(GetCurrentDay());
            if (screenFader != null) StartCoroutine(screenFader.FadeIn());
            GameplaySessionStarted?.Invoke();
        }

        public void PauseGameplay()
        {
            if (!CanPauseGameplay) return;
            _paused = true;
            _timeScaleBeforePause = Time.timeScale;
            PlayerInteraction interaction = _player != null ? _player.GetComponent<PlayerInteraction>() : null;
            interaction?.CancelCurrentInteraction();
            PlayerInputs.Instance?.ClearBufferedInputs();
            if (_player != null) _player.enabled = false;
            if (PlayerInputs.Instance != null) PlayerInputs.Instance.SwitchUIActionMap();
            if (_stressEffects != null) _stressEffects.SetGameplayPaused(true);
            if (_abnormalDirector != null) _abnormalDirector.SetGameplayPaused(true);
            Time.timeScale = 0f;
            AudioListener.pause = true;
        }

        public void ResumeGameplay()
        {
            if (!_gameplayActive || !_paused || _resumeRoutine != null) return;
            _resumeRoutine = StartCoroutine(ResumeWhenControlsAreReleased());
        }

        private IEnumerator ResumeWhenControlsAreReleased()
        {
            while (PlayerInputs.HasAnyPhysicalButtonPressed()) yield return null;
            _paused = false;
            if (_player != null) _player.enabled = true;
            if (PlayerInputs.Instance != null) PlayerInputs.Instance.SwitchPlayerActionMap();
            if (_stressEffects != null) _stressEffects.SetGameplayPaused(false);
            if (_abnormalDirector != null) _abnormalDirector.SetGameplayPaused(false);
            AudioListener.pause = false;
            Time.timeScale = _timeScaleBeforePause > 0f ? _timeScaleBeforePause : 1f;
            _resumeRoutine = null;
        }

        public void ReturnToMenu(bool showCompletionNotice = false)
        {
            _gameplayActive = false;
            _paused = false;
            _startGameplayOnNextLoad = false;
            _showCompletionNoticeOnNextMenu = showCompletionNotice;
            PlayerInputs.MenuEntryRequested = true;
            _abnormalDirector?.SetGameplayPaused(true);
            Time.timeScale = 0f;
            AudioListener.pause = false;
            SceneManager.LoadScene(SceneManager.GetActiveScene().path);
        }

        public static void ContinueGameplayAfterSceneReload()
        {
            _startGameplayOnNextLoad = true;
        }

        public void ShowCheckpointSaveFailure(System.Action retry, System.Action returnWithoutSaving)
        {
            _menu?.ShowCheckpointSaveFailure(retry, returnWithoutSaving);
        }

        private static int GetCurrentDay()
        {
            if (PlayerDataManager.Instance != null)
                return PlayerDataManager.Instance.Data.run.currentDay;

            Debug.LogWarning("[DayBootstrapper] PlayerDataManager not found — defaulting to Day 1.");
            return 1;
        }

        public int DevCurrentDay => GetCurrentDay();
        public int CurrentDay => GetCurrentDay();
        public int DevMaxDay => registry != null ? registry.MaxDay : 1;

        public void DevSetDayAndReload(int targetDay)
        {
            targetDay = Mathf.Clamp(targetDay, 1, Mathf.Max(1, DevMaxDay));
            if (PlayerDataManager.Instance != null)
            {
                if (!PlayerDataManager.Instance.TrySaveDayCheckpoint(targetDay, false, out string error))
                {
                    Debug.LogWarning($"[DayBootstrapper] Could not write developer day checkpoint: {error}");
                    return;
                }
            }

            Debug.Log($"[DayBootstrapper] Dev jump to Day {targetDay}. Reloading scene.");
            PersistentWorldObject.ClearRemovedIds();
            _startGameplayOnNextLoad = true;
            UnityEngine.SceneManagement.SceneManager.LoadScene(
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
        }
    }
}
