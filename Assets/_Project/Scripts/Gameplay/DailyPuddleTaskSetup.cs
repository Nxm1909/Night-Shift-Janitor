using System;
using System.Collections.Generic;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.Save;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    internal static class DailyPuddleTaskSetup
    {
        private const float StainSize = 0.9f;
        private const float Clearance = 0.72f;
        private const float FurnitureTravel = 0.35f;
        private const float MinimumSpacing = 1.5f;
        private const float SurfaceOffset = 0.015f;

        internal static List<Vector3> SelectPositions(AbnormalArea area, Collider floor, int count, System.Random random,
            BleedingEventController bleeding)
        {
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
                            hit.normal.y < 0.95f || !HasRoomAround(hit.point, area, floor, furniture)) continue;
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
                if (selected.Exists(other => (other - point).sqrMagnitude < MinimumSpacing * MinimumSpacing)) continue;
                selected.Add(point);
            }
            return selected;
        }

        private static bool HasRoomAround(Vector3 point, AbnormalArea area, Collider floor, List<Bounds> furniture)
        {
            // Check the whole footprint, including the corners, against the room and floor.
            for (int x = -1; x <= 1; x += 2)
            {
                for (int z = -1; z <= 1; z += 2)
                {
                    Vector3 corner = point + new Vector3(x * Clearance, 0.3f, z * Clearance);
                    if (!area.Contains(corner) || area.IsProtected(corner) ||
                        !floor.Raycast(new Ray(corner, Vector3.down), out RaycastHit hit, 0.4f) ||
                        Mathf.Abs(hit.point.y - point.y) > 0.06f) return false;
                }
            }

            // Check up to standing height so table tops block the footprint even between their legs.
            Vector3 center = point + Vector3.up * 0.92f;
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

        internal static TaskInteractable Create(Transform parent, TaskInteractable template, MissionSystem mission,
            Action<TaskInteractable> completion, Vector3 position, Sprite sprite, Material material, float yaw, string saveId)
        {
            var stain = new GameObject("Classroom Water Stain");
            stain.SetActive(false);
            stain.layer = template.gameObject.layer;
            stain.transform.SetParent(parent, false);
            stain.transform.position = position;
            PersistentWorldObject.EnsureIdentity(stain).SetRuntimeId(saveId);

            var target = stain.AddComponent<BoxCollider>();
            target.isTrigger = true;
            target.center = new Vector3(0f, 0.04f, 0f);
            target.size = new Vector3(StainSize, 0.08f, StainSize);

            var artwork = new GameObject("Water Stain Artwork");
            artwork.transform.SetParent(stain.transform, false);
            artwork.transform.localPosition = Vector3.up * SurfaceOffset;
            artwork.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(90f, 0f, 0f);
            float scale = StainSize / Mathf.Max(sprite.bounds.size.x, sprite.bounds.size.y);
            artwork.transform.localScale = Vector3.one * scale;
            var renderer = artwork.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            if (material != null) renderer.sharedMaterial = material;
            renderer.color = new Color(1f, 1f, 1f, 0.82f);
            renderer.sortingOrder = 10;

            var task = stain.AddComponent<TaskInteractable>();
            task.ConfigureFrom(template, mission, completion);
            stain.AddComponent<PuddleCleaningVisual>().SetVisual(artwork.transform);
            stain.AddComponent<GuidanceTarget>().ConfigureObjectiveSprite(task.Objective, renderer);
            return task;
        }
    }
}
