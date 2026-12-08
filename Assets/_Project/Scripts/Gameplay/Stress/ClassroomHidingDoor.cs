using System;
using System.Collections;
using System.Collections.Generic;
using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    // X10 imports each door leaf, pane and crossbar as separate sibling meshes.
    public sealed class ClassroomHidingDoor : MonoBehaviour, IInteractable
    {
        internal static event System.Action<ClassroomHidingDoor> PlayerOpened;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetDoorEvents()=>PlayerOpened=null;
        private SmillyChaseEncounter _hunt;
        [SerializeField] private Transform _hinge;
        private Quaternion _closed;
        private Quaternion _open;
        private MeshRenderer _blackoutOutline;
        private AudioSource _regularDoorAudio;
        [SerializeField] private MeshFilter _leafMesh;
        [SerializeField] private Vector3 inward;
        [SerializeField] private float transitOffset;
        [SerializeField] private float transitDepth;
        [SerializeField] private bool lockedForShift;
        private PlayerDialogueUI _lockedThought;
        private int _openingVersion;
        private Collider[] _leafColliders;
        private Collider[] LeafColliders => _leafColliders ??= _hinge.GetComponentsInChildren<Collider>(true);
        private readonly List<Collider> _ignoredPlayerColliders = new();
        private CharacterController _ignoredPlayer;
        private int _lastMotionFrame;
        internal bool IsOpen { get; private set; }
        internal bool IsOpening { get; private set; }
        internal bool IsLocked => (_primaryLeaf ?? this).lockedForShift;
        internal bool MarceAccess { get; set; }
        internal MeshFilter[] GuidanceMeshes => new[] { _leafMesh, _otherLeaf._leafMesh };

        internal string TogglePrompt => IsOpening ? string.Empty : IsOpen
            ? GameLocalization.Pair("[E] Đóng cửa lớp", "[E] Close classroom door")
            : GameLocalization.Pair("[E] Kéo mở cửa lớp", "[E] Pull classroom door open");

        internal void ToggleForPlayer(GameObject interactor)
        {
            if (IsLocked || IsOpening || interactor == null || !interactor.TryGetComponent<CharacterController>(out _)) return;
            bool opening=!IsOpen;
            StartCoroutine(SwingBoth(opening, IsOpen ? 0.55f : 0.65f));
            if(opening)PlayerOpened?.Invoke(this);
        }

        private void RotateLeaf(Quaternion rotation)
        {
            if (_hinge.rotation.Equals(rotation)) return;
            if (_hunt != null && _hunt.DoorPlayerBody is CharacterController player && player.enabled)
            {
                foreach (var collider in LeafColliders)
                {
                    if (collider == null || collider.isTrigger || !collider.enabled ||
                        !collider.gameObject.activeInHierarchy || Physics.GetIgnoreCollision(player, collider)) continue;
                    Physics.IgnoreCollision(player, collider, true);
                    if (!_ignoredPlayerColliders.Contains(collider)) _ignoredPlayerColliders.Add(collider);
                    _ignoredPlayer = player;
                }
                _lastMotionFrame = Time.frameCount;
            }
            _hinge.rotation = rotation;
        }

        private void LateUpdate()
        {
            if (_ignoredPlayerColliders.Count == 0 || Time.frameCount <= _lastMotionFrame + 1) return;
            if (_ignoredPlayer != null && _ignoredPlayer.enabled)
            {
                // Avoid restarting contact inside the capsule when the leaf stops in its path.
                Bounds playerBounds = _ignoredPlayer.bounds;
                foreach (var collider in _ignoredPlayerColliders)
                    if (collider != null && collider.bounds.Intersects(playerBounds)) return;
            }
            RestorePlayerCollision();
        }

        private void OnDisable()
        {
            if (_regularDoorAudio != null) _regularDoorAudio.Stop();
            RestorePlayerCollision();
        }

        private void RestorePlayerCollision()
        {
            if (_ignoredPlayer != null)
                foreach (var collider in _ignoredPlayerColliders)
                    if (collider != null) Physics.IgnoreCollision(_ignoredPlayer, collider, false);
            _ignoredPlayerColliders.Clear();
            _ignoredPlayer = null;
        }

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

        internal IEnumerator SwingBoth(bool open, float duration, Func<bool> canMove = null, bool playHideSfx = false)
        {
            IsOpening = true;
            int version = ++_openingVersion;
            Quaternion first = _hinge.rotation;
            Quaternion second = _otherLeaf._hinge.rotation;
            Quaternion firstEnd = open ? _open : _closed;
            Quaternion secondEnd = open ? _otherLeaf._open : _otherLeaf._closed;
            bool soundPending = _hunt != null && (first != firstEnd || second != secondEnd);
            // The closing clip reaches its latch impact 0.32 seconds after it starts.
            float soundTime = playHideSfx && !open ? Mathf.Max(0f, duration - 0.32f) : 0f;
            for (float elapsed = 0f; elapsed < duration;)
            {
                if (version != _openingVersion) yield break;
                if (canMove != null && !canMove()) { yield return null; continue; }
                float progress = Mathf.SmoothStep(0f, 1f, elapsed / duration);
                if (!TryPoseLeaves(Quaternion.Slerp(first, firstEnd, progress),
                        Quaternion.Slerp(second, secondEnd, progress)))
                {
                    IsOpen = true;
                    IsOpening = false;
                    yield break;
                }
                if (soundPending && elapsed >= soundTime)
                {
                    _hunt.PlayDoorSwingSfx(this, open, playHideSfx);
                    soundPending = false;
                }
                elapsed += Time.deltaTime;
                yield return null;
            }
            while (version == _openingVersion && canMove != null && !canMove()) yield return null;
            if (version != _openingVersion) yield break;
            if (TryPoseLeaves(firstEnd, secondEnd)) SetBothOpen(open);
            else
            {
                IsOpen = true;
                IsOpening = false;
            }
        }

        internal void PlayRegularDoorSfx(AudioClip clip, float volume)
        {
            if (clip == null) return;
            if (_regularDoorAudio == null)
            {
                _regularDoorAudio = gameObject.AddComponent<AudioSource>();
                _regularDoorAudio.playOnAwake = false;
                _regularDoorAudio.spatialBlend = 1f;
            }
            _regularDoorAudio.clip = clip;
            _regularDoorAudio.volume = volume;
            _regularDoorAudio.Play();
        }

        private static readonly Collider[] NearbyColliders = new Collider[32];

        private bool TryPoseLeaves(Quaternion first, Quaternion second)
        {
            Quaternion oldFirst = _hinge.rotation;
            Quaternion oldSecond = _otherLeaf._hinge.rotation;
            RotateLeaf(first);
            _otherLeaf.RotateLeaf(second);
            Physics.SyncTransforms();
            if (ClearCartSweep() && _otherLeaf.ClearCartSweep()) return true;
            RotateLeaf(oldFirst);
            _otherLeaf.RotateLeaf(oldSecond);
            Physics.SyncTransforms();
            return false;
        }

        private bool ClearCartSweep()
        {
            foreach (var part in LeafColliders)
            {
                if (part == null || !part.enabled || part.isTrigger || !part.gameObject.activeInHierarchy) continue;
                Bounds bounds = part.bounds;
                int count = Physics.OverlapBoxNonAlloc(bounds.center, bounds.extents + Vector3.one * 0.02f,
                    NearbyColliders, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    Collider other = NearbyColliders[i];
                    if (other == null || other.transform.IsChildOf(_hinge)) continue;
                    var cart = other.GetComponentInParent<PushableCart>();
                    if (cart == null || !Physics.ComputePenetration(other, other.transform.position,
                            other.transform.rotation, part, part.transform.position, part.transform.rotation,
                            out Vector3 away, out float depth) || depth <= 0.002f) continue;
                    away.y = 0f;
                    float flat = away.magnitude;
                    if (flat < 0.2f || !cart.TryShove(away / flat * ((depth + 0.03f) / flat), _hinge)) return false;
                }
            }
            return true;
        }

        internal void SetBothOpen(bool open)
        {
            _openingVersion++;
            RotateLeaf(open ? _open : _closed);
            _otherLeaf.RotateLeaf(open ? _otherLeaf._open : _otherLeaf._closed);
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
        internal bool HasPairedLeaf => _otherLeaf!=null;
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
            AlignHingeToFrame(bounds);
            _closed = _hinge.rotation;
            float swing = Mathf.Sign(Vector3.Dot(Vector3.Cross(Vector3.up, TowardFreeEdge), -Inward));
            _open = Quaternion.AngleAxis(90f * swing, Vector3.up) * _closed;
            if (outline != null)
                _blackoutOutline = GuidanceTarget.CreateOutlineRenderer(_leafMesh, outline, "Blackout Door Outline");
            SetBlackoutOutline(false);
        }

        private void AlignHingeToFrame(Bounds glass)
        {
            Bounds frame = glass;
            foreach (var part in _hinge.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!part.name.StartsWith("V2_Moving_Frame_", StringComparison.Ordinal)) continue;
                frame = part.bounds;
                break;
            }
            float halfWidth = Vector3.Dot(frame.extents,
                new Vector3(Mathf.Abs(TowardFreeEdge.x), 0f, Mathf.Abs(TowardFreeEdge.z)));
            Vector3 pivot = frame.center - TowardFreeEdge * (halfWidth - 0.015f);
            pivot.y = _hinge.position.y;
            Vector3 offset = pivot - _hinge.position;
            _hinge.position = pivot;
            foreach (Transform part in _hinge) part.position -= offset;
            if (_hinge.TryGetComponent(out BoxCollider hingeCollider))
                hingeCollider.center -= _hinge.InverseTransformVector(offset);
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
        public string InteractionPrompt
        {
            get
            {
                var door = _primaryLeaf ?? this;
                if (door.IsLocked) return GameLocalization.Pair("[E] Thử mở cửa", "[E] Try the door");
                if (!door.MarceAccess) return _hunt != null ? _hunt.ClassroomDoorPrompt(door) : string.Empty;
                return door.TogglePrompt;
            }
        }

        public void Interact(GameObject interactor)
        {
            var door = _primaryLeaf ?? this;
            if (door.IsLocked)
            {
                if (interactor == null || !interactor.TryGetComponent<PlayerController>(out var player)) return;
                if (!door.IsOpen && !door.IsOpening && door.IsInside(player.transform.position) &&
                    door.BelongsToRoomAt(player.transform.position))
                {
                    door.StartCoroutine(door.ExitLockedRoom(player.transform));
                    return;
                }
                if (door._lockedThought != null && door._lockedThought.IsPlaying) return;
                NightShiftJanitor.Audio.GameSfx.PlayAt(NightShiftJanitor.Audio.SfxId.LockedDoor, door.transform.position);
                door._lockedThought = PlayerDialogueUI.ShowThought(GameLocalization.Pair(
                    "(Cửa bị khoá rồi, mình nên tập trung vào công việc hơn)",
                    "(It's locked. I should focus on my work.)"));
                return;
            }
            if (door.MarceAccess)
            {
                if (interactor != null && interactor.GetComponent<PlayerController>() != null)
                    door.ToggleForPlayer(interactor);
                return;
            }
            _hunt?.TryUseClassroomDoor(door, interactor);
        }

        // A save made before the room was locked may restore the player inside it.
        private IEnumerator ExitLockedRoom(Transform passenger)
        {
            yield return SwingBoth(true, .65f);
            while (IsOpen && passenger &&
                   (BelongsToRoomAt(passenger.position) ||
                    Vector3.ProjectOnPlane(passenger.position - ThresholdCenter, Vector3.up).sqrMagnitude < 2.25f))
                yield return null;
            if (IsOpen) yield return SwingBoth(false, .55f);
        }

        public void SetBlackoutOutline(bool visible)
        {
            if (_blackoutOutline != null) _blackoutOutline.enabled = visible && !IsLocked;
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
                RotateLeaf(Quaternion.Slerp(start, end, Mathf.SmoothStep(0f, 1f, elapsed / duration)));
                yield return null;
            }
            RotateLeaf(end);
            Physics.SyncTransforms();
        }

        public void CloseImmediately()
        {
            if (_hinge != null) RotateLeaf(_closed);
        }

        public void SetPeekOpening(float fraction)
        {
            RotateLeaf(Quaternion.Slerp(_closed, _open, fraction));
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
