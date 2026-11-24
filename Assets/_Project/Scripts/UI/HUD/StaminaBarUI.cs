using NightShiftJanitor.Core;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    public sealed class StaminaBarUI : MonoBehaviour
    {
        [SerializeField] private PlayerMovement movement;
        [SerializeField] private UnityEngine.UI.Image fill;
        private void Update()
        {
            if (movement != null && fill != null) fill.fillAmount = movement.StaminaNormalized;
        }
    }
}
