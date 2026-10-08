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

        private readonly List<TMP_Text> objectiveTexts = new List<TMP_Text>();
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
            previewPanel.SetActive(true);
            PlayerInputs.Instance?.SwitchUIActionMap();
        }

        private void RefreshObjectiveTexts()
        {

            foreach (TMP_Text objectiveText in objectiveTexts)
                Destroy(objectiveText.gameObject);
            objectiveTexts.Clear();

            foreach (var objective in missionDefinition.objectives.OrderBy(
                item => item.ShowAfterObjectivesCompleted?.Length > 0))
            {
                if (missionSystem != null && missionSystem.IsAccepted)
                {
                    bool visible = false;
                    foreach (MissionObjectiveState state in missionSystem.ObjectiveStates)
                        if (state.Defintion.ObjectiveId == objective.ObjectiveId)
                            visible = missionSystem.IsObjectiveVisible(state);
                    if (!visible) continue;
                }
                else if (objective.HiddenUntilActivated ||
                    (objective.ShowAfterObjectivesCompleted != null && objective.ShowAfterObjectivesCompleted.Length > 0)) continue;

                TMP_Text objectiveText = Instantiate(objectiveTextTemplate, objectivesHolder);
                objectiveText.text = NightShiftJanitor.Localization.GameLocalization.Text(objective.Description);
                objectiveText.gameObject.SetActive(true);
                objectiveTexts.Add(objectiveText);
            }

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
            ShiftTimeManager shiftTimeManager = FindFirstObjectByType<ShiftTimeManager>();
            if (shiftTimeManager == null)
            {
                Debug.LogError("MissionPreview is missing ShiftTimeManager.", this);
                return;
            }

            Close();
            shiftTimeManager.EndShift();
        }
    }
}

