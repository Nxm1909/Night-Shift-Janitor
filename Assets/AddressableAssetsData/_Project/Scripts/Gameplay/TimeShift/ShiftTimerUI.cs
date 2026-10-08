using TMPro;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Subscribes to ShiftEventChannel and drives the in-game clock display.
    ///   PREPARING    → clock hidden, waitingIndicator shown.
    ///   IN_PROGRESS  → clock visible, updates each frame via OnTimeProgress.
    ///   ENDED        → clock frozen at end time, waitingIndicator hidden.
    /// Never reads GameClock directly — all data comes through the event channel.
    /// </summary>
    public sealed class ShiftTimerUI : MonoBehaviour
    {
        [Header("Events")]
        [SerializeField] private ShiftEventChannel eventChannel;

        [Header("UI Elements")]
        [SerializeField] private TMP_Text   clockText;
        [SerializeField] private GameObject waitingIndicator;

        private void OnEnable()
        {
            if (eventChannel == null) return;
            eventChannel.OnPhaseChanged += HandlePhaseChanged;
            eventChannel.OnTimeProgress += HandleTimeProgress;
        }

        private void OnDisable()
        {
            if (eventChannel == null) return;
            eventChannel.OnPhaseChanged -= HandlePhaseChanged;
            eventChannel.OnTimeProgress -= HandleTimeProgress;
        }

        private void Start() => SetWaiting(true);

        // ─── Handlers ─────────────────────────────────────────────────────────

        private void HandlePhaseChanged(ShiftPhase phase)
        {
            switch (phase)
            {
                case ShiftPhase.PREPARING:    SetWaiting(true);  break;
                case ShiftPhase.IN_PROGRESS:  SetWaiting(false); break;
                case ShiftPhase.ENDED:
                    if (waitingIndicator != null) waitingIndicator.SetActive(false);
                    break;
            }
        }

        private void HandleTimeProgress(TimePayload payload)
        {
            if (clockText != null)
                clockText.text = FormatHour(payload.GameHour);
        }

        // ─── Helpers ──────────────────────────────────────────────────────────

        private void SetWaiting(bool waiting)
        {
            if (clockText       != null) clockText.gameObject.SetActive(!waiting);
            if (waitingIndicator != null) waitingIndicator.SetActive(waiting);
        }

        /// <summary>
        /// Decimal 24-h hour (e.g. 20.5) → "08:30 PM".
        /// Pure static — easily unit-testable without Unity.
        /// </summary>
        public static string FormatHour(float hour)
        {
            hour = Mathf.Clamp(hour, 0f, 23.999f);
            int total  = Mathf.FloorToInt(hour * 60f);
            int hh24   = total / 60;
            int mm     = total % 60;
            int hh12   = hh24 % 12;
            if (hh12 == 0) hh12 = 12;
            return $"{hh12:D2}:{mm:D2} {(hh24 >= 12 ? "PM" : "AM")}";
        }
    }
}
