using System;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Elevator stub — exposes OnPlayerExited for ShiftTimeManager to subscribe to.
    /// ShiftTimeManager wires this in OnEnable/OnDisable.
    /// The real door/animation/interaction logic will be added here later;
    /// only ActivateExit() needs to be called at the right moment.
    /// </summary>
    public sealed class Elevator : MonoBehaviour
    {
        [SerializeField] private ShiftTimeManager shiftTimeManager;

        /// <summary>Raised when the player exits the elevator.</summary>
        public event Action OnPlayerExited;

        /// <summary>
        /// Returns true while the shift hasn't started yet.
        /// </summary>
        public bool CanStartShift() =>
            shiftTimeManager == null || shiftTimeManager.CurrentPhase == ShiftPhase.PREPARING;

        /// <summary>
        /// Call this from door animation events, button presses, or any trigger
        /// when the player physically exits the elevator.
        /// </summary>
        public void ActivateExit()
        {
            if (!CanStartShift()) return;
            OnPlayerExited?.Invoke();
        }
    }
}
