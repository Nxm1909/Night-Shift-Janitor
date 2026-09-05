using System;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Elevator trigger — replaces TempShiftTrigger.
    ///
    /// Setup:
    ///   1. Add this component to the Elevator GameObject (or a child trigger volume).
    ///   2. Attach a Collider with Is Trigger = true.
    ///   3. Ensure the Player GameObject has the tag set in <see cref="playerTag"/>.
    ///   4. Wire ShiftTimeManager → Inspector field of ShiftTimeManager, NOT here.
    ///      (ShiftTimeManager subscribes to OnPlayerExited in its own OnEnable/OnDisable.)
    ///
    /// Behaviour:
    ///   - Player walks INTO the trigger  → recorded, nothing else happens.
    ///   - Player walks BACK OUT          → OnPlayerExited is raised once, trigger disables itself.
    ///
    /// TempShiftTrigger can now be removed from the scene.
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/TimeShift/Elevator")]
    [RequireComponent(typeof(Collider))]
    public sealed class Elevator : MonoBehaviour
    {
        [Tooltip("Tag on the Player GameObject (default: 'Player').")]
        [SerializeField] private string playerTag = "Player";

        /// <summary>Raised once when the player exits the elevator trigger.</summary>
        public event Action OnPlayerExited;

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
            enabled = false; // fire once — re-enable manually if needed

            OnPlayerExited?.Invoke();
            Debug.Log("[Elevator] Player exited — OnPlayerExited raised.");
        }

        /// <summary>
        /// Call this from animation events, button presses, or any external code
        /// to manually trigger the exit (bypasses the collider check).
        /// </summary>
        public void ActivateExit()
        {
            if (!enabled) return; // already fired
            _playerInside = false;
            enabled = false;
            OnPlayerExited?.Invoke();
            Debug.Log("[Elevator] ActivateExit() called manually.");
        }

        private void OnValidate()
        {
            if (TryGetComponent<Collider>(out var col) && !col.isTrigger)
                Debug.LogWarning("[Elevator] The Collider on this GameObject should have Is Trigger = true.", this);
        }
    }
}
