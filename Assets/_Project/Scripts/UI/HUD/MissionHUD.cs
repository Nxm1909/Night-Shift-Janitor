using System.Collections.Generic;
using System.Linq;
using NightShiftJanitor.Gameplay;
using TMPro;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    public partial class MissionHUD : MonoBehaviour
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
        private TMP_Text _missingToolsText;
        private bool _missingToolsPending;

        /// <summary>Night-hunt escalation shown on the objective list.</summary>
        public enum ThreatStage { None, ApproachingElevators, TheThing, Snatcher, Escaped }

        private ThreatStage _threatStage;
        private bool _lateForDailyObjectives;
        private TMP_Text _escapeText;
        private TMP_Text _luckText;
        private TMP_Text _titleText;
        private FontStyles _titleStyle;

        public ThreatStage CurrentThreatStage => _threatStage;

        public void SetThreatStage(ThreatStage stage)
        {
            if (_threatStage == stage) return;
            _threatStage = stage;
            if (stage == ThreatStage.None || stage == ThreatStage.ApproachingElevators)
                _lateForDailyObjectives = stage == ThreatStage.ApproachingElevators;
            ApplyThreatStage();
        }

        private void ApplyThreatStage()
        {
            if (hudPanel == null || objectivesHolder == null || objectiveTextTemplate == null) return;
            if (missionSystem?.AreAllObjectivesCompleted == true) HandleAllObjectivesCompleted();
            if (_threatStage == ThreatStage.None)
            {
                if (_escapeText != null) Destroy(_escapeText.gameObject);
                if (_luckText != null) Destroy(_luckText.gameObject);
                _escapeText = null;
                _luckText = null;
                foreach (TMP_Text text in objectiveTexts.Values) SetGlitch(text, false);
                SetGlitch(_lightCheckText, false);
                if (_titleText != null)
                {
                    SetGlitch(_titleText, false);
                    _titleText.fontStyle = _titleStyle;
                }
                foreach (MissionObjectiveState state in objectiveTexts.Keys.ToList()) UpdateObjective(state);
                if (_lightCheckText != null)
                {
                    _lightCheckText.color = Color.white;
                    _lightCheckText.fontStyle = FontStyles.Normal;
                }
                RefreshLightCheckObjective();
                return;
            }

            bool snatcher = _threatStage == ThreatStage.Snatcher;
            bool escaped = _threatStage == ThreatStage.Escaped;
            bool headingToElevators = _threatStage == ThreatStage.ApproachingElevators;
            foreach (TMP_Text text in objectiveTexts.Values) ApplyThreatStyle(text);
            ApplyThreatStyle(_lightCheckText);

            if (_escapeText == null) _escapeText = Instantiate(objectiveTextTemplate, objectivesHolder);
            _escapeText.text = escaped
                ? NightShiftJanitor.Localization.GameLocalization.Pair(
                    "Đã thoát ra ngoài - hãy trả ca ở sổ giao ca", "You got out - hand in the shift at the notebook")
                : headingToElevators ? NightShiftJanitor.Localization.GameLocalization.Pair(
                    "Đi đến thang máy", "Head to the elevators")
                : _lateForDailyObjectives ? NightShiftJanitor.Localization.GameLocalization.Pair("THOÁT RA!!!", "GET OUT!!!")
                : NightShiftJanitor.Localization.GameLocalization.Pair(
                    "Tìm đường trốn thoát hoặc tìm cách sống sót", "Find a way out or find a way to survive");
            bool urgent = _lateForDailyObjectives && !headingToElevators && !escaped;
            _escapeText.color = urgent ? HuntRed : escaped || headingToElevators ? Color.white
                : snatcher ? new Color(1f, 1f, 1f, 0.75f) : new Color(1f, 0.82f, 0.82f, 1f);
            _escapeText.fontStyle = snatcher && !urgent ? FontStyles.Strikethrough : FontStyles.Bold;
            _escapeText.gameObject.SetActive(true);
            _escapeText.transform.SetAsLastSibling();
            SetGlitch(_escapeText, snatcher && !urgent);

            if (snatcher)
            {
                if (_luckText == null) _luckText = Instantiate(objectiveTextTemplate, objectivesHolder);
                _luckText.text = NightShiftJanitor.Localization.GameLocalization.Pair("Chúc may mắn...", "Good luck...");
                _luckText.color = new Color(0.9f, 0.12f, 0.1f, 1f);
                _luckText.fontStyle = FontStyles.Bold | FontStyles.Italic;
                _luckText.gameObject.SetActive(true);
                _luckText.transform.SetAsLastSibling();
                SetGlitch(_luckText, false);
            }
            else if (_luckText != null)
            {
                Destroy(_luckText.gameObject);
                _luckText = null;
            }

            if (_titleText != null)
            {
                // Readable and intact until "good luck..." appears.
                _titleText.fontStyle = snatcher ? _titleStyle | FontStyles.Strikethrough : _titleStyle;
                SetGlitch(_titleText, snatcher, 4f, 1.2f);
            }
            hudPanel.SetActive(true);
        }

        private static readonly Color HuntRed = new Color(1f, 0.34f, 0.34f);

        private void ApplyThreatStyle(TMP_Text text)
        {
            if (text == null || text == _escapeText || text == _luckText ||
                _threatStage == ThreatStage.None || _threatStage == ThreatStage.ApproachingElevators) return;
            text.fontStyle |= FontStyles.Strikethrough;
            text.color = _lateForDailyObjectives ? HuntRed : new Color(1f, 1f, 1f, 0.7f);
            SetGlitch(text, _threatStage == ThreatStage.Snatcher);
        }

        private static void SetGlitch(TMP_Text text, bool enabled, float shake = 6f, float jitter = 1.8f)
        {
            if (text == null) return;
            var glitch = text.GetComponent<HudGlitchText>();
            if (enabled)
            {
                if (glitch == null) glitch = text.gameObject.AddComponent<HudGlitchText>();
                glitch.Configure(shake, jitter);
                glitch.enabled = true;
            }
            else if (glitch != null)
            {
                glitch.enabled = false;
            }
        }

        private TMP_Text FindTitleText()
        {
            if (hudPanel == null) return null;
            foreach (TMP_Text text in hudPanel.GetComponentsInChildren<TMP_Text>(true))
            {
                if (text == closeShiftHintText || text == objectiveTextTemplate ||
                    (objectivesHolder != null && text.transform.IsChildOf(objectivesHolder))) continue;
                return text;
            }
            return null;
        }

        public void SetLightCheckObjective(bool pending)
        {
            if (_lightCheckPending == pending) return;
            _lightCheckPending = pending;
            RefreshLightCheckObjective();
        }

        public void SetMissingToolsObjective(bool pending)
        {
            if (_missingToolsPending == pending) return;
            _missingToolsPending = pending;
            RefreshLightCheckObjective();
        }

        private void RefreshLightCheckObjective()
        {
            if (hudPanel == null || objectivesHolder == null || objectiveTextTemplate == null) return;
            if (_lightCheckPending && string.IsNullOrEmpty(_powerOutageObjective))
            {
                if (_lightCheckText == null)
                    _lightCheckText = Instantiate(objectiveTextTemplate, objectivesHolder);
                _lightCheckText.text = NightShiftJanitor.Localization.GameLocalization.Pair(
                    "Kiểm tra đèn - tùy chọn", "Check the light - optional");
                _lightCheckText.color = Color.white;
                _lightCheckText.fontStyle = FontStyles.Normal;
                _lightCheckText.transform.SetAsLastSibling();
                _lightCheckText.gameObject.SetActive(true);
                ApplyThreatStyle(_lightCheckText);
                if (_escapeText != null) _escapeText.transform.SetAsLastSibling();
                if (_luckText != null) _luckText.transform.SetAsLastSibling();
            }
            else if (_lightCheckText != null)
            {
                _lightCheckText.gameObject.SetActive(false);
            }

            if (_missingToolsPending)
            {
                if (_missingToolsText == null) _missingToolsText = Instantiate(objectiveTextTemplate, objectivesHolder);
                _missingToolsText.text = NightShiftJanitor.Localization.GameLocalization.Pair(
                    "Tìm dụng cụ bị mất - kiểm tra các lớp khác", "Find the missing tools - check the other classrooms");
                _missingToolsText.color = Color.white;
                _missingToolsText.fontStyle = FontStyles.Normal;
                _missingToolsText.transform.SetAsLastSibling();
                _missingToolsText.gameObject.SetActive(true);
                if (_escapeText != null) _escapeText.transform.SetAsLastSibling();
                if (_luckText != null) _luckText.transform.SetAsLastSibling();
            }
            else if (_missingToolsText != null) _missingToolsText.gameObject.SetActive(false);

            if (_lightCheckPending || _missingToolsPending || _threatStage != ThreatStage.None || !string.IsNullOrEmpty(_powerOutageObjective)) hudPanel.SetActive(true);
            else if (missionSystem == null || !missionSystem.IsAccepted) hudPanel.SetActive(false);
        }

        private void Awake()
        {
            if (hudPanel != null)
                hudPanel.SetActive(false);

            if (objectiveTextTemplate != null && objectivesHolder != null &&
                objectiveTextTemplate.transform.IsChildOf(objectivesHolder))
                objectiveTextTemplate.gameObject.SetActive(false);

            _titleText = FindTitleText();
            if (_titleText != null) _titleStyle = _titleText.fontStyle;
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
                if (_threatStage != ThreatStage.None) ApplyThreatStage();
                return;
            }
            Show();
            if (closeShiftHintText != null && !missionSystem.AreAllObjectivesCompleted) closeShiftHintText.gameObject.SetActive(false);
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
                if (ShouldShowObjective(state))
                {
                    CreateObjectiveText(state);
                    UpdateObjective(state);
                }
            }

            hudPanel.SetActive(true);
            RefreshLightCheckObjective();
            if (_threatStage != ThreatStage.None) ApplyThreatStage();
        }
        
        private void HandleAllObjectivesCompleted()
        {
            if (closeShiftHintText != null)
            {
                closeShiftHintText.text = NightShiftJanitor.Localization.GameLocalization.Pair(
                    "Đỗ xe vào ô sáng, rồi trả ca tại sổ giao ca.",
                    "Park the cart in the highlighted bay, then hand in the shift at the notebook.");
                closeShiftHintText.transform.SetAsLastSibling();
                closeShiftHintText.gameObject.SetActive(_threatStage != ThreatStage.Escaped);
            }
        }

        private void UpdateObjective(MissionObjectiveState state)
        {
            if (closeShiftHintText != null && !missionSystem.AreAllObjectivesCompleted)
                closeShiftHintText.gameObject.SetActive(false);
            bool visible = ShouldShowObjective(state);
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
                case ObjectiveDisplayMode.Remaining:
                    progress = $" {state.CurrentProgress:0}/{definition.TargetAmount}";
                    break;
            }

            objectiveText.text = definition.LocalizedDescription + progress;
            objectiveText.color = Color.white;
            objectiveText.fontStyle = state.IsCompleted ? FontStyles.Strikethrough : FontStyles.Normal;
            ApplyThreatStyle(objectiveText);
        }

        private bool ShouldShowObjective(MissionObjectiveState state) => missionSystem.IsObjectiveVisible(state) &&
            (!state.IsCompleted || state.Defintion.IsListedAtAcceptance);

        private void CreateObjectiveText(MissionObjectiveState state)
        {
            TMP_Text objectiveText = Instantiate(objectiveTextTemplate, objectivesHolder);
            objectiveText.gameObject.SetActive(true);
            objectiveTexts.Add(state, objectiveText);
        }
    }
}
