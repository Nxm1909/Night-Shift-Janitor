using System.Collections.Generic;
using System.Linq;
using NightShiftJanitor.Gameplay;
using TMPro;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    public class MissionHUD : MonoBehaviour
    {
        [SerializeField] private MissionSystem missionSystem;
        [SerializeField] private GameObject hudPanel;
        [SerializeField] private Transform objectivesHolder;
        [SerializeField] private TMP_Text objectiveTextTemplate;
        [SerializeField] private TMP_Text closeShiftHintText;

        private readonly Dictionary<MissionObjectiveState, TMP_Text> objectiveTexts =
            new Dictionary<MissionObjectiveState, TMP_Text>();

        private void Awake()
        {
            if (hudPanel != null)
                hudPanel.SetActive(false);

            if (objectiveTextTemplate != null && objectivesHolder != null &&
                objectiveTextTemplate.transform.IsChildOf(objectivesHolder))
                objectiveTextTemplate.gameObject.SetActive(false);
        }

        private void OnEnable()
        {
            NightShiftJanitor.Localization.GameLocalization.Changed += RefreshFromState;
            if (missionSystem == null) return;

            missionSystem.MissionAccepted += Show;
            missionSystem.OnObjectiveUpdated += UpdateObjective;
            missionSystem.AllObjectivesCompleted += HandleAllObjectivesCompleted;
            missionSystem.StateRestored += RefreshFromState;

            RefreshFromState();
        }

        private void OnDisable()
        {
            NightShiftJanitor.Localization.GameLocalization.Changed -= RefreshFromState;
            if (missionSystem == null) return;

            missionSystem.MissionAccepted -= Show;
            missionSystem.OnObjectiveUpdated -= UpdateObjective;
            missionSystem.AllObjectivesCompleted -= HandleAllObjectivesCompleted;
            missionSystem.StateRestored -= RefreshFromState;
        }

        private void RefreshFromState()
        {
            if (missionSystem == null || hudPanel == null) return;
            if (!missionSystem.IsAccepted)
            {
                hudPanel.SetActive(false);
                return;
            }
            Show();
            if (missionSystem.AreAllObjectivesCompleted) HandleAllObjectivesCompleted();
        }

        private void Show()
        {
            if (hudPanel == null || objectivesHolder == null || objectiveTextTemplate == null)
            {
                Debug.LogError("MissionHUD is missing UI references.", this);
                return;
            }

            foreach (TMP_Text objectiveText in objectiveTexts.Values)
                Destroy(objectiveText.gameObject);
            objectiveTexts.Clear();

            foreach (MissionObjectiveState state in missionSystem.ObjectiveStates.OrderBy(
                item => item.Defintion.ShowAfterObjectivesCompleted?.Length > 0))
            {
                if (missionSystem.IsObjectiveVisible(state))
                {
                    CreateObjectiveText(state);
                    UpdateObjective(state);
                }
            }

            hudPanel.SetActive(true);
        }
        
        private void HandleAllObjectivesCompleted()
        {
            //Show hint text to end shift
            if (closeShiftHintText != null)
            {
                closeShiftHintText.transform.SetAsLastSibling();
                closeShiftHintText.gameObject.SetActive(true);
            }
            
            //Hide all previous button on preview panel, only endShift button left
        }

        private void UpdateObjective(MissionObjectiveState state)
        {
            bool visible = missionSystem.IsObjectiveVisible(state);
            if (visible && !objectiveTexts.ContainsKey(state))
            {
                CreateObjectiveText(state);
            }

            if (!objectiveTexts.TryGetValue(state, out TMP_Text objectiveText)) return;
            objectiveText.gameObject.SetActive(visible);
            if (!visible) return;

            var definition = state.Defintion;
            string progress = "";

            switch (definition.displayMode)
            {
                case ObjectiveDisplayMode.Count:
                    progress = $" {state.CurrentProgress:0}/{definition.TargetAmount}";
                    break;
                case ObjectiveDisplayMode.Percentage:
                    progress = $" {state.CurrentProgress / Mathf.Max(1, definition.TargetAmount) * 100f:0}%";
                    break;
            }

            objectiveText.text = NightShiftJanitor.Localization.GameLocalization.Text(definition.Description) + progress;
            objectiveText.color = state.IsCompleted ? Color.green : objectiveTextTemplate.color;
            objectiveText.fontStyle = state.IsCompleted ? FontStyles.Strikethrough : FontStyles.Normal;
        }

        private void CreateObjectiveText(MissionObjectiveState state)
        {
            TMP_Text objectiveText = Instantiate(objectiveTextTemplate, objectivesHolder);
            objectiveText.gameObject.SetActive(true);
            objectiveTexts.Add(state, objectiveText);
        }
    }
}
