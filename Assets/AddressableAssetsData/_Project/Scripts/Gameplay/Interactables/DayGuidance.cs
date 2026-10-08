using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Gameplay.TimeShift;
using UnityEngine;

public sealed class DayGuidance : MonoBehaviour
{
    [SerializeField] private MissionSystem mission;
    [SerializeField] private PushableCart cart;
    [SerializeField] private ElevatorTeleporter elevator;
    [SerializeField] private InteractableDoor door;
    private Collider _cabin;
    private int _stage = 1;
    private float _nextRefresh;
    public int Stage => _stage;
    public void RestoreStage(int stage) => _stage = Mathf.Clamp(stage, 1, 5);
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
            if (_stage == 4 && door != null && door.IsOpen) _stage = 5;
        }
        foreach (var target in GuidanceTarget.Targets)
        {
            bool show = !mission.AreAllObjectivesCompleted && target.IsAvailable;
            if (!mission.IsAccepted) show &= target.Role == GuidanceRole.Note;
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
