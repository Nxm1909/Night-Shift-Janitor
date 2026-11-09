using System.Collections;
using NightShiftJanitor.Core.Interfaces;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Button inside the elevator cabin. When the player interacts:
    ///   1. Doors close (animation).
    ///   2. Passengers are teleported to the destination elevator.
    ///   3. Destination doors auto-open after a short delay.
    ///
    /// If no door controller can be found the button falls back to instant teleport.
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/Elevator/Elevator Button Interact")]
    public sealed class ElevatorButtonInteract : MonoBehaviour, IInteractable
    {
        [Header("References")]
        [SerializeField] private ElevatorTeleporter elevator;

        [Tooltip("Door controller on this elevator. Auto-filled from the teleporter if empty.")]
        [SerializeField] private ElevatorDoorController doorController;

        [Header("Interaction")]
        [SerializeField] private string interactionPrompt = "[E] Sử dụng thang máy";

        [Header("Audio")]
        [SerializeField] private AudioClip buttonPressSfx;
        [SerializeField, Range(0f, 1f)] private float buttonPressVolume = 1f;

        private AudioSource _buttonAudioSource;
        private bool _isTraveling;

        // ── IInteractable ───────────────────────────────────────────────────

        public ElevatorTeleporter ControlledElevator => elevator;

        public string InteractionPrompt =>
            isActiveAndEnabled && elevator != null && elevator.CanTravel && !_isTraveling
                ? NightShiftJanitor.Localization.GameLocalization.Text(interactionPrompt)
                : string.Empty;

        public float HoldDuration => 0f;

        public void Interact(GameObject interactor)
        {
            if (!isActiveAndEnabled || elevator == null || !elevator.CanTravel || _isTraveling)
                return;

            PlayButtonSound();

            ElevatorDoorController door = ResolveDoorController();
            if (door != null)
                StartCoroutine(TravelWithDoorAnimation(door));
            else
                elevator.TryTravel();
        }

        // ── Travel sequence ─────────────────────────────────────────────────

        private IEnumerator TravelWithDoorAnimation(ElevatorDoorController sourceDoor)
        {
            _isTraveling = true;

            // 1. Close doors at this elevator.
            yield return sourceDoor.CloseDoorsRoutine();

            // 2. Teleport all passengers. If it fails, reopen the doors and stop.
            if (!elevator.TryTravel())
            {
                yield return sourceDoor.OpenDoorsRoutine();
                _isTraveling = false;
                yield break;
            }

            // 3. Schedule auto-open at the destination elevator.
            ElevatorTeleporter destination = elevator.DestinationElevator;
            ElevatorDoorController destDoor = destination != null ? destination.DoorController : null;

            if (destDoor == null)
            {
                Debug.LogWarning("[ElevatorButton] Destination has no ElevatorDoorController.", this);
            }
            else if (!destDoor.IsOpen)
            {
                destDoor.ScheduleAutoOpen();
            }

            _isTraveling = false;
        }

        // ── Internal ────────────────────────────────────────────────────────

        private ElevatorDoorController ResolveDoorController()
        {
            if (doorController == null && elevator != null)
                doorController = elevator.DoorController;
            return doorController;
        }

        private void Awake()
        {
            if (buttonPressSfx == null) return;
            _buttonAudioSource = gameObject.AddComponent<AudioSource>();
            _buttonAudioSource.playOnAwake = false;
            _buttonAudioSource.spatialBlend = 0f;
        }

        private void PlayButtonSound()
        {
            if (buttonPressSfx != null && _buttonAudioSource != null)
                _buttonAudioSource.PlayOneShot(buttonPressSfx, buttonPressVolume);
        }

        private void OnValidate()
        {
            if (elevator == null)
                elevator = GetComponentInParent<ElevatorTeleporter>();
            if (doorController == null && elevator != null)
                doorController = elevator.DoorController;
        }
    }
}
