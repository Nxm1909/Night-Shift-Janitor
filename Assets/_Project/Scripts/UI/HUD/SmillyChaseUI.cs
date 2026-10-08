using NightShiftJanitor.Gameplay.Stress;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    public sealed class SmillyChaseUI : MonoBehaviour
    {
        [SerializeField] private SmillyChaseEncounter encounter;
        [SerializeField] private CanvasGroup banner;
        [SerializeField] private CanvasGroup warning;
        [SerializeField] private CanvasGroup blackFlash;
        private void LateUpdate()
        {
            if (encounter == null) return;
            banner.alpha = encounter.ShowChaseBanner ? 1 : 0;
            warning.alpha = encounter.ShowElevatorWarning ? 1 : 0;
            blackFlash.alpha = encounter.ShowBlackFlash ? 1 : 0;
        }
    }
}
