using UnityEngine;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Save;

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

        public void CaptureSaveData(BleedingStainSaveData data)
        {
            if (data == null) return;
            data.stableId = PersistentWorldObject.EnsureIdentity(gameObject).StableId;
            data.position = transform.position;
            data.rotation = transform.rotation;
            data.visible = IsVisible;
            data.cleanedThisActivation = _cleanedThisActivation;
            data.missionActivationEnabled = _missionActivationEnabled;
            data.objectiveActivated = _objectiveActivated;
        }

        public bool CanRestoreSaveData(BleedingStainSaveData data)
        {
            return data != null && data.stableId == PersistentWorldObject.EnsureIdentity(gameObject).StableId &&
                   IsFinite(data.position) && IsFinite(data.rotation) &&
                   (!data.cleanedThisActivation || !data.visible) && (!data.objectiveActivated || data.missionActivationEnabled);
        }

        public bool RestoreSaveData(BleedingStainSaveData data)
        {
            if (!CanRestoreSaveData(data)) return false;
            ResolveRenderer();
            ResolveCollider();
            transform.SetPositionAndRotation(data.position, data.rotation);
            _cleanedThisActivation = data.cleanedThisActivation;
            _missionActivationEnabled = data.missionActivationEnabled;
            _objectiveActivated = data.objectiveActivated;
            if (stainRenderer != null) stainRenderer.enabled = data.visible;
            if (interactionCollider != null) interactionCollider.enabled = data.visible && !_cleanedThisActivation;
            return true;
        }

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

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool IsFinite(Vector3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        private static bool IsFinite(Quaternion value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);
    }
}
