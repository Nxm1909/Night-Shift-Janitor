using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Marks the root Transform that an elevator should transport. Use this on carts or other
    /// compound objects when their colliders are on child GameObjects.
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/Elevator/Elevator Passenger")]
    [DisallowMultipleComponent]
    public sealed class ElevatorPassenger : MonoBehaviour
    {
        public Transform TransportRoot => transform;
    }
}
