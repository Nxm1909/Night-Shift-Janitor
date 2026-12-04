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
            StyleObjectiveRow(_escapeText, false, false);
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
                StyleObjectiveRow(_luckText, false, false);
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
                    "Kiểm tra đèn (tùy chọn)", "Check the light (optional)");
                _lightCheckText.color = HudStyle.Text;
                _lightCheckText.fontStyle = FontStyles.Normal;
                StyleObjectiveRow(_lightCheckText, true, false);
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
                    "Tìm dụng cụ bị mất (kiểm tra các lớp khác)", "Find the missing tools (check the other classrooms)");
                _missingToolsText.color = HudStyle.Text;
                _missingToolsText.fontStyle = FontStyles.Normal;
                StyleObjectiveRow(_missingToolsText, true, false);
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
            StylePanel();
            if (_titleText != null) _titleStyle = _titleText.fontStyle;
        }

        /// <summary>Editor bake entry: applies the task-list layout to the scene objects.</summary>
        public void ApplyHorrorLayout()
        {
            if (_titleText == null) _titleText = FindTitleText();
            StylePanel();
        }

        private const float ObjectiveFontSize = 26f;
        private const float CheckboxSize = 17f;
        private const float CheckboxIndent = 30f;

        /// <summary>Top-left task list: plain outlined white text, no backing, "NHIỆM VỤ:" header.</summary>
        private void StylePanel()
        {
            if (hudPanel != null && hudPanel.transform is RectTransform panel)
            {
                panel.anchorMin = panel.anchorMax = new Vector2(0f, 1f);
                panel.pivot = new Vector2(0f, 1f);
                panel.anchoredPosition = new Vector2(45f, -36f);
                panel.sizeDelta = new Vector2(760f, 420f);
                if (hudPanel.TryGetComponent(out UnityEngine.UI.Image backing)) backing.enabled = false;
            }

            if (_titleText != null)
            {
                // The header text comes from code (GameLocalization), not the scene's localized string.
                var localize = _titleText.GetComponent<UnityEngine.Localization.Components.LocalizeStringEvent>();
                if (localize != null) localize.enabled = false;
                RectTransform title = _titleText.rectTransform;
                title.anchorMin = title.anchorMax = new Vector2(0f, 1f);
                title.pivot = new Vector2(0f, 1f);
                title.anchoredPosition = Vector2.zero;
                title.sizeDelta = new Vector2(700f, 34f);
                _titleText.alignment = TextAlignmentOptions.TopLeft;
                _titleText.enableAutoSizing = false;
                _titleText.fontSize = 21f;
                _titleText.characterSpacing = 12f;
                _titleText.fontStyle = FontStyles.Normal;
                _titleText.color = HudStyle.TextDim;
                HudStyle.Outline(_titleText);
                RefreshTitle();
            }

            if (objectivesHolder is RectTransform holder)
            {
                holder.anchorMin = holder.anchorMax = new Vector2(0f, 1f);
                holder.pivot = new Vector2(0f, 1f);
                holder.anchoredPosition = new Vector2(0f, -40f);
                holder.sizeDelta = new Vector2(740f, 360f);
                if (holder.TryGetComponent(out UnityEngine.UI.VerticalLayoutGroup layout))
                {
                    layout.childAlignment = TextAnchor.UpperLeft;
                    layout.spacing = 4f;
                }
            }
        }

        private void RefreshTitle()
        {
            if (_titleText != null)
                _titleText.text = NightShiftJanitor.Localization.GameLocalization.Pair("NHIỆM VỤ:", "TASKS:");
        }

        /// <summary>One objective row: checkbox, soft white text, and a continuous red strike once done.</summary>
        private static void StyleObjectiveRow(TMP_Text text, bool hasCheckbox, bool done)
        {
            if (text == null) return;
            text.enableAutoSizing = false;
            text.fontSize = ObjectiveFontSize;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.margin = new Vector4(hasCheckbox ? CheckboxIndent : 0f, 0f, 0f, 0f);
            HudStyle.Outline(text);

            Transform existing = text.transform.Find("Checkbox");
            if (!hasCheckbox)
            {
                if (existing != null) existing.gameObject.SetActive(false);
                return;
            }

            UnityEngine.UI.Image box;
            if (existing == null)
            {
                var go = new GameObject("Checkbox", typeof(RectTransform), typeof(UnityEngine.UI.Image));
                go.transform.SetParent(text.transform, false);
                box = go.GetComponent<UnityEngine.UI.Image>();
                box.raycastTarget = false;
                RectTransform rect = box.rectTransform;
                rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
                rect.pivot = new Vector2(0f, 0.5f);
                rect.anchoredPosition = new Vector2(0f, 1f);
                rect.sizeDelta = new Vector2(CheckboxSize, CheckboxSize);
            }
            else
            {
                box = existing.GetComponent<UnityEngine.UI.Image>();
                existing.gameObject.SetActive(true);
            }
            box.sprite = HudStyle.Sprite(done ? "check_done" : "check_empty");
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
            RefreshTitle();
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
                StyleObjectiveRow(closeShiftHintText, false, false);
                closeShiftHintText.color = HudStyle.Text;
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

            string line = definition.LocalizedDescription + progress;
            objectiveText.text = state.IsCompleted ? $"<s color={HudStyle.StrikeColorHex}>{line}</s>" : line;
            objectiveText.color = state.IsCompleted
                ? new Color(HudStyle.Text.r, HudStyle.Text.g, HudStyle.Text.b, 0.7f) : HudStyle.Text;
            objectiveText.fontStyle = FontStyles.Normal;
            StyleObjectiveRow(objectiveText, true, state.IsCompleted);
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
