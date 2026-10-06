using UnityEngine;
using NightShiftJanitor.Gameplay;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Owns the single persistent floor stain used by the bleeding event.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class BleedingFloorStain : MonoBehaviour
    {
        [SerializeField] private SpriteRenderer stainRenderer;
        [SerializeField] private Collider interactionCollider;

        private bool _cleanedThisActivation;
        private bool _missionActivationEnabled;
        private bool _objectiveActivated;

        public bool IsVisible => stainRenderer != null && stainRenderer.enabled;
        public bool IsCleanedThisActivation => _cleanedThisActivation;

        private void Awake()
        {
            ResolveRenderer();
            ResolveCollider();
            ClearStain();
        }

        public void ShowAt(Vector3 position, Quaternion rotation)
        {
            ResolveRenderer();
            ResolveCollider();
            if (_cleanedThisActivation) return;
            if (stainRenderer == null)
            {
                Debug.LogError($"[{nameof(BleedingFloorStain)}] '{name}' requires a SpriteRenderer.", this);
                return;
            }

            transform.SetPositionAndRotation(position, rotation);
            stainRenderer.enabled = true;
            if (interactionCollider != null) interactionCollider.enabled = true;
            if (_missionActivationEnabled && !_objectiveActivated)
            {
                _objectiveActivated = true;
                MissionEvents.ActivateObjective(ObjectiveId.CleanBlood);
            }
        }

        public void BeginActivation(bool activateMissionObjective)
        {
            _cleanedThisActivation = false;
            _missionActivationEnabled = activateMissionObjective;
            _objectiveActivated = false;
            ClearStain();
        }

        public void CleanByPlayer()
        {
            _cleanedThisActivation = true;
            ClearStain();
        }

        /// <summary>
        /// Future cleaning-tool hook. Hides the stain without destroying the scene object.
        /// </summary>
        public void ClearStain()
        {
            ResolveRenderer();
            if (stainRenderer != null)
            {
                stainRenderer.enabled = false;
            }

            ResolveCollider();
            if (interactionCollider != null) interactionCollider.enabled = false;
        }

        private void ResolveRenderer()
        {
            if (stainRenderer == null)
            {
                stainRenderer = GetComponent<SpriteRenderer>();
            }
        }

        private void ResolveCollider()
        {
            if (interactionCollider == null) interactionCollider = GetComponent<Collider>();
        }
    }
}
