using NightShiftJanitor.Core.Interfaces;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Starts an elevator trip through the project's existing interaction system.
    /// Place this on the same GameObject as the collider hit by the player's interaction raycast.
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/Elevator/Elevator Button Interact")]
    public sealed class ElevatorButtonInteract : MonoBehaviour, IInteractable
    {
        [SerializeField] private ElevatorTeleporter elevator;
        [SerializeField] private string interactionPrompt = "[E] Sử dụng thang máy";

        public string InteractionPrompt => elevator != null && elevator.CanTravel
            ? interactionPrompt
            : string.Empty;

        public float HoldDuration => 0f;

        public void Interact(GameObject interactor)
        {
            if (elevator == null)
            {
                Debug.LogWarning("[ElevatorButtonInteract] Elevator is not assigned.", this);
                return;
            }

            elevator.TryTravel();
        }

        private void OnValidate()
        {
            if (elevator == null)
            {
                elevator = GetComponentInParent<ElevatorTeleporter>();
            }
        }
    }
}
