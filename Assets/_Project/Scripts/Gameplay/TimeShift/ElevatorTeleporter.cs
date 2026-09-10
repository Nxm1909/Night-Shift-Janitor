using UnityEngine;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Teleports the player to a specified destination when they enter this trigger.
    /// Safely handles Unity's CharacterController by temporarily disabling it during the teleport.
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/TimeShift/Elevator Teleporter")]
    [RequireComponent(typeof(Collider))]
    public sealed class ElevatorTeleporter : MonoBehaviour
    {
        [Tooltip("The destination Transform to teleport the player to (e.g. inside the receiving elevator).")]
        [SerializeField] private Transform destination;

        [Tooltip("Tag on the Player GameObject (default: 'Player').")]
        [SerializeField] private string playerTag = "Player";

        private void OnTriggerEnter(Collider other)
        {
            Debug.Log($"[ElevatorTeleporter] Something entered trigger: {other.name} with Tag: {other.tag}");

            // Find the topmost ancestor that has the required player tag.
            Transform candidate = other.transform;
            Transform playerRoot = null;
            while (candidate != null)
            {
                if (candidate.CompareTag(playerTag))
                {
                    playerRoot = candidate;
                }
                candidate = candidate.parent;
            }
            if (playerRoot == null)
            {
                Debug.Log($"[ElevatorTeleporter] Ignored {other.name} because no ancestor carries tag '{playerTag}'.");
                return;
            }

            if (destination == null)
            {
                Debug.LogError("[ElevatorTeleporter] Destination is not assigned in the Inspector!", this);
                return;
            }

            // Teleport the identified root (which contains camera, model, etc.).
            CharacterController cc = playerRoot.GetComponent<CharacterController>();
            if (cc != null)
            {
                cc.enabled = false;
                playerRoot.position = destination.position;
                playerRoot.rotation = destination.rotation;
                cc.enabled = true;
                Debug.Log($"[ElevatorTeleporter] Teleported CharacterController root {playerRoot.name} to {destination.position}");
            }
            else
            {
                playerRoot.position = destination.position;
                playerRoot.rotation = destination.rotation;
                Debug.Log($"[ElevatorTeleporter] Teleported root Transform {playerRoot.name} to {destination.position}");
            }
        }

        private void OnValidate()
        {
            if (TryGetComponent<Collider>(out var col) && !col.isTrigger)
            {
                Debug.LogWarning("[ElevatorTeleporter] Collider should have Is Trigger = true.", this);
            }
        }
    }
}
