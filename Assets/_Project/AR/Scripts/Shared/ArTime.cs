using UnityEngine;

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// Clock of the AR minigame. Inside the mobile game it runs while the game is paused (Time.timeScale = 0), so the
    /// minigame always uses real time; in the stand-alone AR app the two clocks are the same.
    /// </summary>
    public static class ArTime
    {
        public static float Now => Time.unscaledTime;
        /// <summary>Seconds since the last frame, capped so a hitch (scene load, permission dialog) is not one huge step.</summary>
        public static float Delta => Mathf.Min(Time.unscaledDeltaTime, 0.1f);
    }
}
