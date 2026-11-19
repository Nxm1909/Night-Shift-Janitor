using System;
using System.Collections;
using NightShiftJanitor.Core.Interfaces;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    // X10 imports each door leaf, pane and crossbar as separate sibling meshes.
    public sealed class ClassroomHidingDoor : MonoBehaviour, IInteractable
    {
        private SmillyChaseEncounter _hunt;
        [SerializeField] private Transform _hinge;
        private Quaternion _closed;
        private Quaternion _open;
        private MeshRenderer _blackoutOutline;
        [SerializeField] private MeshFilter _leafMesh;
        [SerializeField] private Vector3 inward;
        [SerializeField] private float transitOffset;
        [SerializeField] private float transitDepth;
        private int _openingVersion;
        internal bool IsOpen { get; private set; }
        internal bool IsOpening { get; private set; }
        internal MeshFilter[] GuidanceMeshes => new[] { _leafMesh, _otherLeaf._leafMesh };

        internal IEnumerator OpenBoth() => SwingBoth(true, 0.65f);

        internal Vector3 ThresholdCenter => (Center + _otherLeaf.Center) * 0.5f;
        internal Vector3 TransitCenter => ThresholdCenter + Vector3.Cross(Vector3.up, Inward) * transitOffset;

        internal Vector3 TransitPoint(bool inside, float playerRadius)
        {
            float clearance = Mathf.Max(0.8f, playerRadius + 0.4f);
            float depth = inside ? clearance : -Mathf.Max(clearance, OutsideTransitClearance(playerRadius));
            return TransitCenter + Inward * depth;
        }

        internal float OutsideTransitClearance(float playerRadius)
        {
            if (transitDepth > 0f) return transitDepth;
            // At the middle of the double doorway the player only needs to clear
            // the arc of the free edges, rather than the full width of a leaf.
            float width = Mathf.Max(LeafWidth, _otherLeaf.LeafWidth);
            float safety = playerRadius + 0.12f;
            return Mathf.Max(0.8f, Mathf.Sqrt(safety * (2f * width + safety)));
        }

        /// <param name="shovePlayer">Player-driven swing: the leaves push the player back instead of sweeping through them.</param>
        internal IEnumerator SwingBoth(bool open, float duration, bool shovePlayer = false)
        {
            IsOpening = true;
            int version = ++_openingVersion;
            Quaternion first = _hinge.rotation;
            Quaternion second = _otherLeaf._hinge.rotation;
            Quaternion firstEnd = open ? _open : _closed;
            Quaternion secondEnd = open ? _otherLeaf._open : _otherLeaf._closed;
            for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
            {
                if (version != _openingVersion) yield break;
                float progress = Mathf.SmoothStep(0f, 1f, elapsed / duration);
                if (!TryPoseLeaves(Quaternion.Slerp(first, firstEnd, progress), Quaternion.Slerp(second, secondEnd, progress), shovePlayer))
                {
                    // Something that cannot give way (a cart or the player against a wall): the door stays ajar.
                    IsOpen = true;
                    IsOpening = false;
                    yield break;
                }
                yield return null;
            }
            if (version != _openingVersion) yield break;
            if (TryPoseLeaves(firstEnd, secondEnd, shovePlayer)) SetBothOpen(open);
            else
            {
                IsOpen = true;
                IsOpening = false;
            }
        }

        private static readonly Collider[] s_nearby = new Collider[32];
        private Collider[] _solidParts;

        private Collider[] SolidParts
        {
            get
            {
                if (_solidParts != null) return _solidParts;
                var parts = new System.Collections.Generic.List<Collider>();
                foreach (var part in _hinge.GetComponentsInChildren<Collider>(true))
                    if (!part.isTrigger) parts.Add(part);
                return _solidParts = parts.ToArray();
            }
        }

        /// <summary>
        /// Moves both leaves to the given rotations. A cart in the sweep is shoved the way the leaf pushes it;
        /// the player too when <paramref name="shovePlayer"/>. If either cannot give way, the leaves stay put.
        /// </summary>
        private bool TryPoseLeaves(Quaternion first, Quaternion second, bool shovePlayer)
        {
            Quaternion oldFirst = _hinge.rotation;
            Quaternion oldSecond = _otherLeaf._hinge.rotation;
            _hinge.rotation = first;
            _otherLeaf._hinge.rotation = second;
            Physics.SyncTransforms();
            if (ClearSweep(shovePlayer) && _otherLeaf.ClearSweep(shovePlayer)) return true;
            _hinge.rotation = oldFirst;
            _otherLeaf._hinge.rotation = oldSecond;
            Physics.SyncTransforms();
            return false;
        }

        private bool ClearSweep(bool shovePlayer)
        {
            foreach (var part in SolidParts)
            {
                if (part == null || !part.enabled) continue;
                Bounds bounds = part.bounds;
                int count = Physics.OverlapBoxNonAlloc(bounds.center, bounds.extents + Vector3.one * 0.02f, s_nearby,
                    Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    Collider other = s_nearby[i];
                    if (other == null || other.transform.IsChildOf(_hinge)) continue;
                    bool isPlayer = other is CharacterController;
                    PushableCart cart = isPlayer ? null : other.GetComponentInParent<PushableCart>();
                    if (cart == null && !(isPlayer && shovePlayer)) continue;
                    if (!Physics.ComputePenetration(other, other.transform.position, other.transform.rotation,
                            part, part.transform.position, part.transform.rotation, out Vector3 away, out float depth) ||
                        depth <= 0.002f)
                        continue;
                    // A door leaf is vertical: push across the floor, never up or down.
                    away.y = 0f;
                    float flat = away.magnitude;
                    if (flat < 0.2f) return false;
                    Vector3 shove = away / flat * ((depth + 0.03f) / flat);
                    if (isPlayer)
                    {
                        // The player steps back from a door swinging into them; pinned against a wall, the door stops.
                        ((CharacterController)other).Move(shove);
                        Physics.SyncTransforms();
                        if (Physics.ComputePenetration(other, other.transform.position, other.transform.rotation,
                                part, part.transform.position, part.transform.rotation, out _, out float left) && left > 0.01f)
                            return false;
                        continue;
                    }
                    if (!cart.TryShove(shove, _hinge)) return false;
                }
            }
            return true;
        }

        internal void SetBothOpen(bool open)
        {
            _openingVersion++;
            _hinge.rotation = open ? _open : _closed;
            _otherLeaf._hinge.rotation = open ? _otherLeaf._open : _otherLeaf._closed;
            IsOpen = open;
            IsOpening = false;
            Physics.SyncTransforms();
        }
        [SerializeField] private Bounds _roomRoofBounds;
        internal Bounds Shelter => _roomRoofBounds;

        public Vector3 Center { get; private set; }
        public Vector3 Inward { get; private set; }
        public Vector3 TowardFreeEdge { get; private set; }
        public float LeafWidth { get; private set; }

        /// <summary>Free floor straight in from the doorway, measured once the map is ready (desks, chairs...).</summary>
        public float InsideClearance { get; internal set; } = float.PositiveInfinity;
        public const float MinimumHidingClearance = 1.2f;
        /// <summary>Furniture right behind the door: it cannot be opened far enough to slip in.</summary>
        public bool IsBlockedInside => InsideClearance < MinimumHidingClearance;
        internal bool IsPrimaryLeaf => _primaryLeaf == null;
        [SerializeField] private ClassroomHidingDoor _primaryLeaf;
        [SerializeField] private ClassroomHidingDoor _otherLeaf;

        internal void BindAuthoredDoor(SmillyChaseEncounter hunt, Material outline)
        {
            _hunt = hunt;
            var bounds = _leafMesh.GetComponent<MeshRenderer>().bounds;
            Center = bounds.center;
            Inward = inward;
            LeafWidth = Mathf.Max(bounds.size.x, bounds.size.z);
            Vector3 edge = bounds.center - _hinge.position;
            edge.y = 0f;
            TowardFreeEdge = Vector3.ProjectOnPlane(edge, inward).normalized;
            _closed = _hinge.rotation;
            float swing = Mathf.Sign(Vector3.Dot(Vector3.Cross(Vector3.up, TowardFreeEdge), -Inward));
            _open = Quaternion.AngleAxis(90f * swing, Vector3.up) * _closed;
            if (outline != null)
                _blackoutOutline = GuidanceTarget.CreateOutlineRenderer(_leafMesh, outline, "Blackout Door Outline");
            SetBlackoutOutline(false);
        }

        // The player faces out of the classroom when peeking.
        internal ClassroomHidingDoor GetPeekLeaf(bool leftFromInside) => leftFromInside && _otherLeaf != null
            ? _otherLeaf : this;

        internal Vector3 PeekPosition => Center + TowardFreeEdge * (LeafWidth * 0.35f) - Inward * 0.35f;
        public bool IsInside(Vector3 point) => Vector3.Dot(point - Center, Inward) > 0.25f;
        internal bool BelongsToRoomAt(Vector3 point)
        {
            point.y = _roomRoofBounds.center.y;
            return _roomRoofBounds.Contains(point);
        }
        public float HoldDuration => 0f;
        public string InteractionPrompt => _hunt != null ? _hunt.ClassroomDoorPrompt(_primaryLeaf ?? this) : string.Empty;

        public void Interact(GameObject interactor) => _hunt?.TryUseClassroomDoor(_primaryLeaf ?? this, interactor);

        public void SetBlackoutOutline(bool visible)
        {
            if (_blackoutOutline != null) _blackoutOutline.enabled = visible;
            if (_otherLeaf != null) _otherLeaf.SetBlackoutOutline(visible);
        }

        public static void Install(SmillyChaseEncounter hunt, MeshRenderer roof, float verticalScale, Material outlineMaterial)
        {
            var room = roof.transform.parent;
            if (room == null || !room.name.StartsWith("Classroom", StringComparison.OrdinalIgnoreCase)) return;
            var parts = room.GetComponentsInChildren<MeshRenderer>();
            foreach (var leaf in parts)
            {
                if (!leaf.transform.IsChildOf(room) || !IsLeaf(leaf, verticalScale)) continue;
                Bounds bounds = leaf.bounds;
                bool alongX = bounds.size.x > bounds.size.z;
                Vector3 normal = alongX ? Vector3.forward : Vector3.right;
                float width = alongX ? bounds.size.x : bounds.size.z;
                Vector3 inside = Vector3.Dot(roof.bounds.center - bounds.center, normal) > 0f ? normal : -normal;

                Vector3 corridorRight = Vector3.Cross(Vector3.up, inside);
                MeshRenderer rightLeaf = null;
                foreach (var other in parts)
                {
                    if (other == leaf || !other.transform.IsChildOf(room) || !IsLeaf(other, verticalScale)) continue;
                    Vector3 offset = other.bounds.center - bounds.center;
                    float separation = Vector3.Dot(offset, corridorRight);
                    if (Mathf.Abs(Vector3.Dot(offset, normal)) > width * 0.14f ||
                        Mathf.Abs(offset.y) > bounds.size.y * 0.1f ||
                        separation < width * 0.75f || separation > width * 1.25f) continue;
                    rightLeaf = other;
                    break;
                }
                if (rightLeaf == null) continue;

                var left = InstallLeaf(hunt, roof, leaf, parts, inside, -corridorRight, outlineMaterial);
                var right = InstallLeaf(hunt, roof, rightLeaf, parts, inside, corridorRight, outlineMaterial);
                left._otherLeaf = right;
                right._primaryLeaf = left;
            }
        }

        private static ClassroomHidingDoor InstallLeaf(SmillyChaseEncounter hunt, MeshRenderer roof, MeshRenderer leaf,
            MeshRenderer[] parts, Vector3 inside, Vector3 towardHinge, Material outlineMaterial)
        {
            Transform room = roof.transform.parent;
            Bounds bounds = leaf.bounds;
            float width = Mathf.Max(bounds.size.x, bounds.size.z);
            var root = new GameObject("Classroom Hiding Door");
            root.transform.SetParent(room, true);
            root.transform.position = bounds.center;
            var door = root.AddComponent<ClassroomHidingDoor>();
            door._hunt = hunt;
            door._roomRoofBounds = roof.bounds;
            door.Center = bounds.center;
            door.Inward = inside;
            door.TowardFreeEdge = -towardHinge;
            door.LeafWidth = width;
            door._leafMesh = leaf.GetComponent<MeshFilter>();

            var hinge = new GameObject("Hinge").transform;
            // Keep the rotating parts out of the non-uniformly scaled map hierarchy.
            hinge.SetParent(hunt.transform, true);
            hinge.position = bounds.center + towardHinge * (width * 0.5f);
            door._hinge = hinge;
            door._closed = hinge.rotation;
            float swing = Mathf.Sign(Vector3.Dot(Vector3.Cross(Vector3.up, -towardHinge), -inside));
            door._open = Quaternion.AngleAxis(90f * swing, Vector3.up) * door._closed;

            foreach (var part in parts)
            {
                if (part == null || !part.transform.IsChildOf(room)) continue;
                Vector3 offset = part.bounds.center - bounds.center;
                if (part != leaf && (!IsLeafDetail(part, bounds.size.y) ||
                    Mathf.Abs(Vector3.Dot(offset, towardHinge)) > width * 0.24f ||
                    Mathf.Abs(Vector3.Dot(offset, inside)) > width * 0.18f ||
                    Mathf.Abs(offset.y) > bounds.extents.y)) continue;
                part.transform.SetParent(hinge, true);
            }

            if (outlineMaterial != null && leaf.TryGetComponent(out MeshFilter mesh) && mesh.sharedMesh != null)
            {
                door._blackoutOutline = GuidanceTarget.CreateOutlineRenderer(mesh, outlineMaterial, "Blackout Door Outline");
                door.SetBlackoutOutline(false);
            }

            var interaction = new GameObject("Door Interaction") { layer = LayerMask.NameToLayer("Interactable") };
            interaction.transform.SetParent(root.transform, true);
            interaction.transform.position = bounds.center;
            var trigger = interaction.AddComponent<BoxCollider>();
            trigger.size = bounds.size + new Vector3(Mathf.Abs(inside.x), 0f, Mathf.Abs(inside.z)) * 0.22f;
            trigger.isTrigger = true;
            return door;
        }

        private static bool IsLeaf(MeshRenderer part, float verticalScale)
        {
            if (!part.name.StartsWith("Glass", StringComparison.OrdinalIgnoreCase)) return false;
            Vector3 size = part.bounds.size;
            float width = Mathf.Max(size.x, size.z);
            float thickness = Mathf.Min(size.x, size.z);
            return size.y > 2.75f * verticalScale && size.y > width * 1.65f &&
                thickness > width * 0.02f && thickness < width * 0.2f;
        }

        private static bool IsLeafDetail(MeshRenderer part, float height) =>
            (part.name.StartsWith("Glass", StringComparison.OrdinalIgnoreCase) && part.bounds.size.y > height * 0.9f) ||
            (part.bounds.size.y < height * 0.15f && Array.Exists(part.sharedMaterials,
                material => material != null && material.name == "Aluminum"));

        public IEnumerator Swing(bool opening, float duration)
        {
            Quaternion start = _hinge.rotation;
            Quaternion end = opening ? _open : _closed;
            for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
            {
                _hinge.rotation = Quaternion.Slerp(start, end, Mathf.SmoothStep(0f, 1f, elapsed / duration));
                yield return null;
            }
            _hinge.rotation = end;
            Physics.SyncTransforms();
        }

        public void CloseImmediately()
        {
            if (_hinge != null) _hinge.rotation = _closed;
        }

        public void SetPeekOpening(float fraction)
        {
            _hinge.rotation = Quaternion.Slerp(_closed, _open, fraction);
        }

        /// <summary>A jammed door: it shudders a few centimetres and falls shut again.</summary>
        public IEnumerator Rattle(float duration = 0.4f)
        {
            for (float elapsed = 0f; elapsed < duration; elapsed += Time.deltaTime)
            {
                SetPeekOpening(Mathf.Abs(Mathf.Sin(elapsed * 55f)) * 0.035f * (1f - elapsed / duration));
                if (_otherLeaf != null) _otherLeaf.SetPeekOpening(Mathf.Abs(Mathf.Cos(elapsed * 49f)) * 0.025f * (1f - elapsed / duration));
                yield return null;
            }
            CloseImmediately();
            if (_otherLeaf != null) _otherLeaf.CloseImmediately();
        }
    }
}
