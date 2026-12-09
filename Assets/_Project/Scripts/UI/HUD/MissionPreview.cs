using System.Collections.Generic;
using System.Linq;
using System.Text;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    public class MissionPreview : MonoBehaviour
    {
        [SerializeField] private MissionDefinitionSO missionDefinition;
        [SerializeField] private MissionSystem missionSystem;
        [SerializeField] private GameObject previewPanel;
        [SerializeField] private TMP_Text missionNameText;
        [SerializeField] private Transform objectivesHolder;
        [SerializeField] private TMP_Text objectiveTextTemplate;
        [SerializeField] private Button acceptButton;
        [SerializeField] private Button declineButton;
        [SerializeField] private Button endShiftButton;
        [Header("Shift Pay")]
        [Tooltip("Legacy fixed wage; pay now follows the work done (payRates).")]
        [SerializeField, Min(0)] private int shiftWage = 150000;
        [SerializeField] private NightShiftJanitor.Gameplay.Economy.ShiftPayRates payRates = new();
        private int _paidWage = -1;
        private readonly List<NightShiftJanitor.Gameplay.Economy.ShiftPayLine> _payLines = new();
        /// <summary>The breakdown of the last pay worked out (base, work, bonuses).</summary>
        public IReadOnlyList<NightShiftJanitor.Gameplay.Economy.ShiftPayLine> PayLines => _payLines;
        /// <summary>Paid this shift: that amount. Before hand-in: what the work so far would earn now.</summary>
        public int ShiftWage => _paidWage >= 0 ? _paidWage : ComputeWage();
        private int CurrentDay => PlayerDataManager.Instance?.Data?.run?.currentDay ?? 1;
        private int ComputeWage()
        {
            var clock = NightShiftJanitor.Core.SceneLookup.Find<ShiftTimeManager>();
            return NightShiftJanitor.Gameplay.Economy.ShiftPay.Compute(payRates, missionSystem, CurrentDay,
                clock != null ? clock.CurrentGameHour : 23f, _payLines);
        }
        [Tooltip("Share of the maximum stress removed when a shift is handed in.")]
        [SerializeField, Range(0f, 1f)] private float shiftStressRelief = 0.3f;

        private readonly List<TMP_Text> objectiveTexts = new List<TMP_Text>();
        private TMP_FontAsset notebookFont;
        private Material notebookInkMaterial;
        private static readonly Color32 PaperLettering = new Color32(34, 28, 17, 255);

        public bool CanEndShift => CartReturnZone.EscapedTheThingToday ||
            (missionSystem != null && missionSystem.AreAllObjectivesCompleted);
        public bool IsOpen => previewPanel != null && previewPanel.activeSelf;

        private void Awake()
        {
            // The note opens only from the notebook; a scene saved while it was open must not show it on load,
            // and task lines saved with it would duplicate the ones Open() builds.
            if (previewPanel != null) previewPanel.SetActive(false);
            if (objectivesHolder != null)
                foreach (Transform stale in objectivesHolder)
                    if (objectiveTextTemplate == null || stale != objectiveTextTemplate.transform)
                        Destroy(stale.gameObject);

            if (previewPanel != null && previewPanel.TryGetComponent<Image>(out var paper))
            {
                var paperMaterial = Resources.Load<Material>("UI/Shift Note Paper");
                if (paperMaterial != null) paper.material = paperMaterial;
                const float extraPageHeight = 100f;
                RectTransform page = paper.rectTransform;
                page.sizeDelta += Vector2.up * extraPageHeight;
                page.anchoredPosition += Vector2.up * (extraPageHeight * page.pivot.y);
            }

            notebookFont = Resources.Load<TMP_FontAsset>("UI/Departure Mono Viet");
            notebookInkMaterial = Resources.Load<Material>("UI/Shift Note Ink");
            StyleNotebookLabel(missionNameText, notebookInkMaterial, PaperLettering);
            if (missionNameText != null && notebookFont != null && notebookInkMaterial != null)
            {
                missionNameText.fontStyle |= FontStyles.Bold;
                missionNameText.enableAutoSizing = true;
                missionNameText.fontSizeMax = Mathf.Min(missionNameText.fontSize, 42f);
                missionNameText.fontSizeMin = Mathf.Min(missionNameText.fontSizeMax, 30f);
            }
            StyleNotebookAction(acceptButton);
            StyleNotebookAction(endShiftButton);

            if (objectiveTextTemplate != null && objectivesHolder != null &&
                objectiveTextTemplate.transform.IsChildOf(objectivesHolder))
                objectiveTextTemplate.gameObject.SetActive(false);

            if (acceptButton != null)
                acceptButton.onClick.AddListener(Accept);
            if (declineButton != null)
                declineButton.gameObject.SetActive(false);
            if (endShiftButton != null)
                endShiftButton.onClick.AddListener(EndShift);
        }

        private void StyleNotebookAction(Button button)
        {
            if (button == null) return;

            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label == null) return;

            var rect = (RectTransform)button.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, 88f);
            if (button.targetGraphic is Image background)
                background.color = Color.clear;

            StyleNotebookLabel(label, notebookInkMaterial, PaperLettering);
            label.alignment = TextAlignmentOptions.Center;
            if (button == acceptButton)
            {
                label.fontStyle &= ~FontStyles.Underline;
                label.fontStyle |= FontStyles.Bold;
                // One line in both languages ("Start shift" is twice as long as "Nhận ca"): a wider button, no
                // wrapping, and only shrink if a label still does not fit. The ink circle follows the line's width.
                label.textWrappingMode = TextWrappingModes.NoWrap;
                label.overflowMode = TextOverflowModes.Overflow;
                label.enableAutoSizing = true;
                label.fontSizeMax = 49f;
                label.fontSizeMin = 34f;
                label.fontSize = 49f;
                rect.anchoredPosition = new Vector2(0f, 108f);
                rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 460f);
                rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 80f);
                button.transition = Selectable.Transition.None;
                button.gameObject.AddComponent<NotebookAcceptHover>().Initialize(button, label, PaperLettering);
                return;
            }
            label.fontStyle |= FontStyles.Underline;
            button.targetGraphic = label;
            button.transition = Selectable.Transition.ColorTint;
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = colors.selectedColor = new Color(0.73f, 0.68f, 0.58f);
            colors.pressedColor = new Color(0.58f, 0.53f, 0.45f);
            button.colors = colors;
        }

        private void StyleNotebookLabel(TMP_Text label, Material material, Color32 color)
        {
            if (label == null || notebookFont == null || material == null) return;

            label.font = notebookFont;
            label.fontSharedMaterial = material;
            label.fontStyle &= ~(FontStyles.Bold | FontStyles.Italic);
            label.color = color;
            label.extraPadding = true;
        }

        private void OnDestroy()
        {
            if (acceptButton != null)
                acceptButton.onClick.RemoveListener(Accept);
            if (endShiftButton != null)
                endShiftButton.onClick.RemoveListener(EndShift);
        }
        private void OnEnable()
        {
            NightShiftJanitor.Localization.GameLocalization.Changed += RefreshOpenObjectives;
            if (missionSystem == null) return;
            missionSystem.AllObjectivesCompleted += ShowEndShiftButton;
            missionSystem.OnObjectiveUpdated += RefreshOpenObjectives;
            missionSystem.StateRestored += RefreshOpenObjectives;
        }
        private void OnDisable()
        {
            NightShiftJanitor.Localization.GameLocalization.Changed -= RefreshOpenObjectives;
            if (missionSystem == null) return;
            missionSystem.AllObjectivesCompleted -= ShowEndShiftButton;
            missionSystem.OnObjectiveUpdated -= RefreshOpenObjectives;
            missionSystem.StateRestored -= RefreshOpenObjectives;
        }

        private void RefreshOpenObjectives(MissionObjectiveState state) => RefreshOpenObjectives();

        private void RefreshOpenObjectives()
        {
            if (IsOpen)
            {
                RefreshHeading();
                RefreshObjectiveTexts();
                ShowEndShiftButton();
            }
        }

        public void Open()
        {
            if (missionDefinition == null || previewPanel == null || missionNameText == null ||
                objectivesHolder == null || objectiveTextTemplate == null)
            {
                Debug.LogError("MissionPreview is missing a UI or mission reference.", this);
                return;
            }

            RefreshHeading();

            RefreshObjectiveTexts();
            ShowEndShiftButton();
            previewPanel.SetActive(true);
            PlayerInputs.Instance?.SwitchUIActionMap();
        }

        private void RefreshHeading()
        {
            int day = Mathf.Max(1, PlayerDataManager.Instance?.Data?.run?.currentDay ?? 1);
            missionNameText.text = string.Format(GameLocalization.Pair("Nhiệm vụ ngày {0}", "Day {0} tasks"), day);
        }

        private void RefreshObjectiveTexts()
        {
            foreach (TMP_Text objectiveText in objectiveTexts)
            {
                objectiveText.gameObject.SetActive(false);
                Destroy(objectiveText.gameObject);
            }
            objectiveTexts.Clear();

            IEnumerable<MissionObjectiveDefinition> definitions;
            if (missionSystem != null && missionSystem.ObjectiveStates.Count > 0)
            {
                definitions = missionSystem.IsAccepted
                    ? missionSystem.ObjectiveStates.Where(missionSystem.IsObjectiveVisible).Select(state => state.Defintion)
                    : missionSystem.ObjectiveStates.Select(state => state.Defintion).Where(VisibleBeforeAcceptance);
            }
            else
            {
                definitions = missionDefinition.objectives.Where(VisibleBeforeAcceptance);
            }

            foreach (var objective in definitions.OrderBy(item => item.ShowAfterObjectivesCompleted?.Length > 0))
            {
                TMP_Text objectiveText = Instantiate(objectiveTextTemplate, objectivesHolder);
                objectiveText.text = objective.LocalizedDescription.Normalize(NormalizationForm.FormC);
                StyleNotebookLabel(objectiveText, notebookInkMaterial, PaperLettering);
                objectiveText.gameObject.SetActive(true);
                objectiveTexts.Add(objectiveText);
            }
        }

        private static bool VisibleBeforeAcceptance(MissionObjectiveDefinition objective) =>
            objective.IsListedAtAcceptance;

        /// <summary>Puts the note away for the end-of-day summary without handing the controls back to the player.</summary>
        public void HideForShiftEnd()
        {
            if (previewPanel != null) previewPanel.SetActive(false);
        }

        public void Close()
        {
            if (previewPanel != null)
                previewPanel.SetActive(false);

            PlayerInputs.Instance?.SwitchPlayerActionMap();
        }

        public void Accept()
        {
            if (missionSystem == null)
                missionSystem = NightShiftJanitor.Core.SceneLookup.Find<MissionSystem>();

            if (missionSystem == null)
            {
                Debug.LogError("MissionPreview is missing MissionSystem.", this);
                return;
            }

            if (missionSystem.AcceptMission())
            {
                _paidWage = -1;   // a new shift: its pay follows its own work
                Close();
            }
        }

        public void ShowEndShiftButton()
        {
            bool canEndShift = CanEndShift;
            if (acceptButton != null) acceptButton.gameObject.SetActive(!canEndShift);
            if (endShiftButton != null) endShiftButton.gameObject.SetActive(canEndShift);
        }

        /// <summary>
        /// Used from the notebook once the shift can be handed in: go straight to the end-of-shift note instead of
        /// opening the task note first. False while the shift cannot end yet (the task note opens instead).
        /// </summary>
        public bool TryEndShiftFromNotebook()
        {
            if (!CanEndShift) return false;
            var shiftTimeManager = NightShiftJanitor.Core.SceneLookup.Find<ShiftTimeManager>();
            if (!shiftTimeManager || shiftTimeManager.CurrentPhase != ShiftPhase.IN_PROGRESS) return false;
            // The same state as pressing "end shift" on the open note: UI controls for the summary that follows.
            PlayerInputs.Instance?.SwitchUIActionMap();
            EndShift();
            return true;
        }

        private void EndShift()
        {
            if (!CanEndShift) return;
            var shiftTimeManager = NightShiftJanitor.Core.SceneLookup.Find<ShiftTimeManager>();
            if (!shiftTimeManager || shiftTimeManager.CurrentPhase != ShiftPhase.IN_PROGRESS) return;

            // The task note is on a canvas above the end-of-day summary: put it away first, or it stays over the
            // summary. Controls stay on the UI map; the day transition takes over from here.
            HideForShiftEnd();
            // Pay and rest before the shift ends, so the end-of-day panel and the day checkpoint include both.
            PayShift();
            shiftTimeManager.EndShift();
        }

        private void PayShift()
        {
            int wage = ComputeWage();
            _paidWage = wage;
            if (wage > 0)
            {
                var economy = NightShiftJanitor.Gameplay.Economy.EconomySystem.Instance;
                if (economy != null) economy.AddMoney(wage, "Shift wage");
                else if (PlayerDataManager.Instance?.Data?.economy != null)
                    PlayerDataManager.Instance.Data.economy.money += wage;
            }

            var stress = NightShiftJanitor.Core.SceneLookup.Find<NightShiftJanitor.Gameplay.Stress.StressSystem>();
            if (stress != null && stress.IsReady && shiftStressRelief > 0f)
            {
                int relief = Mathf.RoundToInt(stress.MaximumStress * shiftStressRelief);
                stress.SetStress(Mathf.Max(0, stress.CurrentStress - relief), this);
            }
        }
    }
}

