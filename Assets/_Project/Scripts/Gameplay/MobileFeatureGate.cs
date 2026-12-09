using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.HandSigil;
using NightShiftJanitor.Integrations.Adafruit;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// The mobile version leaves out the hand sigil (PC webcam bridge), the Docker sync of the AR task (the AR minigame
    /// runs inside the mobile game, MobileArMinigame) and the Adafruit light bridge; they stay on PC. They are switched off
    /// right after each scene loads, before any of them runs Start, so nothing is placed or connected.
    /// </summary>
    public static class MobileFeatureGate
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!MobilePlatform.IsMobile) return;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            DisablePcOnlyFeatures();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => DisablePcOnlyFeatures();

        private static void DisablePcOnlyFeatures()
        {
            Disable<HandSigilWall>();
            Disable<ArSyncHost>();
            Disable<AdafruitLightBridge>();
        }

        private static void Disable<T>() where T : Behaviour
        {
            foreach (T behaviour in Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                behaviour.enabled = false;
        }
    }
}
