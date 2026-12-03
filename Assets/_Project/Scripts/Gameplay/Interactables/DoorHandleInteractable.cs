using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Localization;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    [DisallowMultipleComponent]
    public sealed class DoorHandleInteractable : MonoBehaviour, IInteractable
    {
        [SerializeField] private InteractableDoor door;
        [SerializeField, Min(0f)] private float holdDuration = 1.067f;
        public float HoldDuration => door != null && !door.IsOpen ? holdDuration : 0f;
        public string InteractionPrompt => door != null && !door.IsOpen
            ? GameLocalization.Pair("[E] Mở cửa", "[E] Open door") : string.Empty;

        public void Interact(GameObject interactor)
        {
            if (door != null && interactor != null) door.Open();
        }
    }
}
