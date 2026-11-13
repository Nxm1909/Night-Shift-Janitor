using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEngine;

public sealed class DayGuidance : MonoBehaviour
{
    [SerializeField] private MissionSystem mission;
    [SerializeField] private PushableCart cart;
    [SerializeField] private ElevatorTeleporter elevator;
    [SerializeField] private InteractableDoor door;
    [SerializeField] private SmillyChaseEncounter classroomDoors;
    [SerializeField] private LightSwitchInteract classroomLightSwitch;
    [SerializeField] private Material outlineMaterial;

    // Keep the saved value 5 for the existing objective guidance.
    internal const int LightSwitchStage = 6;
    private ClassroomHidingDoor _classroomDoor;
    private GuidanceTarget _switchTarget;
    private Collider _cabin;
    private int _stage = 1;
    private float _nextRefresh;
    public int Stage => _stage;
    public void RestoreStage(int stage)
    {
        _stage = Mathf.Clamp(stage, 1, LightSwitchStage);
        RestoreClassroomDoor();
    }

    private void RestoreClassroomDoor()
    {
        if (_classroomDoor != null)
            _classroomDoor.SetBothOpen((_stage == 5 || _stage == LightSwitchStage) && !classroomDoors.HasBlackoutThisShift);
    }

    private void Start()
    {
        if (elevator != null && outlineMaterial != null)
        {
            Transform cabinRoot = elevator.transform.parent;
            if (cabinRoot != null && !cabinRoot.TryGetComponent<GuidanceTarget>(out _))
                cabinRoot.gameObject.AddComponent<GuidanceTarget>().Configure(
                    GuidanceRole.Elevator, outlineMaterial, cabinRoot.GetComponentsInChildren<MeshFilter>(true));

            foreach (var button in cabinRoot != null ? cabinRoot.GetComponentsInChildren<ElevatorButtonInteract>(true)
                                                     : System.Array.Empty<ElevatorButtonInteract>())
            {
                if (button.ControlledElevator != elevator || button.TryGetComponent<GuidanceTarget>(out _)) continue;
                button.gameObject.AddComponent<GuidanceTarget>().Configure(
                    GuidanceRole.ElevatorButton, outlineMaterial, button.GetComponentsInChildren<MeshFilter>(true));
            }
        }

        if (classroomDoors != null && classroomLightSwitch != null && elevator != null)
        {
            Vector3 entrance = elevator.DestinationElevator != null
                ? elevator.DestinationElevator.transform.position : elevator.transform.position;
            _classroomDoor = classroomDoors.FindGuidanceDoor(classroomLightSwitch.transform, entrance);
            if (_classroomDoor != null)
                _classroomDoor.gameObject.AddComponent<GuidanceTarget>().Configure(
                    GuidanceRole.Door, outlineMaterial, _classroomDoor.GuidanceMeshes);
            RestoreClassroomDoor();
        }

        if (classroomLightSwitch != null)
        {
            _switchTarget = classroomLightSwitch.GetComponent<GuidanceTarget>();
            if (_switchTarget == null)
            {
                _switchTarget = classroomLightSwitch.gameObject.AddComponent<GuidanceTarget>();
                _switchTarget.Configure(GuidanceRole.Objective, outlineMaterial,
                    classroomLightSwitch.GetComponentsInChildren<MeshFilter>(true));
            }
        }
    }
    private void OnEnable() { if (elevator != null) elevator.Travelled += OnTravelled; }
    private void OnDisable()
    {
        if (elevator != null) elevator.Travelled -= OnTravelled;
        foreach (var target in GuidanceTarget.Targets) target.SetHighlighted(false);
    }
    private void Awake() { if (elevator != null) _cabin = elevator.GetComponent<Collider>(); }
    private void OnTravelled()
    {
        if (mission != null && mission.IsAccepted && _stage == 3) _stage = 4;
    }
    private void Update()
    {
        if (Time.unscaledTime < _nextRefresh) return;
        _nextRefresh = Time.unscaledTime + 0.15f;
        if (mission == null) return;
        if (mission.IsAccepted)
        {
            if (_stage == 1 && cart != null && cart.IsPushing) _stage = 2;
            if (_stage == 2 && cart != null && !cart.IsPushing && _cabin != null && _cabin.bounds.Contains(cart.Center)) _stage = 3;
            // Taking the cart out again returns guidance to the cabin, not its button.
            if (_stage == 3 && cart != null && (cart.IsPushing || _cabin == null || !_cabin.bounds.Contains(cart.Center))) _stage = 2;
            bool doorOpened = _classroomDoor != null ? _classroomDoor.IsOpen : door != null && door.IsOpen;
            bool blackout = classroomDoors != null && classroomDoors.HasBlackoutThisShift;
            if (_stage == 4 && (doorOpened || blackout))
            {
                if (classroomLightSwitch != null && !classroomLightSwitch.LightsOn && !blackout)
                {
                    _stage = LightSwitchStage;
                    PlayerDialogueUI.ShowForSeconds(3f,
                        GameLocalization.Pair("Trong này tối quá. Mình bật đèn lên thôi.", "It's dark in here. Let's turn the lights on."));
                }
                else _stage = 5;
            }
            if (_stage == LightSwitchStage && (classroomLightSwitch == null || classroomLightSwitch.LightsOn || blackout))
                _stage = 5;
        }
        foreach (var target in GuidanceTarget.Targets)
        {
            bool show = !mission.AreAllObjectivesCompleted && target.IsAvailable;
            if (!mission.IsAccepted) show &= target.Role == GuidanceRole.Note;
            else if (_stage == LightSwitchStage) show = !mission.AreAllObjectivesCompleted && target == _switchTarget;
            else if (_stage < 5) show &= (int)target.Role == _stage;
            else
            {
                show &= target.Role == GuidanceRole.Objective;
                bool active = false;
                foreach (var state in mission.ObjectiveStates)
                    if (state.Defintion.ObjectiveId == target.Objective && !state.IsCompleted && mission.IsObjectiveVisible(state)) active = true;
                show &= active;
            }
            if (target.Role == GuidanceRole.Elevator)
                show &= elevator != null && target.GetComponentInChildren<ElevatorTeleporter>(true) == elevator;
            if (target.Role == GuidanceRole.ElevatorButton)
            {
                var button = target.GetComponent<ElevatorButtonInteract>();
                show &= button != null && button.isActiveAndEnabled && button.ControlledElevator == elevator;
            }
            target.SetHighlighted(show);
        }
    }
}
