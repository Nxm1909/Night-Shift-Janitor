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
        [SerializeField, Min(.5f)] private float standingDistance = 1f;
        private PlayerInteraction _interaction;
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
            Vector3 surface = interactionSurface != null ? interactionSurface.bounds.ClosestPoint(view.position) : RepairPoint;
            float startReach = Mathf.Max(2.6f, standingDistance + 0.6f);
            if (Vector3.Distance(view.position, surface) > startReach || !CanContinue(view.position, view.forward) || !HasClearAccess(view.position)) return;
            AlignPlayer();
            if (RepairProgressSeconds <= 0f) NightShiftJanitor.Audio.GameSfx.PlayAt(NightShiftJanitor.Audio.SfxId.BreakerPanelOpen, RepairPoint);
            IsRepairing = true;
            _interaction = interactor.GetComponent<PlayerInteraction>();
            _interaction?.SetAutomaticWorkProgress(this, NormalizedProgress);
            outage.OnRepairStarted();
        }

        private void AlignPlayer()
        {
            var player = outage.Player;
            var body = player.GetComponent<CharacterController>();
            Vector3 fromPanel = Vector3.ProjectOnPlane(player.transform.position - RepairPoint, Vector3.up);
            // The cabinet's narrow horizontal axis points out of the wall. Keep the player
            // on the accessible side and let the controller stop at solid geometry.
            Vector3 normal = interactionSurface != null && interactionSurface.bounds.size.x < interactionSurface.bounds.size.z
                ? Vector3.right * (fromPanel.x < 0f ? -1f : 1f)
                : Vector3.forward * (fromPanel.z < 0f ? -1f : 1f);
            float extent = interactionSurface == null ? 0f : Mathf.Abs(Vector3.Dot(interactionSurface.bounds.extents, normal));
            Vector3 target = RepairPoint + normal * (standingDistance + extent);
            body.Move(Vector3.ProjectOnPlane(target - player.transform.position, Vector3.up));
            player.GetComponent<PlayerMovement>().RestoreVelocity(Vector3.zero);
            var look = player.GetComponent<PlayerLook>();
            look.CancelFocus();
            Vector3 direction = RepairPoint - outage.PlayerCamera.transform.position;
            player.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(direction, Vector3.up));
            look.RestoreCameraPitch(-Mathf.Asin(Mathf.Clamp(direction.normalized.y, -1f, 1f)) * Mathf.Rad2Deg);
        }

        private bool HasClearAccess(Vector3 eye)
        {
            Vector3 target = interactionSurface != null ? interactionSurface.bounds.ClosestPoint(eye) : RepairPoint;
            foreach (var hit in Physics.RaycastAll(eye, (target - eye).normalized,
                         Mathf.Max(0f, Vector3.Distance(eye, target) - .03f), Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.IsChildOf(transform) || outage != null && hit.transform.IsChildOf(outage.Player.transform)) continue;
                return false;
            }
            return true;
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
            if (!HasClearAccess(eye)) { PauseRepair(); return; }
            RepairProgressSeconds = Mathf.Min(repairSeconds, RepairProgressSeconds + Mathf.Max(0f, deltaTime));
            _interaction?.SetAutomaticWorkProgress(this, NormalizedProgress);
            if (RepairProgressSeconds >= repairSeconds)
            {
                PauseRepair();
                outage?.CompleteRepair();
            }
        }

        public void PauseRepair() { IsRepairing = false; _interaction?.ClearAutomaticWorkProgress(this); }
        public void ResetRepair() { PauseRepair(); RepairProgressSeconds = 0f; }
        private void OnDisable() => PauseRepair();
    }
}
