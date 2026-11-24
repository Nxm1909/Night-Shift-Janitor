using UnityEngine;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.UI;

namespace NightShiftJanitor.Gameplay
{
    public class ShiftNotebook : MonoBehaviour, IInteractable 
    {
        [SerializeField] private MissionPreview missionPreview;
        [SerializeField] private string _interactPrompt;
        public string InteractionPrompt => NightShiftJanitor.Localization.GameLocalization.Text(_interactPrompt == "" ? "[E] để tương tác" : _interactPrompt);

        [SerializeField] private float _holdDuration = 0.5f;
        public float HoldDuration => _holdDuration;

        public void Interact(GameObject interactor)
        {
            if (missionPreview == null)
            {
                Debug.LogWarning("ShiftNotebook is missing MissionPreview.", this);
                return;
            }

            missionPreview.Open();
        }
    }
}
