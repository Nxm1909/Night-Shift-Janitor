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
                if (collider.gameObject.scene != excludedRoot.scene || !collider.enabled || collider.isTrigger ||
                    collider.GetComponentInParent<InteractableDoor>() != null ||
                    collider is CharacterController || collider.gameObject.layer == 2 || collider.gameObject.layer == 6 ||
                    collider.transform.IsChildOf(excludedRoot.transform) ||
                    (collider.attachedRigidbody != null && !collider.attachedRigidbody.isKinematic)) continue;
                var source = new NavMeshBuildSource { area = 0, component = collider };
                if (collider is MeshCollider mesh && mesh.sharedMesh != null)
                {
                    if (mesh.sharedMesh.isReadable)
                    {
                        source.shape = NavMeshBuildSourceShape.Mesh;
                        source.sourceObject = mesh.sharedMesh;
                        source.transform = collider.transform.localToWorldMatrix;
                    }
                    else
                    {
                        // Runtime NavMesh baking cannot read imported meshes without Read/Write enabled.
                        // Approximate their collider bounds as box geometry so floors remain walkable and
                        // solid walls (including glass) still block the chase navigation.
                        Bounds meshBounds = collider.bounds;
                        source.shape = NavMeshBuildSourceShape.Box;
                        source.component = null;
                        source.transform = Matrix4x4.TRS(meshBounds.center, Quaternion.identity, Vector3.one);
                        source.size = meshBounds.size;
                    }
                }
                else if (collider is BoxCollider box)
                {
                    source.shape = NavMeshBuildSourceShape.Box;
                    source.transform = collider.transform.localToWorldMatrix * Matrix4x4.Translate(box.center);
                    source.size = box.size;
                }
                else continue;
                sources.Add(source);
                if (!hasBounds) { bounds = collider.bounds; hasBounds = true; }
                else bounds.Encapsulate(collider.bounds);
            }
            if (!hasBounds || sources.Count == 0) return null;
            bounds.Expand(4f);
            var settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = 0.35f;
            settings.agentHeight = 1.6f;
            settings.agentClimb = 0.35f;
            settings.overrideVoxelSize = true;
            settings.voxelSize = 0.12f;
            NavMeshData data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
            if (data != null) data.name = "SmillyChaseNavigation";
            return data;
        }
    }
}
