using NightShiftJanitor.Core.Interfaces;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Call button placed outside the elevator.
    /// When the player interacts, the elevator doors open via <see cref="ElevatorDoorController"/>.
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/Elevator/Elevator Call Button")]
    public sealed class ElevatorCallButtonInteract : MonoBehaviour, IInteractable
    {
        [Header("References")]
        [Tooltip("The door controller on the elevator whose doors should open.")]
        [SerializeField] private ElevatorDoorController doorController;

        [Header("Interaction")]
        [SerializeField] private string interactionPrompt = "[E] Gọi thang máy";

        [Header("Audio")]
        [SerializeField] private AudioClip buttonPressSfx;
        [SerializeField, Range(0f, 1f)] private float buttonPressVolume = 1f;

        private AudioSource _audioSource;

        // ── IInteractable ───────────────────────────────────────────────────

        public string InteractionPrompt =>
            isActiveAndEnabled && doorController != null && !doorController.IsAnimating && !doorController.IsRideReserved
                ? NightShiftJanitor.Localization.GameLocalization.Text(interactionPrompt)
                : string.Empty;

        public float HoldDuration => 0f;

        public void Interact(GameObject interactor)
        {
            if (!isActiveAndEnabled || doorController == null || doorController.IsAnimating || doorController.IsRideReserved)
                return;

            PlayButtonSound();
            doorController.OpenDoors();
        }

        // ── Internal ────────────────────────────────────────────────────────

        private void Awake()
        {
            if (buttonPressSfx == null) return;
            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.playOnAwake = false;
            _audioSource.spatialBlend = 0f;
        }

        private void PlayButtonSound()
        {
            if (buttonPressSfx != null && _audioSource != null)
                _audioSource.PlayOneShot(buttonPressSfx, buttonPressVolume);
        }

        private void OnValidate()
        {
            if (doorController == null)
                doorController = GetComponentInParent<ElevatorDoorController>();
        }
    }
}
