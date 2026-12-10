using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;

public sealed class DayGuidance : MonoBehaviour
{
    [SerializeField] private MissionSystem mission;
    [SerializeField] private WorldItemPickup flashlight;
    [SerializeField] private PushableCart cart;
    [SerializeField] private ElevatorTeleporter elevator;
    [SerializeField] private ElevatorCallButtonInteract callButton;
    [SerializeField] private ElevatorButtonInteract rideButton;
    [SerializeField] private ShiftTimeManager shift;
    [SerializeField] private InteractableDoor door;
    [SerializeField] private SmillyChaseEncounter classroomDoors;
    [SerializeField] private LightSwitchInteract classroomLightSwitch;
    [SerializeField] private SmillyFirstEntryEncounter classroomSmilly;
    [SerializeField] private Material outlineMaterial;
    [SerializeField, Min(0f)] private float callButtonGuideDistance = 3f;

    // These values are persisted by GameplaySaveBridge.
    private const int CartStage = 1;
    private const int ElevatorStage = 2;
    private const int RideButtonStage = 3;
    private const int ClassroomStage = 4;
    private const int ObjectiveStage = 5;
    internal const int LightSwitchStage = 6;

    private ClassroomHidingDoor _classroomDoor;
    private GuidanceTarget _flashlightTarget;
    private GuidanceTarget _cartTarget;
    private GuidanceTarget _cabinTarget;
    private GuidanceTarget _callTarget;
    private GuidanceTarget _rideTarget;
    private GuidanceTarget _doorTarget;
    private GuidanceTarget _switchTarget;
    private PlayerDialogueUI _classroomDialogue;
    private int _stage = CartStage;
    private float _nextRefresh;
    // A saved completed push is already ready. Only a new first push starts the
    // one-second gameplay timer; RestoreStage and releasing the cart preserve it.
    private float _firstCartDoorReadyAt = float.NegativeInfinity;
    private ElevatorTeleporter[] _elevators;
    private bool _handInGuided;

    public int Stage => _stage;

    public void RestoreStage(int stage)
    {
        _stage = Mathf.Clamp(stage, CartStage, LightSwitchStage);
        _nextRefresh=0f;
        _classroomDialogue = null;
        RestoreClassroomDoor();
    }

    private void RestoreClassroomDoor()
    {
        if (_classroomDoor != null)
            _classroomDoor.SetBothOpen((_stage == ObjectiveStage || _stage == LightSwitchStage) &&
                !classroomDoors.HasBlackoutThisShift);
    }

    private void Start()
    {
        _elevators=FindObjectsByType<ElevatorTeleporter>(FindObjectsSortMode.None);
        if(cart!=null)_cartTarget=Guide(cart.gameObject,GuidanceRole.Cart);
        if (flashlight != null)
            _flashlightTarget = Guide(flashlight.PersistenceRoot, GuidanceRole.Flashlight);

        if (elevator != null)
        {
            Transform cabinRoot = elevator.DoorController != null
                ? elevator.DoorController.transform : elevator.transform.parent;
            if (cabinRoot != null)
            {
                if (rideButton == null)
                    rideButton = System.Array.Find(cabinRoot.GetComponentsInChildren<ElevatorButtonInteract>(true),
                        button => button.ControlledElevator == elevator);
                var cabinMeshes = System.Array.FindAll(cabinRoot.GetComponentsInChildren<MeshFilter>(true),
                    mesh => (callButton == null || !mesh.transform.IsChildOf(callButton.transform)) &&
                        (rideButton == null || !mesh.transform.IsChildOf(rideButton.transform)));
                _cabinTarget = Guide(cabinRoot.gameObject, GuidanceRole.Elevator, cabinMeshes);
                if (callButton != null)
                {
                    Vector3 outward = Vector3.ProjectOnPlane(callButton.transform.position -
                        elevator.GetComponent<Collider>().bounds.center, Vector3.up).normalized;
                    Vector3 absOutward = new Vector3(Mathf.Abs(outward.x), 0f, Mathf.Abs(outward.z));
                    float front = float.NegativeInfinity;
                    foreach (MeshFilter mesh in cabinMeshes)
                    {
                        if (!mesh.TryGetComponent(out MeshRenderer renderer)) continue;
                        Bounds bounds = renderer.bounds;
                        front = Mathf.Max(front, Vector3.Dot(bounds.center, outward) +
                            Vector3.Dot(bounds.extents, absOutward));
                    }
                    if (outward != Vector3.zero && !float.IsNegativeInfinity(front))
                        _cabinTarget.SetFrontSlice(outward, front - 0.65f);
                }
            }
        }

        if (callButton != null) _callTarget = Guide(callButton.gameObject, GuidanceRole.ElevatorCallButton);
        if (rideButton != null) _rideTarget = Guide(rideButton.gameObject, GuidanceRole.ElevatorButton);
        if (door != null) _doorTarget = Guide(door.gameObject, GuidanceRole.Door);
        if (classroomLightSwitch != null)
            _switchTarget = Guide(classroomLightSwitch.gameObject, GuidanceRole.Objective);
    }

    private GuidanceTarget Guide(GameObject root, GuidanceRole role, MeshFilter[] meshes = null)
    {
        if (root.TryGetComponent<GuidanceTarget>(out var target)) return target;
        target = root.AddComponent<GuidanceTarget>();
        target.Configure(role, outlineMaterial, meshes ?? root.GetComponentsInChildren<MeshFilter>(true));
        return target;
    }

    internal void PreparePowerCheckOutline(LightSwitchInteract lightSwitch)
    {
        Guide(lightSwitch.gameObject, GuidanceRole.PowerCheck);
    }

    private void ResolveClassroomDoor()
    {
        if (_classroomDoor != null || classroomDoors == null || classroomLightSwitch == null || elevator == null)
            return;

        var destination = elevator.DestinationElevator;
        Vector3 entrance = destination != null ? destination.transform.position : elevator.transform.position;
        _classroomDoor = classroomDoors.FindGuidanceDoor(classroomLightSwitch.transform, entrance);
        if (_classroomDoor == null) return;

        _doorTarget = Guide(_classroomDoor.gameObject, GuidanceRole.Door, _classroomDoor.GuidanceMeshes);
        RestoreClassroomDoor();
    }

    private void OnEnable()
    {
        if (elevator != null) elevator.Travelled += OnTravelled;
        PushableCart.PushingStateChanged+=OnCartPushingChanged;
    }

    private void OnDisable()
    {
        if (elevator != null) elevator.Travelled -= OnTravelled;
        PushableCart.PushingStateChanged-=OnCartPushingChanged;
        foreach (var target in GuidanceTarget.Targets) target.SetHighlighted(false);
    }

    private void OnTravelled()
    {
        if (mission != null && mission.IsAccepted && _stage < ClassroomStage)
            _stage = ClassroomStage;
        _nextRefresh=0f;
    }

    private void OnCartPushingChanged(bool pushing)
    {
        var run=PlayerDataManager.Instance?.Data?.run;
        // Cart use is a gameplay fact, independent of which cabin was used or whether
        // the guard / hallway dialogue has finished advancing the tutorial.
        if(pushing&&cart&&cart.IsPushedBy(PlayerInputs.Instance?.transform)&&run?.currentDay==1&&!run.firstWorkCartPushed&&mission?.IsAccepted==true)
        {
            run.firstWorkCartPushed=true;
            _firstCartDoorReadyAt=Time.time+1f;
            _nextRefresh=0f;
        }
    }

    private void RefreshWorldProgress()
    {
        if (mission?.IsAccepted != true) return;
        bool onWorkFloor = shift != null && shift.CurrentPhase == ShiftPhase.IN_PROGRESS &&
            (classroomDoors == null || classroomDoors.PlayerOnHuntFloor);
        // OnTravelled is subscribed to the configured cabin only. The player may
        // arrive through another cabin, or restore an older elevator guidance stage.
        if (cart != null && cart.IsPushedBy(PlayerInputs.Instance?.transform))
            OnCartPushingChanged(true);
        var run=PlayerDataManager.Instance?.Data?.run;
        // The first push already proves arrival at the work cart. Do not wait for
        // a floor trigger, the guard's return trip, or narrative progress.
        if ((onWorkFloor || run?.currentDay==1&&run.firstWorkCartPushed) && _stage < ClassroomStage)
            _stage=ClassroomStage;
    }

    private void Update()
    {
        if (Time.unscaledTime < _nextRefresh) return;
        _nextRefresh = Time.unscaledTime + 0.15f;
        ResolveClassroomDoor();
        RefreshWorldProgress();

        // The shift can be handed in (every task done, or The Thing escaped): the notebook was used to accept the
        // shift, so mark it as not yet used again and outline it until the player hands the shift in there.
        bool handIn = CanHandInShift;
        if (handIn && !_handInGuided)
            foreach (var target in GuidanceTarget.Targets)
                if (target != null && target.Role == GuidanceRole.Note) target.ResetInteraction();
        _handInGuided = handIn;

        GuidanceTarget selected = null;
        if (!handIn && mission != null && mission.IsAccepted && !mission.AreAllObjectivesCompleted)
            selected = SelectTarget();

        foreach (var target in GuidanceTarget.Targets)
            target.SetHighlighted(ShouldHighlight(target, selected), allowUnlitSwitch:
                target == _switchTarget && _stage == LightSwitchStage);
    }

    private GuidanceTarget SelectTarget()
    {
        var orientation=PlayerDataManager.Instance?.Data?.run;
        if(_stage<ClassroomStage&&orientation?.currentDay==1&&orientation.guardOrientationStep>0&&orientation.guardOrientationStep<3)return null;
        if(orientation?.currentDay==1&&orientation.guardOrientationStep==3&&_stage==CartStage)_stage=ElevatorStage;
        if(_stage<ClassroomStage&&orientation?.currentDay==1&&orientation.guardOrientationStep==3&&elevator!=null&&PlayerInputs.Instance!=null&&
            PlayerInputs.Instance.TryGetComponent<CharacterController>(out var tutorialBody)&&elevator.IsInsideCabin(tutorialBody.bounds.center))
            return elevator.DoorController?.IsRideReserved==true?null:_rideTarget;
        if (_stage == CartStage) _stage = ElevatorStage;

        if(orientation?.currentDay==1&&_stage==ClassroomStage&&!orientation.firstWorkCartPushed)
        {
            return CanRevealCart() ? _cartTarget : null;
        }

        if (_stage == ElevatorStage || _stage == RideButtonStage)
        {
            bool playerInside = elevator != null && PlayerInputs.Instance != null &&
                PlayerInputs.Instance.TryGetComponent<CharacterController>(out var rider) && elevator.IsInsideCabin(rider.bounds.center);
            _stage = playerInside ? RideButtonStage : ElevatorStage;
            var cabinDoor = elevator != null ? elevator.DoorController : null;
            if (cabinDoor != null && cabinDoor.IsRideReserved) return null;

            var player = PlayerInputs.Instance;
            if (callButton != null && cabinDoor != null && !cabinDoor.IsOpen)
            {
                bool nearButton = player != null &&
                    (player.transform.position - callButton.transform.position).sqrMagnitude <=
                    callButtonGuideDistance * callButtonGuideDistance;
                return nearButton ? (cabinDoor.IsAnimating ? null : _callTarget) : _cabinTarget;
            }

            return playerInside ? _rideTarget : _cabinTarget;
        }

        bool blackout = classroomDoors != null && classroomDoors.HasBlackoutThisShift;
        if (_stage == ClassroomStage)
        {
            var cabinDoor = elevator != null ? elevator.DoorController : null;
            bool firstCartPushed=orientation?.currentDay==1&&orientation.firstWorkCartPushed;
            if (firstCartPushed && Time.time < _firstCartDoorReadyAt) return null;
            if (!firstCartPushed && ((cabinDoor != null && cabinDoor.IsRideReserved) ||
                (shift != null && shift.CurrentPhase != ShiftPhase.IN_PROGRESS)))
                return null;

            if (blackout || (_classroomDoor == null && door != null && door.IsOpen))
                _stage = ObjectiveStage;
            else if (_classroomDoor != null && (PlayerIsInsideClassroom() || classroomSmilly?.HasEntered==true&&_classroomDoor.IsOpen))
            {
                if (classroomSmilly?.IsMarceMeetingActive == true) return null;
                if (classroomLightSwitch != null && !classroomLightSwitch.LightsOn)
                {
                    _stage = LightSwitchStage;
                    // On day one Smilly's encounter plays its own look-around and lines for the dark room.
                    if (classroomSmilly == null || (PlayerDataManager.Instance?.Data?.run?.smillyClassroomIntroductionSeen!=true && !classroomSmilly.IsIntroductionPending &&
                        !classroomSmilly.IsIntroductionDialoguePlaying && !classroomSmilly.IsVisible))
                    {
                        _classroomDialogue = PlayerDialogueUI.ShowThoughtUntil(
                            () => _stage != LightSwitchStage || classroomLightSwitch == null || classroomLightSwitch.LightsOn,
                            PlayerDialogueUI.Bilingual("Sao tối vậy ta", "It's so dark in here"),
                            PlayerDialogueUI.Bilingual("Nên mở đèn lên mới được", "I should turn on the lights"));
                    }
                }
                else _stage = ObjectiveStage;
            }
            else if (_classroomDoor == null || (!_classroomDoor.IsOpen && !_classroomDoor.IsOpening))
                return _doorTarget;
        }

        if (_stage == LightSwitchStage)
        {
            if (classroomLightSwitch == null || classroomLightSwitch.LightsOn || blackout)
                _stage = ObjectiveStage;
            else
                return _switchTarget;
        }

        return null;
    }

    private bool PlayerIsInsideClassroom()
    {
        var player = PlayerInputs.Instance;
        if (player == null) return false;
        Vector3 position = player.TryGetComponent<CharacterController>(out var body)
            ? body.bounds.center : player.transform.position;
        return _classroomDoor.IsInside(position) && _classroomDoor.BelongsToRoomAt(position);
    }

    private bool CanRevealCart()
    {
        var player=PlayerInputs.Instance;
        if(player==null||!player.TryGetComponent<CharacterController>(out var body))return false;
        foreach(var cabin in _elevators)
            if(cabin&&cabin.IsInsideCabin(body.bounds.center))
                return cabin.DoorController!=null&&cabin.DoorController.IsOpen&&!cabin.DoorController.IsAnimating;
        return true;
    }

    private bool CanHandInShift => mission != null && mission.IsAccepted && shift != null &&
        shift.CurrentPhase == ShiftPhase.IN_PROGRESS &&
        (mission.AreAllObjectivesCompleted || CartReturnZone.EscapedTheThingToday);

    private bool ShouldHighlight(GuidanceTarget target, GuidanceTarget selected)
    {
        if (target == null || target.IsCleaningTarget) return false;
        if (SnatcherPowerOutage.Active?.HasPowerCut == true)
            return SnatcherPowerOutage.Active.ShouldHighlight(target);
        if (target.TryGetComponent<ElectricalCabinetRepair>(out var cabinet))
            return !string.IsNullOrEmpty(cabinet.InteractionPrompt) && PlayerInputs.Instance != null && PlayerInputs.Instance.IsInteractHeld;
        var orientation=PlayerDataManager.Instance?.Data?.run;
        if(_stage<ClassroomStage&&orientation?.currentDay==1&&orientation.guardOrientationStep==1)
            return mission!=null&&!mission.IsAccepted&&target.Role==GuidanceRole.Note&&target.IsAvailable;
        if(_stage<ClassroomStage&&orientation?.currentDay==1&&orientation.guardOrientationStep==2)return false;
        if (CanHandInShift) return target.Role == GuidanceRole.Note && target.IsAvailable;
        if (mission == null || mission.AreAllObjectivesCompleted) return false;
        if (!mission.IsAccepted) return target.Role == GuidanceRole.Note && target.IsAvailable;
        if (selected != null) return target == selected;

        if (_stage == CartStage)
            return (flashlight == null || !flashlight.isActiveAndEnabled) &&
                target.Role == GuidanceRole.Cart && target.IsAvailable;
        if (_stage != ObjectiveStage || target.Role != GuidanceRole.Objective || !target.IsAvailable)
            return false;

        foreach (var state in mission.ObjectiveStates)
            if (state.Defintion.ObjectiveId == target.Objective && !state.IsCompleted && mission.IsObjectiveVisible(state))
                return true;
        return false;
    }
}
