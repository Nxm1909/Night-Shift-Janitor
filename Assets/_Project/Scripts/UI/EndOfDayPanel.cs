using TMPro;
using UnityEngine;
using NightShiftJanitor.Gameplay.TimeShift;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Displays an end-of-shift summary when ShiftEventChannel.OnShiftEnded fires.
    /// Reads stress and economy data from PlayerDataManager (read-only).
    ///
    /// Visibility is controlled via CanvasGroup (alpha + blocksRaycasts),
    /// so the GameObject must stay ACTIVE in the scene at all times — this ensures
    /// Awake() runs and the event subscription is registered even before the shift ends.
    ///
    /// Setup:
    ///   - Keep the root GameObject ACTIVE in the Hierarchy.
    ///   - Assign ShiftEventChannel SO and the three TMP_Text labels.
    ///   - Attach a CanvasGroup to this GameObject.
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/UI/End Of Day Panel")]
    [RequireComponent(typeof(CanvasGroup))]
    public sealed class EndOfDayPanel : MonoBehaviour
    {
        [Header("Events")]
        [SerializeField] private ShiftEventChannel eventChannel;

        [Header("Labels")]
        [SerializeField] private TMP_Text dayText;
        [SerializeField] private TMP_Text stressText;
        [SerializeField] private TMP_Text moneyText;

        private CanvasGroup _canvasGroup;

        // ─── Lifecycle ────────────────────────────────────────────────────────

        private void Awake()
        {
            _canvasGroup = GetComponent<CanvasGroup>();
            HideImmediate(); // start hidden, but GameObject stays active

            // Subscribe here so we receive events even before the panel is "shown".
            if (eventChannel != null)
                eventChannel.OnShiftEnded += Show;
        }

        private void OnDestroy()
        {
            if (eventChannel != null)
                eventChannel.OnShiftEnded -= Show;
        }

        // ─── Public API ───────────────────────────────────────────────────────

        /// <summary>Called by DayTransitionController or externally to hide the panel.</summary>
        public void Hide()
        {
            HideImmediate();
        }

        // ─── Private ──────────────────────────────────────────────────────────

        private void Show()
        {
            PlayerSaveData data = PlayerDataManager.Instance != null
                ? PlayerDataManager.Instance.Data
                : null;

            if (dayText != null)
                dayText.text = data != null
                    ? $"Day {data.run.currentDay} Complete"
                    : "Day Complete";

            if (stressText != null)
                stressText.text = data != null
                    ? $"Stress: {data.stress.currentStress}"
                    : "Stress: --";

            if (moneyText != null)
                moneyText.text = data != null
                    ? $"Earned: ${data.economy.money}"
                    : "Earned: --";

            _canvasGroup.alpha          = 1f;
            _canvasGroup.blocksRaycasts = true;
            _canvasGroup.interactable   = true;
        }

        private void HideImmediate()
        {
            if (_canvasGroup == null)
                _canvasGroup = GetComponent<CanvasGroup>();

            _canvasGroup.alpha          = 0f;
            _canvasGroup.blocksRaycasts = false;
            _canvasGroup.interactable   = false;
        }
    }
}
