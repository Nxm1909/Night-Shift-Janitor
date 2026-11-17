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

        private TMP_Text _lightCheckText;
        private bool _lightCheckPending;

        public void SetLightCheckObjective(bool pending)
        {
            if (_lightCheckPending == pending) return;
            _lightCheckPending = pending;
            RefreshLightCheckObjective();
        }

        private void RefreshLightCheckObjective()
        {
            if (hudPanel == null || objectivesHolder == null || objectiveTextTemplate == null) return;
            if (_lightCheckPending)
            {
                if (_lightCheckText == null)
                    _lightCheckText = Instantiate(objectiveTextTemplate, objectivesHolder);
                _lightCheckText.text = NightShiftJanitor.Localization.GameLocalization.Pair(
                    "Kiểm tra đèn (tùy chọn)", "Check the light (optional)");
                _lightCheckText.color = Color.white;
                _lightCheckText.fontStyle = FontStyles.Normal;
                _lightCheckText.transform.SetAsLastSibling();
                _lightCheckText.gameObject.SetActive(true);
            }
            else if (_lightCheckText != null)
            {
                _lightCheckText.gameObject.SetActive(false);
            }

            if (_lightCheckPending) hudPanel.SetActive(true);
            else if (missionSystem == null || !missionSystem.IsAccepted) hudPanel.SetActive(false);
        }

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
                RefreshLightCheckObjective();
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
            RefreshLightCheckObjective();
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

            objectiveText.text = definition.LocalizedDescription + progress;
            objectiveText.color = Color.white;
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
