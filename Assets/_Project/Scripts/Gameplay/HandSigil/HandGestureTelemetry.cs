using NightShiftJanitor.AR.Gestures;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.HandSigil
{
    /// <summary>
    /// What the webcam hand tracking sees, for the Adafruit IO dashboard (AdafruitLightBridge publishes it during a
    /// shift). Numbers and labels only, never images.
    /// </summary>
    public static class HandGestureTelemetry
    {
        public enum CameraState { Off, Starting, NoHand, Tracking, Error }

        public static CameraState Camera { get; private set; }
        /// <summary>The settled gesture (three agreeing frames), None without a hand.</summary>
        public static GestureClass Gesture { get; private set; }
        /// <summary>Model probability of <see cref="Gesture"/>, 0..1 (0 without a hand).</summary>
        public static float Confidence { get; private set; }
        public static int SessionSigilAttempts { get; private set; }
        public static int SessionSigilsSolved { get; private set; }
        /// <summary>
        /// Accuracy of the drawing on the panel against the wall's sigil, 0..100, updated while drawing (50 and up
        /// passes); -1 before the first drawing panel of the session.
        /// </summary>
        public static float MatchPercent { get; private set; } = -1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Camera = CameraState.Off;
            Gesture = GestureClass.None;
            Confidence = 0f;
            SessionSigilAttempts = SessionSigilsSolved = 0;
            MatchPercent = -1f;
        }

        internal static void ReportCamera(CameraState camera, GestureClass gesture, float confidence)
        {
            Camera = camera;
            bool tracking = camera == CameraState.Tracking;
            Gesture = tracking ? gesture : GestureClass.None;
            Confidence = tracking ? Mathf.Clamp01(confidence) : 0f;
        }

        /// <param name="distance">Point-cloud distance to the wall's sigil (lower is closer); null without ink.</param>
        public static void ReportSigilAttempt(bool solved, float? distance, float maxDistance)
        {
            SessionSigilAttempts++;
            if (solved) SessionSigilsSolved++;
            ReportLiveMatch(distance, maxDistance);
        }

        /// <param name="distance">Point-cloud distance to the wall's sigil; null with nothing drawn.</param>
        public static void ReportLiveMatch(float? distance, float maxDistance)
        {
            // The pass limit maps to 50%: a perfect copy is 100, twice the limit (a scribble, another shape) is 0.
            MatchPercent = distance.HasValue && maxDistance > 0f
                ? 100f * Mathf.Clamp01(1f - distance.Value / (2f * maxDistance))
                : 0f;
        }

        /// <summary>Dashboard text for the camera, Vietnamese like the rest of the dashboard.</summary>
        public static string CameraLabel => Camera switch
        {
            CameraState.Starting => "Đang bật camera",
            CameraState.NoHand => "Không thấy tay",
            CameraState.Tracking => "Đang nhận diện",
            CameraState.Error => "Lỗi camera",
            _ => "Tắt"
        };

        public static string GestureLabel => Gesture switch
        {
            GestureClass.Open => "Bàn tay mở",
            GestureClass.Fist => "Nắm tay",
            GestureClass.Pinch => "Chụm tay (vẽ)",
            _ => "Không có"
        };
    }
}
