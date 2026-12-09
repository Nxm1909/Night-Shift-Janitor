using System.Collections.Generic;
using NightShiftJanitor.Core;
using UnityEngine;
using NightShiftJanitor.Save;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;

namespace NightShiftJanitor.Gameplay.TimeShift
{
    /// <summary>
    /// Tracks transportable objects inside an elevator cabin and moves them to a paired elevator
    /// when TryTravel is called by an elevator button.
    /// </summary>
    [AddComponentMenu("Night Shift Janitor/Elevator/Elevator Teleporter")]
    [RequireComponent(typeof(Collider))]
    public sealed class ElevatorTeleporter : MonoBehaviour
    {
        public event System.Action Travelled;
        internal event System.Action PlayerArrived;
        [Header("Destination")]
        [Tooltip("The ElevatorTeleporter inside the receiving elevator. Link A to B and B to A.")]
        [SerializeField] private ElevatorTeleporter destinationElevator;
        [SerializeField] private ElevatorServiceState serviceState;

        [Tooltip("Matching reference point on both cabin floors. Passenger offsets are measured in world units.")]
        [SerializeField] private Transform cabinAnchor;
        [SerializeField] private bool fitArrivalToCabin;

        [Header("Doors")]
        [Tooltip("Door controller of THIS elevator. Auto-found on this object or its parents if left empty.")]
        [SerializeField] private ElevatorDoorController doorController;

        [Header("Passengers")]
        [Tooltip("The player is detected by this tag, including when one of their child colliders enters the cabin.")]
        [SerializeField] private string playerTag = "Player";

        [Tooltip("Also transports objects that have a Rigidbody, such as a cart. Add ElevatorPassenger to explicitly mark a custom root.")]
        [SerializeField] private bool includeRigidbodies = true;

        [Header("Travel")]
        [Tooltip("Briefly blocks both elevator buttons after travelling to prevent accidental double input.")]
        [SerializeField, Min(0.05f)] private float travelCooldown = 0.5f;
        [SerializeField] private SmillyChaseEncounter chaseGate;
        [SerializeField] private PushableCart nightEscapeCart;

        private readonly Dictionary<Transform, HashSet<Collider>> occupantColliders =
            new Dictionary<Transform, HashSet<Collider>>();
        private readonly Dictionary<Collider, Transform> colliderRoots =
            new Dictionary<Collider, Transform>();

        private float blockedUntil;

        /// <summary>The paired elevator at the other end of this trip.</summary>
        public ElevatorTeleporter DestinationElevator => destinationElevator;
        public ElevatorServiceState ServiceState => serviceState;
        internal bool HasActorsInCabin
        {
            get
            {
                Physics.SyncTransforms();
                foreach(var shape in FindCabinOverlaps(GetComponent<Collider>(),QueryTriggerInteraction.Ignore))
                    if(shape&&shape.GetComponentInParent<CharacterController>())return true;
                return false;
            }
        }
        public Vector3 ExitDirection
        {
            get
            {
                Vector3 doorway=Vector3.zero;int count=0;
                if(DoorController)foreach(var renderer in DoorController.GetComponentsInChildren<Renderer>(true))
                {
                    string part=renderer.name.ToLowerInvariant();
                    if(!part.Contains("door")||(!part.Contains("left")&&!part.Contains("right")))continue;
                    doorway+=renderer.bounds.center;
                    count++;
                }
                var cabin=GetComponent<Collider>().bounds;
                // Arrival anchors may sit at the threshold. The cabin's volume,
                // rather than its anchor or a classroom through a wall, defines inside.
                Vector3 forward=count>0?Vector3.ProjectOnPlane(doorway/count-cabin.center,Vector3.up):Vector3.zero;
                if(forward.sqrMagnitude<.01f)forward=Vector3.ProjectOnPlane(CabinAnchor.forward,Vector3.up);
                return forward.sqrMagnitude>.01f?forward.normalized:Vector3.forward;
            }
        }

        /// <summary>Door controller of this elevator (assigned, or found on this object / parents).</summary>
        public ElevatorDoorController DoorController
        {
            get
            {
                if (doorController == null)
                    doorController = GetComponentInParent<ElevatorDoorController>();
                if (doorController == null)
                    doorController = GetComponentInChildren<ElevatorDoorController>();
                return doorController;
            }
        }

        public bool CanTravel => IsReadyToTravel && HasOccupants();

        internal bool IsReadyToTravel => isActiveAndEnabled && destinationElevator != null &&
            destinationElevator != this && destinationElevator.isActiveAndEnabled && Time.time >= blockedUntil &&
            (!serviceState||serviceState.IsAt(this));

        public int OccupantCount
        {
            get
            {
                RemoveInvalidOccupants();
                return occupantColliders.Count;
            }
        }

        public string PersistentId => PersistentWorldObject.EnsureIdentity(gameObject).StableId;

        public void CaptureSaveData(ElevatorTeleporterSaveData data)
        {
            if (data == null) return;
            data.stableId = PersistentId;
            data.cooldownRemainingSeconds = Mathf.Max(0f, blockedUntil - Time.time);
            data.hasCabinState=serviceState!=null;data.cabinAtThisStop=serviceState&&serviceState.IsAt(this);
            data.homeReturnRemainingSeconds=serviceState?serviceState.ReturnRemainingSeconds:0f;
        }

        public bool CanRestoreSaveData(ElevatorTeleporterSaveData data)
        {
            return data != null && data.stableId == PersistentId &&
                   !float.IsNaN(data.cooldownRemainingSeconds) && !float.IsInfinity(data.cooldownRemainingSeconds) &&
                   data.cooldownRemainingSeconds >= 0f && !float.IsNaN(data.homeReturnRemainingSeconds)&&
                   !float.IsInfinity(data.homeReturnRemainingSeconds)&&data.homeReturnRemainingSeconds>=0f;
        }

        public bool RestoreSaveData(ElevatorTeleporterSaveData data)
        {
            if (!CanRestoreSaveData(data)) return false;
            blockedUntil = Time.time + data.cooldownRemainingSeconds;
            if(serviceState&&data.hasCabinState)serviceState.RestoreLocation(data.cabinAtThisStop?this:destinationElevator,data.homeReturnRemainingSeconds);
            return true;
        }

        public void RefreshOccupantsAfterRestore() => RefreshOccupants();

        internal void RefreshOccupants()
        {
            occupantColliders.Clear();
            colliderRoots.Clear();
            Collider cabinCollider = GetComponent<Collider>();
            if (cabinCollider == null || !cabinCollider.enabled) return;
            foreach (Collider other in FindCabinOverlaps(cabinCollider, QueryTriggerInteraction.Collide))
                if (other != cabinCollider && other.enabled) RegisterCollider(other);
        }

        internal bool ContainsPassenger(Transform passenger) =>
            passenger != null && occupantColliders.ContainsKey(passenger);

        internal bool TryGetCabinBounds(out Bounds bounds)
        {
            var cabin = GetComponent<Collider>();
            bounds = cabin != null ? cabin.bounds : default;
            return cabin != null && cabin.enabled && cabin.gameObject.activeInHierarchy;
        }

        public bool IsInsideCabin(Vector3 point)
        {
            var cabin = GetComponent<Collider>();
            return cabin != null && cabin.enabled && cabin.gameObject.activeInHierarchy &&
                (cabin.ClosestPoint(point) - point).sqrMagnitude < 0.0001f;
        }

        internal bool TryAuthorizePlayerRide(Transform passenger)
        {
            var controller = passenger.GetComponent<CharacterController>();
            if (controller == null || !IsInsideCabin(controller.bounds.center))
            {
                if (chaseGate != null && chaseGate.HasBlackoutThisShift)
                    PlayerDialogueUI.ShowThought(GameLocalization.Pair("Mình phải vào hẳn trong thang máy.",
                        "I need to step fully inside the elevator."));
                return false;
            }
            var orientation=NightShiftJanitor.Core.SceneLookup.Find<NightShiftJanitor.Gameplay.CampusArrivalCutscene>();
            if(orientation&&!orientation.TryAuthorizeElevator(this,passenger))return false;
            if (chaseGate == null || !chaseGate.UsesNightHunter) return true;
            return chaseGate.TryAllowElevatorTravel();
        }

        internal static Collider[] FindCabinOverlaps(Collider cabinCollider, QueryTriggerInteraction triggers)
        {
            Bounds bounds = cabinCollider.bounds;
            Vector3 halfSize = bounds.extents;
            Quaternion orientation = Quaternion.identity;
            if (cabinCollider is BoxCollider box)
            {
                Vector3 scale = box.transform.lossyScale;
                halfSize = Vector3.Scale(box.size * 0.5f,
                    new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
                orientation = box.transform.rotation;
            }
            return Physics.OverlapBox(bounds.center, halfSize, orientation, ~0, triggers);
        }

        /// <summary>
        /// Called by ElevatorButtonInteract. Entering the trigger alone never starts a trip.
        /// </summary>
        public bool TryTravel() => TryTravel(null);

        internal bool TryRelocateUnattended()
        {
            RefreshOccupants();
            foreach(var passenger in occupantColliders.Keys)if(passenger&&passenger.GetComponent<PlayerController>())return false;
            return TryTravel(null,false,true);
        }

        internal bool TryTravel(Transform requestedPassenger,bool notifyStory=true,bool allowEmpty=false)
        {
            if (!isActiveAndEnabled) return false;
            if (destinationElevator == null || destinationElevator == this)
            {
                Debug.LogWarning("[ElevatorTeleporter] A different destination elevator must be assigned.", this);
                return false;
            }

            if (!IsReadyToTravel)
            {
                return false;
            }

            Physics.SyncTransforms();
            RefreshOccupants();
            if (requestedPassenger != null && !ContainsPassenger(requestedPassenger)) return false;

            List<Transform> passengers = BuildPassengerSnapshot();
            if (passengers.Count == 0&&!allowEmpty)
            {
                return false;
            }

            // Checked after the cheap validations so it has no side effects on a failed trip.
            Transform playerPassenger = passengers.Find(passenger => passenger != null &&
                passenger.GetComponent<PlayerController>() != null);
            if(notifyStory&&playerPassenger!=null&&!TryAuthorizePlayerRide(playerPassenger))return false;

            float cooldownEnd = Time.time + travelCooldown;
            blockedUntil = cooldownEnd;
            destinationElevator.BlockUntil(cooldownEnd);

            Transform sourceAnchor = CabinAnchor;
            Transform targetAnchor = destinationElevator.CabinAnchor;
            Quaternion cabinRotation = targetAnchor.rotation * Quaternion.Inverse(sourceAnchor.rotation);
            Vector3 adjustment = destinationElevator.GetArrivalAdjustment(passengers, sourceAnchor, cabinRotation);

            foreach (Transform passenger in passengers)
            {
                if (passenger == null)
                {
                    continue;
                }

                Vector3 sourcePosition=passenger.TryGetComponent<Rigidbody>(out var passengerBody)?passengerBody.position:passenger.position;
                Vector3 targetPosition = targetAnchor.position + cabinRotation * (sourcePosition - sourceAnchor.position) + adjustment;
                MovePassenger(passenger, targetPosition, cabinRotation);
            }

            Physics.SyncTransforms();
            occupantColliders.Clear();
            colliderRoots.Clear();
            if(serviceState)serviceState.RecordArrival(destinationElevator);
            if (notifyStory && chaseGate != null && playerPassenger != null)
                chaseGate.NotifyEscaped();
            if (notifyStory && playerPassenger != null)
                destinationElevator.PlayerArrived?.Invoke();
            if(notifyStory)Travelled?.Invoke();
            return true;
        }

        private Transform CabinAnchor => cabinAnchor != null ? cabinAnchor : transform;

        private Vector3 GetArrivalAdjustment(List<Transform> passengers, Transform sourceAnchor, Quaternion rotation)
        {
            bool hasNpc = passengers.Exists(p => p && p.GetComponent<ElevatorPassenger>() && p.GetComponent<CharacterController>());
            if ((!fitArrivalToCabin && !hasNpc) || !TryGetCabinBounds(out Bounds cabin)) return Vector3.zero;
            var cart = passengers.Find(passenger => passenger != null && passenger.TryGetComponent<PushableCart>(out _));
            if (cart == null)
            {
                Bounds group = default; bool hasBody = false;
                foreach (var passenger in passengers)
                {
                    if (!passenger) continue;
                    if (passenger.TryGetComponent<CharacterController>(out var character)) Include(character.bounds);
                    else foreach (var shape in passenger.GetComponentsInChildren<Collider>())
                        if(shape.enabled&&!shape.isTrigger)Include(shape.bounds);
                }
                return hasBody ? new Vector3(FitOffset(cabin.min.x,cabin.max.x,group.min.x,group.max.x),0f,
                    FitOffset(cabin.min.z,cabin.max.z,group.min.z,group.max.z)) : Vector3.zero;

                void Include(Bounds bounds)
                {
                    var projected=ProjectArrivalBounds(bounds,sourceAnchor.position,rotation);
                    if(hasBody)group.Encapsulate(projected);else group=projected;
                    hasBody=true;
                }
            }

            var body = cart.GetComponent<Rigidbody>();
            Bounds footprint = default;
            bool found = false;
            foreach (var collider in cart.GetComponentsInChildren<Collider>())
            {
                if (!collider.enabled || collider.isTrigger || collider.attachedRigidbody != body) continue;
                var projected = ProjectArrivalBounds(collider.bounds, sourceAnchor.position, rotation);
                if (!found) footprint = projected;
                else footprint.Encapsulate(projected);
                found = true;
            }
            if (!found) return Vector3.zero;

            // Keep everyone together when shifting the cart away from a cabin wall.
            const float totalMargin = 0.16f;
            Bounds party = footprint;
            foreach (var passenger in passengers)
            {
                if (passenger != null && passenger.TryGetComponent<CharacterController>(out var controller))
                    party.Encapsulate(ProjectArrivalBounds(controller.bounds, sourceAnchor.position, rotation));
            }
            if (party.size.x <= cabin.size.x - totalMargin && party.size.z <= cabin.size.z - totalMargin)
                footprint = party;
            return new Vector3(FitOffset(cabin.min.x, cabin.max.x, footprint.min.x, footprint.max.x), 0f,
                FitOffset(cabin.min.z, cabin.max.z, footprint.min.z, footprint.max.z));
        }

        private Bounds ProjectArrivalBounds(Bounds bounds, Vector3 sourcePosition, Quaternion rotation)
        {
            Vector3 center = CabinAnchor.position + rotation * (bounds.center - sourcePosition);
            Vector3 extent = bounds.extents;
            Vector3 worldExtent = Abs(rotation * (Vector3.right * extent.x)) +
                Abs(rotation * (Vector3.up * extent.y)) + Abs(rotation * (Vector3.forward * extent.z));
            return new Bounds(center, worldExtent * 2f);
        }

        private static Vector3 Abs(Vector3 vector) =>
            new Vector3(Mathf.Abs(vector.x), Mathf.Abs(vector.y), Mathf.Abs(vector.z));

        private static float FitOffset(float cabinMin, float cabinMax, float passengerMin, float passengerMax)
        {
            const float margin = 0.08f;
            float minimum = cabinMin + margin - passengerMin;
            float maximum = cabinMax - margin - passengerMax;
            return minimum <= maximum ? Mathf.Clamp(0f, minimum, maximum) : (minimum + maximum) * 0.5f;
        }

        private void OnTriggerEnter(Collider other)
        {
            RegisterCollider(other);
        }

        private void OnTriggerStay(Collider other)
        {
            RegisterCollider(other);
        }

        private void OnTriggerExit(Collider other)
        {
            if (other == null)
            {
                return;
            }

            if (colliderRoots.TryGetValue(other, out Transform registeredRoot))
            {
                RemoveColliderRegistration(other, registeredRoot);
            }
        }

        private void RegisterCollider(Collider other)
        {
            Transform root = ResolveTransportRoot(other);
            if (root == null)
            {
                return;
            }

            if (colliderRoots.TryGetValue(other, out Transform previousRoot) && previousRoot != root)
            {
                RemoveColliderRegistration(other, previousRoot);
            }

            if (!occupantColliders.TryGetValue(root, out HashSet<Collider> colliders))
            {
                colliders = new HashSet<Collider>();
                occupantColliders.Add(root, colliders);
            }

            colliders.Add(other);
            colliderRoots[other] = root;
        }

        private void RemoveColliderRegistration(Collider collider, Transform root)
        {
            colliderRoots.Remove(collider);
            if (root == null || !occupantColliders.TryGetValue(root, out HashSet<Collider> colliders))
            {
                return;
            }

            colliders.Remove(collider);
            colliders.RemoveWhere(item => item == null);
            if (colliders.Count == 0)
            {
                occupantColliders.Remove(root);
            }
        }

        private Transform ResolveTransportRoot(Collider other)
        {
            if (other == null)
            {
                return null;
            }

            Transform playerRoot = FindHighestTaggedAncestor(other.transform, playerTag);
            if (playerRoot != null)
            {
                return playerRoot;
            }

            ElevatorPassenger passenger = other.GetComponentInParent<ElevatorPassenger>();
            if (passenger != null)
            {
                return passenger.TransportRoot;
            }

            if (includeRigidbodies && other.attachedRigidbody != null)
            {
                return other.attachedRigidbody.transform;
            }

            return null;
        }

        private static Transform FindHighestTaggedAncestor(Transform start, string tagName)
        {
            if (string.IsNullOrWhiteSpace(tagName))
            {
                return null;
            }

            Transform current = start;
            Transform result = null;
            while (current != null)
            {
                if (current.CompareTag(tagName))
                {
                    result = current;
                }

                current = current.parent;
            }

            return result;
        }

        private List<Transform> BuildPassengerSnapshot()
        {
            RemoveInvalidOccupants();
            List<Transform> detected = new List<Transform>(occupantColliders.Keys);
            List<Transform> snapshot = new List<Transform>(detected.Count);

            // A cart temporarily parented to the player must not receive the cabin offset twice.
            foreach (Transform candidate in detected)
            {
                bool isNestedPassenger = false;
                foreach (Transform possibleParent in detected)
                {
                    if (candidate != possibleParent && candidate.IsChildOf(possibleParent))
                    {
                        isNestedPassenger = true;
                        break;
                    }
                }

                if (!isNestedPassenger)
                {
                    snapshot.Add(candidate);
                }
            }

            return snapshot;
        }

        private static void MovePassenger(Transform passenger, Vector3 position, Quaternion cabinRotation)
        {
            CharacterController controller = passenger.GetComponent<CharacterController>();
            bool controllerWasEnabled = controller != null && controller.enabled;
            PlayerMovement motor = passenger.GetComponent<PlayerMovement>();
            Vector3 motorVelocity = motor != null ? motor.CurrentVelocity : Vector3.zero;
            if (controllerWasEnabled)
            {
                controller.enabled = false;
            }

            Rigidbody body = passenger.GetComponent<Rigidbody>();
            Quaternion rotation = cabinRotation * (body ? body.rotation : passenger.rotation);
            passenger.SetPositionAndRotation(position, rotation);

            if (body != null)
            {
                body.position = position;
                body.rotation = rotation;
                if (!body.isKinematic)
                {
                    body.linearVelocity = cabinRotation * body.linearVelocity;
                    body.angularVelocity = cabinRotation * body.angularVelocity;
                }
            }

            if (controllerWasEnabled)
            {
                controller.enabled = true;
            }
            if (motor != null) motor.RestoreVelocity(cabinRotation * motorVelocity);
            LightingModeController.NotifyTeleported(passenger);
        }

        private bool HasOccupants()
        {
            RemoveInvalidOccupants();
            return occupantColliders.Count > 0;
        }

        private void RemoveInvalidOccupants()
        {
            List<Transform> invalidRoots = null;
            foreach (KeyValuePair<Transform, HashSet<Collider>> entry in occupantColliders)
            {
                entry.Value.RemoveWhere(collider => collider == null);
                if (entry.Key == null || entry.Value.Count == 0)
                {
                    invalidRoots ??= new List<Transform>();
                    invalidRoots.Add(entry.Key);
                }
            }

            if (invalidRoots != null)
            {
                foreach (Transform root in invalidRoots)
                {
                    occupantColliders.Remove(root);
                }
            }

            List<Collider> invalidColliders = null;
            foreach (KeyValuePair<Collider, Transform> entry in colliderRoots)
            {
                if (entry.Key == null || entry.Value == null || !occupantColliders.ContainsKey(entry.Value))
                {
                    invalidColliders ??= new List<Collider>();
                    invalidColliders.Add(entry.Key);
                }
            }

            if (invalidColliders == null)
            {
                return;
            }

            foreach (Collider invalidCollider in invalidColliders)
            {
                colliderRoots.Remove(invalidCollider);
            }
        }

        private void BlockUntil(float time)
        {
            blockedUntil = Mathf.Max(blockedUntil, time);
        }

        private void OnDisable()
        {
            occupantColliders.Clear();
            colliderRoots.Clear();
        }

        private void OnValidate()
        {
            if (TryGetComponent(out Collider trigger) && !trigger.isTrigger)
            {
                Debug.LogWarning("[ElevatorTeleporter] Collider should have Is Trigger enabled.", this);
            }

            if (destinationElevator == this)
            {
                Debug.LogWarning("[ElevatorTeleporter] Destination cannot be this same component.", this);
            }

            if (doorController == null)
                doorController = GetComponentInParent<ElevatorDoorController>();

            travelCooldown = Mathf.Max(0.05f, travelCooldown);
        }
    }
}
