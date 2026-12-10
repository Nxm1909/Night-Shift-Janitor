using System;
using System.Collections;
using UnityEngine.XR.Management;

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// Starts and stops ARCore on demand. The mobile game is built with the ARCore loader but without starting XR at
    /// launch, so the game runs without AR until the player opens the AR minigame, and AR is shut down again after it.
    /// </summary>
    public static class ArXrControl
    {
        static XRManagerSettings Manager => XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;

        public static bool Running => Manager != null && Manager.isInitializationComplete;

        /// <summary>Initialises the AR loader and starts the subsystems; <paramref name="done"/> gets null on success,
        /// else the reason (in both languages, resolved where it is shown). Whether this phone really supports ARCore (or must install Google Play Services for AR) is
        /// handled by the ARSession of the AR scene: the minigame reports an unsupported device and returns to the game.</summary>
        public static IEnumerator Start(Action<ArPhrase> done)
        {
            var manager = Manager;
            if (manager == null)
            {
                done(new ArPhrase("bản build này không có thiết lập XR", "this build has no XR setup"));
                yield break;
            }
            if (!manager.isInitializationComplete) yield return manager.InitializeLoader();
            if (manager.activeLoader == null)
            {
                done(new ArPhrase("không khởi động được ARCore", "ARCore could not start"));
                yield break;
            }


            manager.StartSubsystems();
            done(null);
        }

        public static void Stop()
        {
            var manager = Manager;
            if (manager == null || !manager.isInitializationComplete) return;
            manager.StopSubsystems();
            manager.DeinitializeLoader();
        }
    }
}
