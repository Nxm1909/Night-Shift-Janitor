using System.Collections.Generic;
using System.Linq;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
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
        [SerializeField] private CartReturnZone cartReturnZone;
        [Header("Shift Pay")]
        [Tooltip("Money paid every time a shift is handed in, including after escaping The Thing.")]
        [SerializeField, Min(0)] private int shiftWage = 150000;
        [Tooltip("Share of the maximum stress removed when a shift is handed in.")]
        [SerializeField, Range(0f, 1f)] private float shiftStressRelief = 0.3f;

        private readonly List<TMP_Text> objectiveTexts = new List<TMP_Text>();

        private bool CanEndShift => CartReturnZone.EscapedTheThingToday ||
            (missionSystem != null && missionSystem.AreAllObjectivesCompleted);
        public bool IsOpen => previewPanel != null && previewPanel.activeSelf;

        private void Awake()
        {
            if (objectiveTextTemplate != null && objectivesHolder != null &&
                objectiveTextTemplate.transform.IsChildOf(objectivesHolder))
                objectiveTextTemplate.gameObject.SetActive(false);

            if (acceptButton != null)
                acceptButton.onClick.AddListener(Accept);
            if (declineButton != null)
                declineButton.onClick.AddListener(Close);
            if (endShiftButton != null)
                endShiftButton.onClick.AddListener(EndShift);
        }

        private void OnDestroy()
        {
            if (acceptButton != null)
                acceptButton.onClick.RemoveListener(Accept);
            if (declineButton != null)
                declineButton.onClick.RemoveListener(Close);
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
                missionNameText.text = NightShiftJanitor.Localization.GameLocalization.Text(missionDefinition.missionName);
                RefreshObjectiveTexts();
                if (endShiftButton != null) endShiftButton.gameObject.SetActive(CanEndShift);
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

            missionNameText.text = NightShiftJanitor.Localization.GameLocalization.Text(missionDefinition.missionName);

            RefreshObjectiveTexts();
            if (endShiftButton != null) endShiftButton.gameObject.SetActive(CanEndShift);
            if (CanEndShift) ShowEndShiftButton();
            previewPanel.SetActive(true);
            PlayerInputs.Instance?.SwitchUIActionMap();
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
                objectiveText.text = objective.LocalizedDescription;
                objectiveText.gameObject.SetActive(true);
                objectiveTexts.Add(objectiveText);
            }
        }

        private static bool VisibleBeforeAcceptance(MissionObjectiveDefinition objective) =>
            !objective.HiddenUntilActivated && (objective.ShowAfterObjectivesCompleted?.Length ?? 0) == 0;

        public void Close()
        {
            if (previewPanel != null)
                previewPanel.SetActive(false);

            PlayerInputs.Instance?.SwitchPlayerActionMap();
        }

        public void Accept()
        {
            if (missionSystem == null)
                missionSystem = FindFirstObjectByType<MissionSystem>();

            if (missionSystem == null)
            {
                Debug.LogError("MissionPreview is missing MissionSystem.", this);
                return;
            }

            if (missionSystem.AcceptMission())
                Close();
        }

        public void ShowEndShiftButton()
        {
            if (acceptButton != null && declineButton != null && endShiftButton != null)
            {
                acceptButton.gameObject.SetActive(false);
                declineButton.gameObject.SetActive(false);
                endShiftButton.gameObject.SetActive(true);
            }
        }

        private void EndShift()
        {
            if (!CanEndShift) return;
            if (!CartReturnZone.EscapedTheThingToday && (cartReturnZone == null || !cartReturnZone.IsCartParked))
            {
                Close();
                PlayerDialogueUI.Show(NightShiftJanitor.Localization.GameLocalization.Pair(
                    "Mình phải đỗ xe đẩy vào ô có viền sáng trước.",
                    "I need to park the cart inside the highlighted bay first."));
                return;
            }

            ShiftTimeManager shiftTimeManager = FindFirstObjectByType<ShiftTimeManager>();
            if (shiftTimeManager == null)
            {
                Debug.LogError("MissionPreview is missing ShiftTimeManager.", this);
                return;
            }
            if (shiftTimeManager.CurrentPhase != ShiftPhase.IN_PROGRESS) return;

            Close();
            // Pay and rest before the shift ends, so the end-of-day panel and the day checkpoint include both.
            PayShift();
            shiftTimeManager.EndShift();
        }

        private void PayShift()
        {
            if (shiftWage > 0)
            {
                var economy = NightShiftJanitor.Gameplay.Economy.EconomySystem.Instance;
                if (economy != null) economy.AddMoney(shiftWage, "Shift wage");
                else if (PlayerDataManager.Instance?.Data?.economy != null)
                    PlayerDataManager.Instance.Data.economy.money += shiftWage;
            }

            var stress = FindFirstObjectByType<NightShiftJanitor.Gameplay.Stress.StressSystem>();
            if (stress != null && stress.IsReady && shiftStressRelief > 0f)
            {
                int relief = Mathf.RoundToInt(stress.MaximumStress * shiftStressRelief);
                stress.SetStress(Mathf.Max(0, stress.CurrentStress - relief), this);
            }
        }
    }
}

