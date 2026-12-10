using TMPro;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    public partial class MissionHUD
    {
        private TMP_Text _powerOutageText;
        private string _powerOutageObjective;

        public void SetPowerOutageObjective(string text)
        {
            _powerOutageObjective = text;
            RefreshLightCheckObjective();
            if (hudPanel == null || objectivesHolder == null || objectiveTextTemplate == null) return;
            if (string.IsNullOrEmpty(text))
            {
                if (_powerOutageText != null) _powerOutageText.gameObject.SetActive(false);
                RefreshLightCheckObjective();
                return;
            }
            if (_powerOutageText == null)
            {
                _powerOutageText = Instantiate(objectiveTextTemplate, objectivesHolder);
                // Same row style as the other objectives (no wrapping, outline): the template's own settings wrap
                // the longer English line ("Repair the main electrical panel").
                StyleObjectiveRow(_powerOutageText, false, false);
            }
            _powerOutageText.text = text;
            _powerOutageText.color = HudStyle.Text;
            _powerOutageText.fontStyle = FontStyles.Normal;
            _powerOutageText.transform.SetAsLastSibling();
            _powerOutageText.gameObject.SetActive(true);
            hudPanel.SetActive(true);
        }
    }
}
