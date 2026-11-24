using System.Collections.Generic;
using NightShiftJanitor.Core;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Scene-local trigger boundary for the bleeding event.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public sealed class BleedingEventZone : MonoBehaviour
    {
        private static readonly Color IdleGizmoColor = new(0.2f, 0.9f, 1f, 1f);
        private static readonly Color ActiveGizmoColor = new(1f, 0.75f, 0f, 1f);
        private static readonly Color InvalidGizmoColor = new(1f, 0.2f, 0.2f, 1f);

        [SerializeField] private BleedingEventController controller;

        private readonly HashSet<Collider> _playerColliders = new();

        public BleedingEventController Controller => controller;

        private void OnDrawGizmos()
        {
            Collider zoneCollider = GetComponent<Collider>();
            if (zoneCollider == null)
            {
                return;
            }

            Color previousColor = Gizmos.color;
            Matrix4x4 previousMatrix = Gizmos.matrix;
            bool isActive = Application.isPlaying && _playerColliders.Count > 0;
            Gizmos.color = controller == null
                ? InvalidGizmoColor
                : isActive ? ActiveGizmoColor : IdleGizmoColor;

            if (zoneCollider is BoxCollider boxCollider)
            {
                Gizmos.matrix = transform.localToWorldMatrix;
                Gizmos.DrawWireCube(boxCollider.center, boxCollider.size);
            }
            else
            {
                Gizmos.matrix = Matrix4x4.identity;
                Gizmos.DrawWireCube(zoneCollider.bounds.center, zoneCollider.bounds.size);
            }

            Gizmos.color = previousColor;
            Gizmos.matrix = previousMatrix;
        }

        private void Awake()
        {
            if (controller == null)
            {
                controller = GetComponentInParent<BleedingEventController>();
            }

            if (controller == null)
            {
                Debug.LogError($"[{nameof(BleedingEventZone)}] '{name}' requires a parent BleedingEventController.", this);
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            PlayerController player = other.GetComponentInParent<PlayerController>();
            if (player == null || !_playerColliders.Add(other))
            {
                return;
            }

            if (_playerColliders.Count == 1)
            {
                controller?.Enter(player);
            }
        }

        private void OnTriggerExit(Collider other)
        {
            PlayerController player = other.GetComponentInParent<PlayerController>();
            if (player == null || !_playerColliders.Remove(other))
            {
                return;
            }

            if (_playerColliders.Count == 0)
            {
                controller?.Exit();
            }
        }

        private void OnDisable()
        {
            if (_playerColliders.Count > 0)
            {
                controller?.Exit();
            }

            _playerColliders.Clear();
        }
    }
}
