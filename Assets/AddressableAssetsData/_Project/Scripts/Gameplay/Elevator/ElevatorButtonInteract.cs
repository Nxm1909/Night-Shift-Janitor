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
        [SerializeField] private AudioClip buttonPressSfx;
        [SerializeField, Range(0f, 1f)] private float buttonPressVolume = 1f;

        private AudioSource _buttonAudioSource;

        public ElevatorTeleporter ControlledElevator => elevator;
        public string InteractionPrompt => isActiveAndEnabled && elevator != null && elevator.CanTravel
            ? NightShiftJanitor.Localization.GameLocalization.Text(interactionPrompt)
            : string.Empty;

        public float HoldDuration => 0f;

        private void Awake()
        {
            if (buttonPressSfx == null) return;

            _buttonAudioSource = gameObject.AddComponent<AudioSource>();
            _buttonAudioSource.playOnAwake = false;
            _buttonAudioSource.spatialBlend = 0f;
        }

        public void Interact(GameObject interactor)
        {
            if (!isActiveAndEnabled || elevator == null || !elevator.CanTravel) return;
            if (elevator == null)
            {
                Debug.LogWarning("[ElevatorButtonInteract] Elevator is not assigned.", this);
                return;
            }

            if (buttonPressSfx != null)
                _buttonAudioSource.PlayOneShot(buttonPressSfx, buttonPressVolume);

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
