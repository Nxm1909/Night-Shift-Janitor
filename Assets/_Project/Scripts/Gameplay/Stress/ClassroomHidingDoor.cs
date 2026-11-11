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
        private Transform _hinge;
        private Quaternion _closed;
        private Quaternion _open;
        private MeshRenderer _blackoutOutline;

        public Vector3 Center { get; private set; }
        public Vector3 Inward { get; private set; }
        public Vector3 TowardFreeEdge { get; private set; }
        public float LeafWidth { get; private set; }
        public bool IsInside(Vector3 point) => Vector3.Dot(point - Center, Inward) > 0.25f;
        public float HoldDuration => 0f;
        public string InteractionPrompt => _hunt != null ? _hunt.ClassroomDoorPrompt(this) : string.Empty;

        public void Interact(GameObject interactor) => _hunt.TryUseClassroomDoor(this, interactor);

        public void SetBlackoutOutline(bool visible)
        {
            if (_blackoutOutline != null) _blackoutOutline.enabled = visible;
        }

        public static void Install(SmillyChaseEncounter hunt, MeshRenderer roof, float verticalScale, Material outlineMaterial)
        {
            var room = roof.transform.parent;
            if (room == null || !room.name.StartsWith("Classroom", StringComparison.OrdinalIgnoreCase)) return;
            var parts = room.GetComponentsInChildren<MeshRenderer>();
            foreach (var leaf in parts)
            {
                if (!IsLeaf(leaf, verticalScale)) continue;
                Bounds bounds = leaf.bounds;
                bool alongX = bounds.size.x > bounds.size.z;
                Vector3 tangent = alongX ? Vector3.right : Vector3.forward;
                Vector3 normal = alongX ? Vector3.forward : Vector3.right;
                float width = alongX ? bounds.size.x : bounds.size.z;
                Vector3 inside = Vector3.Dot(roof.bounds.center - bounds.center, normal) > 0f ? normal : -normal;

                // Left and right are measured from the corridor while facing into the classroom.
                Vector3 corridorRight = Vector3.Cross(Vector3.up, inside);
                bool isLeftLeaf = false;
                foreach (var other in parts)
                {
                    if (other == leaf || !IsLeaf(other, verticalScale)) continue;
                    Vector3 offset = other.bounds.center - bounds.center;
                    float separation = Vector3.Dot(offset, corridorRight);
                    if (Mathf.Abs(Vector3.Dot(offset, normal)) > width * 0.14f ||
                        Mathf.Abs(offset.y) > bounds.size.y * 0.1f ||
                        separation < width * 0.75f || separation > width * 1.25f) continue;
                    isLeftLeaf = true;
                    break;
                }
                if (!isLeftLeaf) continue;
                tangent = -corridorRight;

                var root = new GameObject("Classroom Hiding Door");
                root.transform.SetParent(room, true);
                root.transform.position = bounds.center;
                var door = root.AddComponent<ClassroomHidingDoor>();
                door._hunt = hunt;
                door.Center = bounds.center;
                door.Inward = inside;
                door.TowardFreeEdge = -tangent;
                door.LeafWidth = width;

                var hinge = new GameObject("Hinge").transform;
                // Keep the rotating parts out of the non-uniformly scaled map hierarchy.
                hinge.SetParent(hunt.transform, true);
                hinge.position = bounds.center + tangent * (width * 0.5f);
                door._hinge = hinge;
                door._closed = hinge.rotation;
                float swing = Mathf.Sign(Vector3.Dot(Vector3.Cross(Vector3.up, -tangent), -inside));
                door._open = Quaternion.AngleAxis(90f * swing, Vector3.up) * door._closed;

                foreach (var part in parts)
                {
                    if (part == null || !part.transform.IsChildOf(room)) continue;
                    Vector3 offset = part.bounds.center - bounds.center;
                    if (part != leaf && (!IsLeafDetail(part, bounds.size.y) ||
                        Mathf.Abs(Vector3.Dot(offset, tangent)) > width * 0.24f ||
                        Mathf.Abs(Vector3.Dot(offset, normal)) > width * 0.18f ||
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
                trigger.size = bounds.size + normal * 0.22f;
                trigger.isTrigger = true;
            }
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
    }
}
