using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Localization;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    [DisallowMultipleComponent]
    public sealed class ElectricalCabinetRepair : MonoBehaviour, IInteractable
    {
        [SerializeField] private SnatcherPowerOutage outage;
        [SerializeField] private Collider interactionSurface;
        [SerializeField, Min(0.1f)] private float repairSeconds = 20f;
        [SerializeField, Min(0.1f)] private float maximumRepairDistance = 4f;
        [SerializeField, Range(1f, 89f)] private float maximumYaw = 60f;
        public bool IsRepairing { get; private set; }
        public float RepairProgressSeconds { get; private set; }
        public float RepairDuration => repairSeconds;
        public float NormalizedProgress => Mathf.Clamp01(RepairProgressSeconds / repairSeconds);
        public Vector3 RepairPoint => interactionSurface != null ? interactionSurface.bounds.center : transform.position;
        public float HoldDuration => 0f;
        public string InteractionPrompt => outage == null || !outage.CanRepair ? null : IsRepairing
            ? GameLocalization.Pair("[E] Tạm dừng sửa tủ điện tổng", "[E] Pause electrical panel repair")
            : GameLocalization.Pair("[E] Sửa tủ điện tổng", "[E] Repair the main electrical panel");

        public void Interact(GameObject interactor)
        {
            if (outage == null || !outage.CanRepair || interactor != outage.Player.gameObject) return;
            if (IsRepairing) { PauseRepair(); return; }
            var view = outage.PlayerCamera.transform;
            // Starting still uses the ordinary interaction reach; 4 m is the continuation leash.
            if (Vector3.Distance(view.position, RepairPoint) > 2f || !CanContinue(view.position, view.forward)) return;
            IsRepairing = true;
            outage.OnRepairStarted();
        }

        public bool CanContinue(Vector3 eye, Vector3 forward)
        {
            Vector3 delta = RepairPoint - eye;
            if (delta.sqrMagnitude > maximumRepairDistance * maximumRepairDistance) return false;
            Vector3 flatTarget = Vector3.ProjectOnPlane(delta, Vector3.up);
            Vector3 flatForward = Vector3.ProjectOnPlane(forward, Vector3.up);
            return flatTarget.sqrMagnitude < 0.0001f || flatForward.sqrMagnitude > 0.0001f &&
                Vector3.Angle(flatForward, flatTarget) <= maximumYaw;
        }

        public void TickRepair(float deltaTime, Vector3 eye, Vector3 forward)
        {
            if (!IsRepairing) return;
            if (!CanContinue(eye, forward)) { PauseRepair(); return; }
            // No work through walls, even while still inside the distance/yaw limits.
            foreach (var hit in Physics.RaycastAll(eye, (RepairPoint - eye).normalized,
                         Mathf.Max(0f, Vector3.Distance(eye, RepairPoint) - 0.06f),
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.IsChildOf(transform) || outage != null && hit.transform.IsChildOf(outage.Player.transform)) continue;
                PauseRepair(); return;
            }
            RepairProgressSeconds = Mathf.Min(repairSeconds, RepairProgressSeconds + Mathf.Max(0f, deltaTime));
            if (RepairProgressSeconds >= repairSeconds)
            {
                IsRepairing = false;
                outage?.CompleteRepair();
            }
        }

        public void PauseRepair() => IsRepairing = false;
        public void ResetRepair() { IsRepairing = false; RepairProgressSeconds = 0f; }
        private void OnDisable() => PauseRepair();
    }
}
