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
        [Tooltip("Optional: shows \"NGÀY 01\" under the time. Created at runtime when empty.")]
        [SerializeField] private TMP_Text dayText;

        private static readonly Color SoftWhite = new Color32(242, 242, 238, 255);
        private static readonly Color SoftWhiteDim = new Color32(242, 242, 238, 220);

        private void Awake() => ApplyHorrorLayout();

        /// <summary>Top-right clock + day line. Safe to call again; the Editor bakes it into the scene.</summary>
        public void ApplyHorrorLayout()
        {
            if (clockText == null) return;
            // Top-right, plain 24h time with the shift day beneath it.
            RectTransform clock = clockText.rectTransform;
            clock.anchorMin = clock.anchorMax = Vector2.one;
            clock.pivot = Vector2.one;
            clock.anchoredPosition = new Vector2(-48f, -36f);
            clock.sizeDelta = new Vector2(400f, 50f);
            clockText.alignment = TextAlignmentOptions.TopRight;
            clockText.enableAutoSizing = false;
            clockText.fontSize = 45f;
            clockText.characterSpacing = 6f;
            clockText.color = SoftWhite;
            Outline(clockText);

            if (dayText == null) dayText = clockText.transform.Find("DayText")?.GetComponent<TMP_Text>();
            if (dayText == null)
            {
                var go = new GameObject("DayText", typeof(RectTransform), typeof(TextMeshProUGUI));
                go.transform.SetParent(clockText.transform, false);
                dayText = go.GetComponent<TextMeshProUGUI>();
                dayText.font = clockText.font;
                dayText.raycastTarget = false;
            }
            RectTransform day = dayText.rectTransform;
            day.anchorMin = day.anchorMax = new Vector2(1f, 0f);
            day.pivot = Vector2.one;
            day.anchoredPosition = new Vector2(0f, -6f);
            day.sizeDelta = new Vector2(400f, 30f);
            dayText.alignment = TextAlignmentOptions.TopRight;
            dayText.enableAutoSizing = false;
            dayText.fontSize = 21f;
            dayText.characterSpacing = 12f;
            dayText.color = SoftWhiteDim;
            Outline(dayText);
            if (!Application.isPlaying)
            {
                clockText.text = "23:47";
                dayText.text = "NGÀY 01";
            }
        }

        private static void Outline(TMP_Text text) => NightShiftJanitor.UI.HudStyle.Outline(text);

        private void RefreshDay()
        {
            if (dayText == null) return;
            var bootstrapper = NightShiftJanitor.Core.SceneLookup.Find<DayBootstrapper>();
            int dayNumber = bootstrapper != null ? Mathf.Max(1, bootstrapper.CurrentDay) : 1;
            dayText.text = NightShiftJanitor.Localization.GameLocalization.Pair($"NGÀY {dayNumber:D2}", $"DAY {dayNumber:D2}");
        }

        private void OnEnable()
        {
            // "NGÀY 03" / "DAY 03" follows a language switch (also mid-shift from the pause menu).
            NightShiftJanitor.Localization.GameLocalization.Changed += RefreshDay;
            if (eventChannel == null) return;
            eventChannel.OnPhaseChanged += HandlePhaseChanged;
            eventChannel.OnTimeProgress += HandleTimeProgress;
        }

        private void OnDisable()
        {
            NightShiftJanitor.Localization.GameLocalization.Changed -= RefreshDay;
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
                clockText.text = FormatHour24(payload.GameHour);
        }

        // ─── Helpers ──────────────────────────────────────────────────────────

        private void SetWaiting(bool waiting)
        {
            if (clockText       != null) clockText.gameObject.SetActive(!waiting);
            if (!waiting) RefreshDay();
            if (waitingIndicator != null) waitingIndicator.SetActive(waiting);
        }

        /// <summary>
        /// Decimal 24-h hour (e.g. 20.5) → "08:30 PM".
        /// Pure static — easily unit-testable without Unity.
        /// </summary>
        public static string FormatHour24(float hour)
        {
            int total = Mathf.FloorToInt(Mathf.Repeat(Mathf.Max(0f, hour), 24f) * 60f) % 1440;
            return $"{total / 60:D2}:{total % 60:D2}";
        }

        public static string FormatHour(float hour)
        {
            int total  = Mathf.FloorToInt(Mathf.Repeat(Mathf.Max(0f, hour), 24f) * 60f) % 1440;
            int hh24   = total / 60;
            int mm     = total % 60;
            int hh12   = hh24 % 12;
            if (hh12 == 0) hh12 = 12;
            return $"{hh12:D2}:{mm:D2} {(hh24 >= 12 ? "PM" : "AM")}";
        }
    }
}
