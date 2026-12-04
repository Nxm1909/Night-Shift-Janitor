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
            if (_powerOutageText == null) _powerOutageText = Instantiate(objectiveTextTemplate, objectivesHolder);
            _powerOutageText.text = text;
            _powerOutageText.color = Color.white;
            _powerOutageText.fontStyle = FontStyles.Normal;
            _powerOutageText.transform.SetAsLastSibling();
            _powerOutageText.gameObject.SetActive(true);
            hudPanel.SetActive(true);
        }
    }
}
