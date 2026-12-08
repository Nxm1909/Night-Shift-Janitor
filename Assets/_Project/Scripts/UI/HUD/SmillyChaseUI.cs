using NightShiftJanitor.Gameplay.Stress;
using UnityEngine;
using TMPro;
using NightShiftJanitor.Localization;

namespace NightShiftJanitor.UI
{
    public sealed class SmillyChaseUI : MonoBehaviour
    {
        [SerializeField] private SmillyChaseEncounter encounter;
        [SerializeField] private CanvasGroup banner;
        [SerializeField] private CanvasGroup warning;
        [SerializeField] private CanvasGroup blackFlash;
        // The classroom light scare speaks through the player's thoughts (SmillyFirstEntryEncounter), not a red banner.
        [SerializeField] private SmillyFirstEntryEncounter classroomEncounter;
        private TMP_Text _bannerText;
        private TMP_Text _warningText;
        private void Awake()
        {
            if (banner != null) _bannerText = banner.GetComponentInChildren<TMP_Text>(true);
            if (warning != null) _warningText = warning.GetComponentInChildren<TMP_Text>(true);
        }
        private void LateUpdate()
        {
            if (encounter == null) return;
            if (_bannerText != null) _bannerText.text = GameLocalization.Pair(
                "CHẠY NHƯNG ĐỪNG QUÊN TẮT ĐÈN!!!", "RUN, BUT DON'T FORGET TO TURN OFF THE LIGHTS!!!");
            if (_warningText != null) _warningText.text = GameLocalization.Pair(
                "Xin hãy tắt tất cả các đèn", "Please turn off all the lights");
            banner.alpha = encounter.ShowChaseBanner ? 1 : 0;
            warning.alpha = encounter.ShowElevatorWarning ? 1 : 0;
            blackFlash.alpha = encounter.ShowBlackFlash ? 1 : 0;
        }
    }
}
