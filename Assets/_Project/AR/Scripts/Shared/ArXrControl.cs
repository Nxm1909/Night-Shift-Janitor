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
        /// else the reason. Whether this phone really supports ARCore (or must install Google Play Services for AR) is
        /// handled by the ARSession of the AR scene: the minigame reports an unsupported device and returns to the game.</summary>
        public static IEnumerator Start(Action<string> done)
        {
            var manager = Manager;
            if (manager == null)
            {
                done("bản build này không có thiết lập XR");
                yield break;
            }
            if (!manager.isInitializationComplete) yield return manager.InitializeLoader();
            if (manager.activeLoader == null)
            {
                done("không khởi động được ARCore");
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
