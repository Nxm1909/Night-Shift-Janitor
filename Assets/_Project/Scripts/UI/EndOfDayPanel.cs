using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;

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
        [SerializeField] private AudioClip transitionSfx;
        [SerializeField, Range(0f, 1f)] private float transitionVolume = 0.8f;

        private CanvasGroup _canvasGroup;
        private RectTransform _note;
        // Above every gameplay canvas (HUD 0, task note 5, shop 10, game over 20) so nothing covers the summary;
        // below dialogue (50) and the menus (100).
        private const int SummarySortingOrder = 30;

        // ─── Lifecycle ────────────────────────────────────────────────────────

        private void Awake()
        {
            NightShiftJanitor.Localization.GameLocalization.Changed += RefreshLanguage;
            _canvasGroup = GetComponent<CanvasGroup>();
            HideImmediate(); // start hidden, but GameObject stays active

            // Subscribe here so we receive events even before the panel is "shown".
            if (eventChannel != null)
                eventChannel.OnShiftEnded += Show;
        }

        private void OnDestroy()
        {
            NightShiftJanitor.Localization.GameLocalization.Changed -= RefreshLanguage;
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
            // A task note opened from the notebook (where "Kết thúc ca" is pressed) must not stay over the summary.
            foreach (MissionPreview preview in FindObjectsByType<MissionPreview>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (preview.IsOpen) preview.HideForShiftEnd();
            RaiseAboveGameplay();
            HorrorScreens.HideGameplayHud(this);
            if (_canvasGroup.alpha <= 0f) UITransitionAudio.Play(transitionSfx, transitionVolume);
            RefreshLabels();
            _canvasGroup.alpha = 1f;
            _canvasGroup.blocksRaycasts = true;
            _canvasGroup.interactable = true;
        }

        private void RefreshLanguage()
        {
            if (_canvasGroup != null && _canvasGroup.alpha > 0f) RefreshLabels();
        }

        private void RefreshLabels()
        {
            PlayerSaveData data = PlayerDataManager.Instance != null
                ? PlayerDataManager.Instance.Data
                : null;
            BuildShiftNote(data);

            if (dayText != null)
                dayText.text = data != null
                    ? NightShiftJanitor.Localization.GameLocalization.Format("Hoàn thành ngày {0}", data.run.currentDay)
                    : NightShiftJanitor.Localization.GameLocalization.Text("Hoàn thành ngày");

            if (stressText != null)
                stressText.text = data != null
                    ? NightShiftJanitor.Localization.GameLocalization.Format("Căng thẳng: {0}", data.stress.currentStress)
                    : NightShiftJanitor.Localization.GameLocalization.Format("Căng thẳng: {0}", "--");

            if (moneyText != null)
                moneyText.text = data != null
                    ? NightShiftJanitor.Localization.GameLocalization.Format("Thu nhập: ${0}", data.economy.money)
                    : NightShiftJanitor.Localization.GameLocalization.Format("Thu nhập: ${0}", "--");
        }

        /// <summary>
        /// The summary is written on the same shift note the player accepted the shift on:
        /// crossed-off tasks, stress, the wage, a signature and an "ĐÃ RA VỀ" stamp.
        /// </summary>
        private void BuildShiftNote(PlayerSaveData data)
        {
            foreach (TMP_Text old in new[] { dayText, stressText, moneyText })
                if (old != null) old.enabled = false;
            if (TryGetComponent(out Image backdrop))
            {
                backdrop.enabled = true;
                backdrop.sprite = null;
                backdrop.color = new Color32(0, 0, 0, 225);
            }

            if (_note == null)
            {
                _note = HorrorScreens.Note(transform, "ShiftNote", 600f);
                HorrorScreens.Place(_note, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 10f), _note.sizeDelta);
                _note.localRotation = Quaternion.Euler(0f, 0f, 1.4f);
            }

            int day = data != null ? data.run.currentDay : 1;
            var rows = new List<HorrorScreens.NoteRow>();
            var missions = NightShiftJanitor.Core.SceneLookup.Find<MissionSystem>();
            if (missions != null)
            {
                foreach (MissionObjectiveState state in missions.ObjectiveStates)
                {
                    if (!missions.IsObjectiveVisible(state)) continue;
                    var definition = state.Defintion;
                    string count = definition.displayMode == ObjectiveDisplayMode.Count
                        ? $"{state.CurrentProgress:0}/{definition.TargetAmount}" : string.Empty;
                    rows.Add(new HorrorScreens.NoteRow(definition.LocalizedDescription, count, state.IsCompleted));
                }
            }

            var stress = NightShiftJanitor.Core.SceneLookup.Find<StressSystem>();
            string stressValue = stress != null && stress.IsReady ? $"{Mathf.RoundToInt(stress.NormalizedStress * 100f)}%"
                : data != null ? data.stress.currentStress.ToString() : "--";
            rows.Add(new HorrorScreens.NoteRow(GameLocalization.Pair("Căng thẳng", "Stress"), stressValue));
            rows.Add(HorrorScreens.NoteRow.Gap);
            var preview = FindAnyObjectByType<MissionPreview>(FindObjectsInactive.Include);
            string wage = preview != null ? "+" + HudStyle.Money(preview.ShiftWage)
                : data != null ? HudStyle.Money(data.economy.money) : "--";
            // The pay slip: how the shift's pay was made up, then the total.
            if (preview != null)
                foreach (var line in preview.PayLines)
                    rows.Add(new HorrorScreens.NoteRow(line.Label, HudStyle.Money(line.Amount)));
            rows.Add(new HorrorScreens.NoteRow(GameLocalization.Pair("Lương ca", "Shift pay"), wage, false, true));

            HorrorScreens.FillNote(_note, GameLocalization.Pair($"Hết ca ngày {day}", $"Shift {day} done"), rows, 40f, 24f);

            Image signature = HorrorScreens.Sprite(_note, "Signature", "signature");
            HorrorScreens.Place(signature.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(66f, 84f), new Vector2(200f, 55f));
            // The stamp's words are part of the artwork: an English one ("CLOCKED OUT") for English.
            Image stamp = HorrorScreens.Sprite(_note, "Stamp", GameLocalization.Language == 1 ? "stamp_out_en" : "stamp_out");
            HorrorScreens.Place(stamp.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-40f, 66f), new Vector2(240f, 64f));
            stamp.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 9f);
        }

        /// <summary>
        /// The summary lives on the DayUI canvas (order 0), under the task note canvas (5): give it its own sorting.
        /// A nested canvas needs its own raycaster, or the backdrop would not block clicks to the canvases below.
        /// </summary>
        private void RaiseAboveGameplay()
        {
            if (!TryGetComponent(out Canvas canvas))
            {
                canvas = gameObject.AddComponent<Canvas>();
                if (!TryGetComponent(out GraphicRaycaster _)) gameObject.AddComponent<GraphicRaycaster>();
            }
            canvas.overrideSorting = true;
            canvas.sortingOrder = SummarySortingOrder;
        }

        private void HideImmediate()
        {
            HorrorScreens.RestoreGameplayHud(this);
            if (_canvasGroup == null)
                _canvasGroup = GetComponent<CanvasGroup>();

            _canvasGroup.alpha          = 0f;
            _canvasGroup.blocksRaycasts = false;
            _canvasGroup.interactable   = false;
        }
    }
}
