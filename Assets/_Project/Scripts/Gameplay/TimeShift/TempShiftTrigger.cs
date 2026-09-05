using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Temporary trigger that stands in for the real Elevator until it is implemented.
    ///
    /// Setup: Add this component to a Cube with a Box Collider set to Is Trigger.
    ///        Place the cube where the player "exits" (e.g. in the doorway).
    ///        Make sure the Player GameObject has the tag set in <see cref="playerTag"/>.
    ///
    /// Behaviour: When the player walks INTO the cube trigger nothing happens.
    ///            When the player walks BACK OUT, ShiftTimeManager.TryStartShift() is called.
    ///
    /// Removal: When the real Elevator calls shiftTimeManager.TryStartShift() (or raises
    ///          Elevator.OnPlayerExited which ShiftTimeManager subscribes to), simply
    ///          delete this component and its GameObject — no other code needs to change.
    ///
    /// TODO: Remove this component when Elevator is fully implemented.
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/TimeShift/Temp Shift Trigger")]
    public sealed class TempShiftTrigger : MonoBehaviour
    {
        [Tooltip("Tag on the Player GameObject (default: 'Player').")]
        [SerializeField] private string playerTag = "Player";

        [Tooltip("ShiftTimeManager in the scene.")]
        [SerializeField] private ShiftTimeManager shiftTimeManager;

        private bool _playerInside;

        private void OnTriggerEnter(Collider other)
        {
            if (!other.CompareTag(playerTag)) return;
            _playerInside = true;
        }

        private void OnTriggerExit(Collider other)
        {
            if (!other.CompareTag(playerTag)) return;
            if (!_playerInside) return;

            _playerInside = false;
            enabled = false; // fire once only — re-enable if needed

            // TODO: Replace this call with Elevator.OnPlayerExited when Elevator is ready.
            shiftTimeManager?.TryStartShift();
        }

        private void OnValidate()
        {
            if (!TryGetComponent<Collider>(out var col) || !col.isTrigger)
                Debug.LogWarning("[TempShiftTrigger] Requires a Collider with Is Trigger = true.", this);
        }
    }
}
