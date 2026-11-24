using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>Builds a scene-local walkable map from solid level colliders, excluding players and movable items.</summary>
    public static class SmillyChaseNavigation
    {
        public static NavMeshData Build(GameObject excludedRoot)
        {
            var sources = new List<NavMeshBuildSource>();
            Bounds bounds = default;
            bool hasBounds = false;
            foreach (Collider collider in Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
            {
                if (!TryGetSource(collider, excludedRoot, out var source)) continue;
                sources.Add(source);
                if (!hasBounds) { bounds = collider.bounds; hasBounds = true; }
                else bounds.Encapsulate(collider.bounds);
            }
            if (!hasBounds || sources.Count == 0) return null;
            bounds.Expand(4f);
            var settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = 0.35f;
            settings.agentHeight = 1.6f;
            // The Snatcher hunts on this map too. With 0.35 m (quantised down by the voxels) the steps the player walks
            // up and down (CharacterController step 0.3 m + skin) were cut off, and it was stranded on raised floors.
            // The Thing's own hunt map climbs 0.45 m; stay a little above both.
            settings.agentClimb = 0.5f;
            settings.overrideVoxelSize = true;
            settings.voxelSize = 0.12f;
            NavMeshData data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
            if (data != null) data.name = "SmillyChaseNavigation";
            return data;
        }

        /// <summary>Navigation area of classroom floors in the hunt map. Agents leave it out of their mask until they may enter.</summary>
        public const int ClassroomArea = 3;

        /// <param name="shelters">Never walkable (the elevator cabin).</param>
        /// <param name="classrooms">Walkable, but marked <see cref="ClassroomArea"/> so The Thing only goes in when it is
        /// allowed to (it opened the door on the player).</param>
        public static NavMeshData BuildForHunt(GameObject hunter, Bounds area, IReadOnlyList<Bounds> shelters, int agentTypeId,
            IReadOnlyList<Bounds> classrooms = null)
        {
            var sources = new List<NavMeshBuildSource>();
            foreach (var collider in Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
                if (collider.bounds.Intersects(area) && TryGetSource(collider, hunter, out var source))
                    sources.Add(source);

            foreach (Bounds shelter in shelters)
            {
                sources.Add(new NavMeshBuildSource
                {
                    shape = NavMeshBuildSourceShape.ModifierBox,
                    area = 1, // Unity's built-in Not Walkable area.
                    transform = Matrix4x4.Translate(shelter.center),
                    size = shelter.size
                });
            }
            if (classrooms != null)
                foreach (Bounds room in classrooms)
                    sources.Add(new NavMeshBuildSource
                    {
                        shape = NavMeshBuildSourceShape.ModifierBox,
                        area = ClassroomArea,
                        transform = Matrix4x4.Translate(room.center),
                        size = room.size
                    });

            var settings = NavMesh.GetSettingsByID(agentTypeId);
            settings.overrideVoxelSize = true;
            settings.voxelSize = 0.16f;
            var data = NavMeshBuilder.BuildNavMeshData(settings, sources, area, Vector3.zero, Quaternion.identity);
            if (data != null) data.name = "X10 Hunt Navigation";
            return data;
        }

        private static bool TryGetSource(Collider collider, GameObject excludedRoot, out NavMeshBuildSource source)
        {
            source = default;
            if (collider.gameObject.scene != excludedRoot.scene || !collider.enabled || collider.isTrigger ||
                collider.GetComponentInParent<InteractableDoor>() != null ||
                collider.GetComponentInParent<ClassroomHidingDoor>() != null ||
                collider is CharacterController || collider.gameObject.layer == 2 || collider.gameObject.layer == 6 ||
                collider.transform.IsChildOf(excludedRoot.transform) ||
                (collider.attachedRigidbody != null && !collider.attachedRigidbody.isKinematic)) return false;

            source.component = collider;
            if (collider is MeshCollider mesh && mesh.sharedMesh != null && mesh.sharedMesh.isReadable)
            {
                source.shape = NavMeshBuildSourceShape.Mesh;
                source.sourceObject = mesh.sharedMesh;
                source.transform = collider.transform.localToWorldMatrix;
                return true;
            }
            if (collider is BoxCollider box)
            {
                source.shape = NavMeshBuildSourceShape.Box;
                source.transform = collider.transform.localToWorldMatrix * Matrix4x4.Translate(box.center);
                source.size = box.size;
                return true;
            }
            return false;
        }
    }
}
