using System.Collections;
using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.UI;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Runs a closed-door ride with a brief transfer mask and an arrival chime.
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

        [Header("Ride")]
        [Tooltip("Travel duration. Ride audio plays only for this many seconds, then stops before the arrival ding and doors.")]
        [SerializeField, Min(0f)] private float rideSeconds = 10f;
        [SerializeField, Min(0f)] private float transferFadeSeconds = 0.15f;

        [Header("Audio")]
        [SerializeField] private AudioClip buttonPressSfx;
        [SerializeField, Range(0f, 1f)] private float buttonPressVolume = 1f;
        [SerializeField] private AudioClip rideMusic;
        [SerializeField, Range(0f, 1f)] private float rideMusicVolume = 0.45f;
        [SerializeField, Range(0f, .1f)] private float rideMusicPitchDropPerDay = 0.025f;
        [SerializeField, Range(.5f, 1f)] private float rideMusicLowestPitch = 0.88f;
        [SerializeField] private AudioClip arrivalSfx;
        [SerializeField, Range(0f, 1f)] private float arrivalVolume = 1f;

        private AudioSource _rideAudio;
        private Coroutine _ride;
        private ElevatorDoorController _sourceDoor;
        private ElevatorDoorController _destinationDoor;
        private CanvasGroup _transferMask;
        private bool _didTransfer;
        private bool _npcRide;
        private ElevatorServiceState _service;

        // ── IInteractable ───────────────────────────────────────────────────

        public ElevatorTeleporter ControlledElevator => elevator;

        public string InteractionPrompt =>
            CanStartRide()
                ? NightShiftJanitor.Localization.GameLocalization.Text(interactionPrompt)
                : string.Empty;

        public float HoldDuration => 0f;
        public bool IsRiding => _ride != null || _sourceDoor != null;

        public void Interact(GameObject interactor)
        {
            if (interactor == null || !CanStartRide() || !elevator.TryAuthorizePlayerRide(interactor.transform)) return;
            StartPassengerRide(interactor.transform);
        }

        public bool TryRideWithNpc(Transform passenger)
        {
            if (!passenger || !passenger.GetComponent<ElevatorPassenger>() || !CanStartRide(false)) return false;
            var body = passenger.GetComponent<CharacterController>();
            if (!elevator.IsInsideCabin(body ? body.bounds.center : passenger.position)) return false;
            var player = PlayerInputs.Instance;
            if (player && player.TryGetComponent<CharacterController>(out var playerBody) && elevator.IsInsideCabin(playerBody.bounds.center)) return false;
            return StartPassengerRide(passenger);
        }

        private bool StartPassengerRide(Transform passenger)
        {
            _npcRide = !passenger.GetComponent<PlayerController>();
            var source = ResolveDoorController();
            var destination = elevator.DestinationElevator.DoorController;
            if (source == null || destination == null)
            {
                return elevator.TryTravel(passenger);
            }

            _service=elevator.ServiceState;
            if(_service&&!_service.TryReserve()){_service=null;return false;}
            if (!source.TryReserveRide()){_service?.Release();_service=null;return false;}
            if (!destination.TryReserveRide())
            {
                source.ReleaseRide();
                _service?.Release();_service=null;
                return false;
            }
            _sourceDoor = source;
            _destinationDoor = destination;
            if (buttonPressSfx != null && buttonPressSfx != arrivalSfx) RideAudio.PlayOneShot(buttonPressSfx, buttonPressVolume);
            _ride = StartCoroutine(TravelWithDoorAnimation(passenger));
            return true;
        }

        private bool CanStartRide(bool requirePlayerInside = true)
        {
            if (!isActiveAndEnabled || elevator == null || !elevator.IsReadyToTravel || _sourceDoor != null||elevator.ServiceState?.IsBusy==true)
                return false;
            var player = PlayerInputs.Instance;
            if (requirePlayerInside && player != null && player.TryGetComponent<CharacterController>(out var body) &&
                !elevator.IsInsideCabin(body.bounds.center)) return false;
            return DoorAvailable(ResolveDoorController()) && DoorAvailable(elevator.DestinationElevator.DoorController);
        }

        private static bool DoorAvailable(ElevatorDoorController door) =>
            door == null || (door.isActiveAndEnabled && !door.IsAnimating && !door.IsRideReserved);

        private IEnumerator TravelWithDoorAnimation(Transform passenger)
        {
            if (!_npcRide) NightShiftJanitor.Core.SceneLookup.Find<ShiftTimeManager>()?.SetCinematicPaused(this, true);
            if (_sourceDoor.IsOpen) yield return _sourceDoor.CloseDoorsRoutine();
            if (_destinationDoor.IsOpen) yield return _destinationDoor.CloseDoorsRoutine();

            if (!_npcRide) yield return FadeTransfer(0f, 1f);
            // Transfer between two rendered black frames so the camera never shows the jump.
            yield return null;
            _didTransfer = elevator.TryTravel(passenger);
            float duration=rideSeconds;
            float openAt = Time.realtimeSinceStartup + duration;
            if (_didTransfer && rideMusic != null && !_npcRide)
            {
                RideAudio.clip = rideMusic;
                RideAudio.volume = rideMusicVolume;
                // The cabin speaker wears down a little every night: the same song, slower and lower.
                int day = PlayerDataManager.Instance?.Data?.run?.currentDay ?? 1;
                RideAudio.pitch = Mathf.Max(rideMusicLowestPitch, 1f - rideMusicPitchDropPerDay * (day - 1));
                RideAudio.loop = false;
                RideAudio.Play();
            }
            yield return null;
            if (!_npcRide) yield return FadeTransfer(1f, 0f);

            if (_didTransfer)
            {
                float remaining=Mathf.Max(0f,openAt-Time.realtimeSinceStartup);
                while(remaining>0f)
                {
                    if(!AudioListener.pause&&Time.timeScale>0f)remaining-=Time.unscaledDeltaTime;
                    yield return null;
                }
                if (_rideAudio != null) _rideAudio.Stop();
                if (arrivalSfx != null && !_npcRide)
                {
                    RideAudio.volume = 1f;
                    RideAudio.pitch = 1f;
                    RideAudio.PlayOneShot(arrivalSfx, arrivalVolume);
                }
                yield return _destinationDoor.OpenDoorsRoutine();
            }
            else
            {
                yield return _sourceDoor.OpenDoorsRoutine();
            }

            ReleaseRide();
        }

        private IEnumerator FadeTransfer(float from, float to)
        {
            if (_transferMask == null)
            {
                var root = new GameObject("Elevator Transfer Mask", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup), typeof(UnwarpedScreenOverlay));
                root.transform.SetParent(transform, false);
                var canvas = root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 200;
                _transferMask = root.GetComponent<CanvasGroup>();
                _transferMask.blocksRaycasts = false;

                var image = new GameObject("Black", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                image.rectTransform.SetParent(root.transform, false);
                image.rectTransform.anchorMin = Vector2.zero;
                image.rectTransform.anchorMax = Vector2.one;
                image.rectTransform.offsetMin = image.rectTransform.offsetMax = Vector2.zero;
                image.raycastTarget = false;
                image.color = Color.black;
            }

            _transferMask.alpha = from;
            for (float elapsed = 0f; elapsed < transferFadeSeconds; elapsed += Time.deltaTime)
            {
                _transferMask.alpha = Mathf.Lerp(from, to, elapsed / transferFadeSeconds);
                yield return null;
            }
            _transferMask.alpha = to;
        }

        private ElevatorDoorController ResolveDoorController()
        {
            if (doorController == null && elevator != null)
                doorController = elevator.DoorController;
            return doorController;
        }

        private AudioSource RideAudio
        {
            get
            {
                if (_rideAudio == null)
                {
                    _rideAudio = gameObject.AddComponent<AudioSource>();
                    // Mostly the cabin speaker's song: it follows the music slider.
                    NightShiftJanitor.Audio.AudioVolumes.Route(_rideAudio, NightShiftJanitor.Audio.AudioCategory.Music);
                    _rideAudio.playOnAwake = false;
                    _rideAudio.spatialBlend = 0f;
                }
                return _rideAudio;
            }
        }

        private void ReleaseRide()
        {
            NightShiftJanitor.Core.SceneLookup.Find<ShiftTimeManager>()?.SetCinematicPaused(this, false);
            if(_service)_service.Release();_service=null;
            if (_sourceDoor != null) _sourceDoor.ReleaseRide();
            if (_destinationDoor != null) _destinationDoor.ReleaseRide();
            _sourceDoor = _destinationDoor = null;
            _ride = null;
            _didTransfer = false;
            if (_transferMask != null) _transferMask.alpha = 0f;
        }

        private void OnDisable()
        {
            if (_ride == null) return;
            StopCoroutine(_ride);
            var exitDoor = _didTransfer ? _destinationDoor : _sourceDoor;
            if (_rideAudio != null) _rideAudio.Stop();
            ReleaseRide();
            if (exitDoor != null && exitDoor.isActiveAndEnabled) exitDoor.OpenDoors();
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
