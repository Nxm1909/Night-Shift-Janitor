using UnityEngine;
using NightShiftJanitor.UI;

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
    public sealed class DayBootstrapper : MonoBehaviour
    {
        [Header("Day Configuration")]
        [SerializeField] private DayConfigRegistry registry;

        [Header("Scene References")]
        [SerializeField] private ShiftTimeManager shiftTimeManager;
        [SerializeField] private DaySplashUI      daySplashUI;
        [SerializeField] private ScreenFader      screenFader;

        private void Start()
        {
            int day = GetCurrentDay();

            // 1. Inject the correct ShiftConfig before any shift logic runs.
            ShiftConfig config = registry != null ? registry.GetConfig(day) : null;
            if (config != null)
                shiftTimeManager.InjectConfig(config);
            else
                Debug.LogWarning("[DayBootstrapper] Could not retrieve a ShiftConfig — shift may not start correctly.", this);

            // 2. Show "Day X" splash (auto-fades internally).
            if (daySplashUI != null)
                daySplashUI.Show(day);

            // 3. Fade the screen in from black (covers the scene-load flash).
            if (screenFader != null)
                StartCoroutine(screenFader.FadeIn());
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
                PlayerDataManager.Instance.Data.run.currentDay = targetDay;
                PlayerDataManager.Instance.SaveGame();
            }

            Debug.Log($"[DayBootstrapper] Dev jump to Day {targetDay}. Reloading scene.");
            UnityEngine.SceneManagement.SceneManager.LoadScene(
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
        }
    }
}
