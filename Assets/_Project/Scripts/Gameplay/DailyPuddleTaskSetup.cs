using System;
using System.Collections.Generic;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Save;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    internal static class DailyPuddleTaskSetup
    {
        internal const float MinimumSize = 0.9f;
        internal const float MinimumArtworkScale = 0.3f;
        internal const float MaximumArtworkScale = 0.5f;
        internal static float RandomArtworkScale(System.Random random) =>
            Mathf.Lerp(MinimumArtworkScale, MaximumArtworkScale, (float)random.NextDouble());
        private const float Clearance = 0.72f;
        private const float FurnitureTravel = 0.35f;
        private const float MinimumSpacing = 1.5f;
        private const float SurfaceOffset = 0.015f;

        internal static bool TryGetFirstClassroomBounds(out Bounds bounds)
        {
            SmillyFirstEntryEncounter encounter = UnityEngine.Object.FindFirstObjectByType<SmillyFirstEntryEncounter>(FindObjectsInactive.Include);
            BoxCollider box = encounter != null ? encounter.GetComponent<BoxCollider>() : null;
            if (box != null && box.size != Vector3.zero)
            {
                bounds = box.bounds;
                return true;
            }
            bounds = default;
            return false;
        }

        internal static List<Vector3> SelectPositions(AbnormalArea area, Collider floor, int count, System.Random random,
            BleedingEventController bleeding, float maximumSize = MinimumSize, IEnumerable<AbnormalArea> excludedAreas = null,
            Bounds? requiredBounds = null)
        {
            float clearance = Mathf.Max(Clearance, maximumSize * 0.707107f + 0.08f);
            float spacing = Mathf.Max(MinimumSpacing, maximumSize * 1.414214f + 0.2f);
            List<Bounds> furniture = FindFurniture(floor.gameObject.scene);
            var candidates = new List<Vector3>();
            Physics.SyncTransforms();
            Bounds floorBounds = floor.bounds;
            Vector3 scale = area.transform.lossyScale;
            float stepX = 0.65f / Mathf.Max(0.01f, Mathf.Abs(scale.x));
            float stepZ = 0.65f / Mathf.Max(0.01f, Mathf.Abs(scale.z));
            foreach (Bounds region in area.LocalBounds)
            {
                for (float x = region.min.x + stepX; x < region.max.x; x += stepX)
                {
                    for (float z = region.min.z + stepZ; z < region.max.z; z += stepZ)
                    {
                        Vector3 point = area.transform.TransformPoint(new Vector3(x, region.center.y, z));
                        point.y = floorBounds.max.y + 0.5f;
                        if (!floor.Raycast(new Ray(point, Vector3.down), out RaycastHit hit, floorBounds.size.y + 1f) ||
                            hit.normal.y < 0.95f || IsExcluded(hit.point, area, excludedAreas) ||
                            (requiredBounds.HasValue && !requiredBounds.Value.Contains(hit.point + Vector3.up * 0.3f)) ||
                            !HasRoomAround(hit.point, area, floor, furniture, clearance)) continue;
                        if (bleeding != null && !bleeding.HasTaskSurface(area, floor, hit.point)) continue;
                        candidates.Add(hit.point);
                    }
                }
            }

            var selected = new List<Vector3>();
            while (candidates.Count > 0 && selected.Count < count)
            {
                int index = random.Next(candidates.Count);
                Vector3 point = candidates[index];
                candidates[index] = candidates[candidates.Count - 1];
                candidates.RemoveAt(candidates.Count - 1);
                if (selected.Exists(other => (other - point).sqrMagnitude < spacing * spacing)) continue;
                selected.Add(point);
            }
            return selected;
        }

        private static bool IsExcluded(Vector3 point, AbnormalArea primary, IEnumerable<AbnormalArea> excludedAreas)
        {
            if (excludedAreas == null) return false;
            Vector3 probe = point + Vector3.up * 0.3f;
            foreach (AbnormalArea excluded in excludedAreas)
                if (excluded != null && excluded != primary && excluded.Contains(probe))
                    return true;
            return false;
        }

        private static bool HasRoomAround(Vector3 point, AbnormalArea area, Collider floor, List<Bounds> furniture, float clearance)
        {
            // Check the whole footprint, including the corners, against the room and floor.
            for (int x = -1; x <= 1; x += 2)
            {
                for (int z = -1; z <= 1; z += 2)
                {
                    Vector3 corner = point + new Vector3(x * clearance, 0.3f, z * clearance);
                    if (!area.Contains(corner) || area.IsProtected(corner) ||
                        !floor.Raycast(new Ray(corner, Vector3.down), out RaycastHit hit, 0.4f) ||
                        Mathf.Abs(hit.point.y - point.y) > 0.06f) return false;
                }
            }

            // Check up to standing height so table tops block the footprint even between their legs.
            Vector3 center = point + Vector3.up * 0.92f;
            // Large stains may extend under furniture; keep the interaction/standing centre clear.
            Vector3 halfSize = new Vector3(Clearance, 0.88f, Clearance);
            var standingRoom = new Bounds(center, halfSize * 2f);
            if (furniture.Exists(standingRoom.Intersects)) return false;
            foreach (Collider obstacle in Physics.OverlapBox(center, halfSize, Quaternion.identity,
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (obstacle != floor && obstacle is not CharacterController && obstacle.attachedRigidbody == null)
                    return false;
            return true;
        }

        private static List<Bounds> FindFurniture(UnityEngine.SceneManagement.Scene scene)
        {
            var furniture = new List<Bounds>();
            foreach (MeshRenderer renderer in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (renderer.gameObject.scene != scene || !renderer.enabled) continue;
                for (Transform parent = renderer.transform; parent != null; parent = parent.parent)
                {
                    string name = parent.name;
                    if (!name.Contains("desk", StringComparison.OrdinalIgnoreCase) &&
                        !name.Contains("chair", StringComparison.OrdinalIgnoreCase) &&
                        !name.Contains("table", StringComparison.OrdinalIgnoreCase)) continue;
                    Bounds travelBounds = renderer.bounds;
                    travelBounds.Expand(new Vector3(FurnitureTravel * 2f, 0f, FurnitureTravel * 2f));
                    furniture.Add(travelBounds);
                    break;
                }
            }
            return furniture;
        }

        internal static float MaximumSize(UnityEngine.SceneManagement.Scene scene)
        {
            float maximum = MinimumSize;
            foreach (var task in UnityEngine.Object.FindObjectsByType<TaskInteractable>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (task.gameObject.scene == scene && task.Objective == ObjectiveId.SweepTrash)
                    foreach (var renderer in task.GetComponentsInChildren<Renderer>(true))
                        if (!renderer.name.Contains("Outline"))
                        {
                            // Compare actual side lengths, not the inflated world AABB of a rotated square.
                            Vector3 size = renderer.localBounds.size;
                            Vector3 x = renderer.transform.TransformVector(new Vector3(size.x, 0, 0));
                            Vector3 y = renderer.transform.TransformVector(new Vector3(0, size.y, 0));
                            Vector3 z = renderer.transform.TransformVector(new Vector3(0, 0, size.z));
                            maximum = Mathf.Max(maximum, Vector3.ProjectOnPlane(x, Vector3.up).magnitude,
                                Vector3.ProjectOnPlane(y, Vector3.up).magnitude, Vector3.ProjectOnPlane(z, Vector3.up).magnitude);
                        }
            return maximum;
        }

        internal static float RandomSize(System.Random random, float maximum) =>
            Mathf.Lerp(MinimumSize, Mathf.Max(MinimumSize, maximum), (float)random.NextDouble());

        internal static float FitMaximumSize(Vector3 point, AbnormalArea area, Collider floor, float maximum, List<Vector3> positions)
        {
            // Keep the original number/layout of tasks; enlarge only into genuinely clear space.
            foreach (var other in positions)
            {
                float distance = Vector3.Distance(point, other);
                if (distance > 0.01f) maximum = Mathf.Min(maximum, distance * 0.707107f - 0.06f);
            }
            float low = MinimumSize, high = Mathf.Max(MinimumSize, maximum);
            var furniture = FindFurniture(floor.gameObject.scene);
            for (int i = 0; i < 9; i++)
            {
                float size = (low + high) * 0.5f;
                if (HasRoomAround(point, area, floor, furniture, Mathf.Max(Clearance, size * 0.707107f + 0.08f))) low = size;
                else high = size;
            }
            return low;
        }

        internal static TaskInteractable Create(Transform parent, TaskInteractable template, MissionSystem mission,
            Action<TaskInteractable> completion, Vector3 position, Sprite sprite, Material material, float yaw, string saveId,
            float size = MinimumSize, bool removeNeutralBackground = false, float artworkScale = -1f)
        {
            var stain = new GameObject("Classroom Water Stain");
            stain.SetActive(false);
            stain.layer = template.gameObject.layer;
            stain.transform.SetParent(parent, false);
            stain.transform.position = position;
            stain.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            PersistentWorldObject.EnsureIdentity(stain).SetRuntimeId(saveId);

            var target = stain.AddComponent<BoxCollider>();
            target.isTrigger = true;
            target.center = new Vector3(0f, 0.04f, 0f);
            target.size = new Vector3(size, 0.08f, size);

            var artwork = new GameObject("Water Stain Artwork");
            artwork.transform.SetParent(stain.transform, false);
            artwork.transform.localPosition = Vector3.up * SurfaceOffset;
            artwork.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            float scale = artworkScale > 0f ? artworkScale : size / Mathf.Max(sprite.bounds.size.x, sprite.bounds.size.y);
            artwork.transform.localScale = Vector3.one * scale;
            var renderer = artwork.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            if (material != null) renderer.sharedMaterial = material;
            renderer.color = new Color(1f, 1f, 1f, 0.82f);
            renderer.sortingOrder = 10;
            var properties = new MaterialPropertyBlock();
            properties.SetFloat("_RemoveNeutralBackground", removeNeutralBackground ? 1f : 0f);
            renderer.SetPropertyBlock(properties);

            var task = stain.AddComponent<TaskInteractable>();
            task.ConfigureFrom(template, mission, completion);
            stain.AddComponent<PuddleCleaningVisual>().SetVisual(artwork.transform);
            return task;
        }
    }
}
