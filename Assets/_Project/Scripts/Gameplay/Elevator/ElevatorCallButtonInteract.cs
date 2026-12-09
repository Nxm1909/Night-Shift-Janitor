using NightShiftJanitor.Core.Interfaces;
using System.Collections;
using UnityEngine.Serialization;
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
        [FormerlySerializedAs("buttonPressSfx")]
        [SerializeField] private AudioClip arrivalSfx;
        [FormerlySerializedAs("buttonPressVolume")]
        [SerializeField, Range(0f, 1f)] private float arrivalVolume = 1f;
        [Tooltip("Travel time when the cabin is at the other stop. A cabin already here opens immediately.")]
        [SerializeField, Min(0f)] private float callDelaySeconds = 2f;

        private AudioSource _audioSource;
        private Coroutine _call;
        private ElevatorServiceState _service;
        private ElevatorDoorController _reservedTarget, _reservedSource;
        private ElevatorTeleporter Stop => doorController ? doorController.GetComponentInChildren<ElevatorTeleporter>(true) : null;
        private bool ServiceAvailable => !Stop || !Stop.ServiceState || !Stop.ServiceState.IsBusy;
        public bool IsCalling => _call!=null;
        public ElevatorDoorController ControlledDoor => doorController;

        // ── IInteractable ───────────────────────────────────────────────────

        public string InteractionPrompt =>
            isActiveAndEnabled && _call==null && ServiceAvailable && doorController != null && !doorController.IsOpen && !doorController.IsAnimating && !doorController.IsRideReserved
                ? NightShiftJanitor.Localization.GameLocalization.Text(interactionPrompt)
                : string.Empty;

        public float HoldDuration => 0f;

        public void Interact(GameObject interactor)
        {
            if (!isActiveAndEnabled || _call!=null || !ServiceAvailable || doorController == null || doorController.IsOpen || doorController.IsAnimating || doorController.IsRideReserved)
                return;

            _call=StartCoroutine(CallElevator());
        }

        // ── Internal ────────────────────────────────────────────────────────

        private void Awake()
        {
            if (arrivalSfx == null) return;
            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.playOnAwake = false;
            _audioSource.spatialBlend = 0f;
        }

        private IEnumerator CallElevator()
        {
            var stop=Stop;
            var service=stop ? stop.ServiceState : null;
            if(service)
            {
                if(!service.TryReserve())yield break;
                _service=service;
            }
            if(!doorController.TryReserveRide()){ReleaseCall();yield break;}
            _reservedTarget=doorController;
            NightShiftJanitor.Core.SceneLookup.Find<ShiftTimeManager>()?.SetCinematicPaused(this, true);
            // Always yield once so StartCoroutine cannot retain an already completed handle.
            yield return null;
            if(service&&!service.IsAt(stop))
            {
                var source=service.CurrentLocation;
                var sourceDoor=source.DoorController;
                if(source.HasActorsInCabin){ReleaseCall();yield break;}
                while(sourceDoor&&sourceDoor.IsAnimating)yield return null;
                if(sourceDoor&&!sourceDoor.TryReserveRide()){ReleaseCall();yield break;}
                _reservedSource=sourceDoor;
                if(sourceDoor)yield return sourceDoor.CloseDoorsRoutine();
                yield return new WaitForSeconds(callDelaySeconds);
                // A very recent arrival may still have its double-input cooldown.
                while(source.isActiveAndEnabled&&!source.IsReadyToTravel)yield return null;
                if(source.HasActorsInCabin||!source.TryRelocateUnattended())
                {
                    if(sourceDoor)yield return sourceDoor.OpenDoorsRoutine();
                    ReleaseCall();yield break;
                }
            }
            if(arrivalSfx&&_audioSource)_audioSource.PlayOneShot(arrivalSfx,arrivalVolume);
            yield return doorController.OpenDoorsRoutine();
            ReleaseCall();
        }

        private void ReleaseCall()
        {
            NightShiftJanitor.Core.SceneLookup.Find<ShiftTimeManager>()?.SetCinematicPaused(this, false);
            if(_reservedTarget)_reservedTarget.ReleaseRide();
            if(_reservedSource)_reservedSource.ReleaseRide();
            if(_service)_service.Release();
            _reservedSource=_reservedTarget=null;_service=null;_call=null;
        }
        private void OnDisable(){if(_call!=null)StopCoroutine(_call);ReleaseCall();}

        private void OnValidate()
        {
            if (doorController == null)
                doorController = GetComponentInParent<ElevatorDoorController>();
        }
    }
}
