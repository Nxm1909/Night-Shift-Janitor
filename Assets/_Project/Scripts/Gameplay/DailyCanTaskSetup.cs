using System.Collections.Generic;
using NightShiftJanitor.Save;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>Chooses the soda cans used by the collect-can objective for the current day.</summary>
    public static class DailyCanTaskSetup
    {
        private const int MinimumCans = 3;
        private const string TrashItemsRootName = "TrashItems";
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Transform, CanSurfaceLayout> SurfaceLayouts = new();

        public enum CanSchedule { Progressive, PreviousExpanded, Legacy }

        public static void Configure(int day, MissionSystem mission, CanSchedule schedule = CanSchedule.Progressive,
            Material canOutline = null, int runSeed = 0, DaySpawnPlanner planner = null)
        {
            if (mission == null) return;

            Transform trashRoot = FindTrashRoot(mission);
            if (trashRoot == null) return;
            var surfaceLayout = SurfaceLayouts.GetValue(trashRoot, root => new CanSurfaceLayout(root));
            // Restore first so the authored positions, seed and persistent IDs still select
            // exactly the same cans on repeated configuration and when loading a save.
            surfaceLayout.Restore();

            var candidates = new List<WorldItemPickup>();
            foreach (WorldItemPickup pickup in trashRoot.GetComponentsInChildren<WorldItemPickup>(true))
            {
                if (!pickup.IsSodaCan || !string.IsNullOrEmpty(pickup.RuntimeSaveId)) continue;
                if (schedule == CanSchedule.Legacy && pickup.IsExpandedCanPoolPosition)
                    pickup.PersistenceRoot.SetActive(false);
                else
                    candidates.Add(pickup);
            }

            if (candidates.Count < MinimumCans)
            {
                Debug.LogWarning($"[Daily Can Task] Need at least {MinimumCans} soda-can positions under '{TrashItemsRootName}', found {candidates.Count}.");
                if (candidates.Count == 0) return;
            }

            candidates.Sort((a, b) =>
            {
                int x = a.transform.position.x.CompareTo(b.transform.position.x);
                if (x != 0) return x;
                int z = a.transform.position.z.CompareTo(b.transform.position.z);
                if (z != 0) return z;
                int y = a.transform.position.y.CompareTo(b.transform.position.y);
                if (y != 0) return y;
                return string.CompareOrdinal(a.PersistentId, b.PersistentId);
            });

            // A day always loads the same selection when resumed, without perturbing Unity's global RNG.
            int seed = unchecked(day * 7919 + candidates.Count * 104729);
            if (schedule == CanSchedule.Progressive) seed ^= runSeed;
            var random = new System.Random(seed);
            int minimum = Mathf.Min(MinimumCans, candidates.Count);
            int canCount = schedule switch
            {
                CanSchedule.Legacy => random.Next(minimum, candidates.Count + 1),
                CanSchedule.PreviousExpanded => ChoosePreviousCanCount(day, minimum, candidates.Count),
                _ => planner != null ? Mathf.Clamp(planner.Plan.Cans, minimum, candidates.Count)
                    : ChooseProgressiveCanCount(day, candidates.Count, random)
            };
            for (int i = candidates.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                WorldItemPickup pickup = candidates[i];
                bool selected = i < canCount && !PersistentWorldObject.IsRemoved(pickup.PersistentId);
                pickup.PersistenceRoot.SetActive(selected);
            }
            if (schedule == CanSchedule.Progressive)
                surfaceLayout.PlaceOnDesks(candidates, canCount, unchecked(seed ^ 0x2f6b9a17));
            if (schedule == CanSchedule.Progressive && planner != null)
                Spread(candidates, canCount, planner);

            mission.SetObjectiveTarget(ObjectiveId.CollectCan, canCount);
            Debug.Log($"[Daily Can Task] Day {day}: selected {canCount} soda cans from {candidates.Count} positions.");
        }

        /// <summary>
        /// The day plan sends some cans out of the first classroom: each goes to the share's tier (another classroom
        /// or a hallway) and lies on a free floor spot there, standing upright at a random turn.
        /// </summary>
        private static void Spread(List<WorldItemPickup> cans, int count, DaySpawnPlanner planner)
        {
            for (int i = 0; i < Mathf.Min(count, cans.Count); i++)
            {
                Transform can = cans[i].PersistenceRoot.transform;
                int tier = planner.NextTier();
                if (tier == 0 || !planner.TryTake(tier, 1.2f, out Vector3 spot)) { planner.Reserve(can.position); continue; }
                can.rotation = Quaternion.AngleAxis((float)planner.NextDouble() * 360f, Vector3.up) * can.rotation;
                Bounds bounds = CanSurfaceLayout.VisibleBoundsOf(can);
                can.position += new Vector3(spot.x - bounds.center.x, spot.y + .01f - bounds.min.y, spot.z - bounds.center.z);
            }
            Physics.SyncTransforms();
        }

        private sealed class CanSurfaceLayout
        {
            private readonly Transform _root;
            private readonly List<(Transform Root, Vector3 Position, Quaternion Rotation)> _authored = new();
            public CanSurfaceLayout(Transform root)
            {
                _root = root;
                foreach (var pickup in root.GetComponentsInChildren<WorldItemPickup>(true))
                    if (pickup.IsSodaCan && string.IsNullOrEmpty(pickup.RuntimeSaveId))
                    {
                        Transform item = pickup.PersistenceRoot.transform;
                        _authored.Add((item, item.localPosition, item.localRotation));
                    }
            }
            public void Restore()
            {
                foreach (var pose in _authored)
                    if (pose.Root != null) pose.Root.SetLocalPositionAndRotation(pose.Position, pose.Rotation);
            }
            public void PlaceOnDesks(List<WorldItemPickup> cans, int count, int seed)
            {
                var desks = new List<Collider>();
                foreach (var sceneRoot in _root.gameObject.scene.GetRootGameObjects())
                    foreach (var mesh in sceneRoot.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        string name = mesh.name;
                        if (!mesh.gameObject.activeInHierarchy || !mesh.enabled ||
                            (!name.Contains("desk", System.StringComparison.OrdinalIgnoreCase) &&
                             !name.Contains("table", System.StringComparison.OrdinalIgnoreCase)) ||
                            name.Contains("chair", System.StringComparison.OrdinalIgnoreCase) ||
                            name.Contains("outline", System.StringComparison.OrdinalIgnoreCase)) continue;
                        if (mesh.TryGetComponent<Collider>(out var collider) && collider.enabled && !collider.isTrigger)
                            desks.Add(collider);
                    }
                desks.Sort((a, b) =>
                {
                    int x = a.bounds.center.x.CompareTo(b.bounds.center.x);
                    if (x != 0) return x;
                    int z = a.bounds.center.z.CompareTo(b.bounds.center.z);
                    return z != 0 ? z : string.CompareOrdinal(a.name, b.name);
                });
                if (desks.Count == 0) return;
                var random = new System.Random(seed);
                var occupied = new List<Vector3>();
                foreach (var sceneRoot in _root.gameObject.scene.GetRootGameObjects())
                    foreach (var interactable in sceneRoot.GetComponentsInChildren<Transform>(true))
                        if (interactable.name.Contains("Humbie", System.StringComparison.OrdinalIgnoreCase))
                            occupied.Add(interactable.position);
                var tabletopHeights = new Dictionary<Collider, float>();
                Physics.SyncTransforms();
                for (int i = 0; i < Mathf.Min(count, cans.Count); i++)
                {
                    var pickup = cans[i];
                    bool isCup = pickup.ItemData != null && (pickup.ItemData.ItemId == "coffee_cup" || pickup.ItemData.ItemId == "soda_cup");
                    double deskChance = isCup ? .75 : .35;
                    if (!pickup.PersistenceRoot.activeSelf || random.NextDouble() >= deskChance) continue;
                    Transform can = pickup.PersistenceRoot.transform;
                    Vector3 original = can.position;
                    Quaternion originalRotation = can.rotation;
                    var nearby = desks.FindAll(desk =>
                        Mathf.Abs(desk.bounds.min.y - original.y) < 1.25f &&
                        Vector3.ProjectOnPlane(desk.bounds.center - original, Vector3.up).sqrMagnitude <= 8f * 8f);
                    for (int attempt = 0; attempt < 32 && nearby.Count > 0; attempt++)
                    {
                        var desk = nearby[random.Next(nearby.Count)];
                        Bounds deskBounds = desk.bounds;
                        if (!tabletopHeights.TryGetValue(desk, out float tabletop))
                        {
                            tabletop = FindTabletop(desk);
                            tabletopHeights.Add(desk, tabletop);
                        }
                        if (float.IsNegativeInfinity(tabletop)) continue;
                        Vector3 probe = new(
                            Mathf.Lerp(deskBounds.min.x + .2f, deskBounds.max.x - .2f, (float)random.NextDouble()),
                            deskBounds.max.y + .3f,
                            Mathf.Lerp(deskBounds.min.z + .2f, deskBounds.max.z - .2f, (float)random.NextDouble()));
                        if (!desk.Raycast(new Ray(probe, Vector3.down), out var surface, deskBounds.size.y + .5f) ||
                            surface.normal.y < .97f || Mathf.Abs(surface.point.y - tabletop) > .025f ||
                            occupied.Exists(point => Vector3.ProjectOnPlane(point - surface.point, Vector3.up).sqrMagnitude < .55f * .55f)) continue;
                        can.rotation = Quaternion.AngleAxis((float)random.NextDouble() * 360f, Vector3.up) * originalRotation;
                        Bounds canBounds = VisibleBounds(can);
                        can.position += new Vector3(surface.point.x - canBounds.center.x,
                            surface.point.y + .002f - canBounds.min.y, surface.point.z - canBounds.center.z);
                        canBounds = VisibleBounds(can);
                        bool supported = true;
                        foreach (Vector3 offset in new[] { new Vector3(-canBounds.extents.x, 0f, -canBounds.extents.z),
                                     new Vector3(canBounds.extents.x, 0f, -canBounds.extents.z),
                                     new Vector3(-canBounds.extents.x, 0f, canBounds.extents.z),
                                     new Vector3(canBounds.extents.x, 0f, canBounds.extents.z) })
                            if (!desk.Raycast(new Ray(surface.point + offset + Vector3.up * .15f, Vector3.down), out var support, .3f) ||
                                Mathf.Abs(support.point.y - surface.point.y) > .025f) { supported = false; break; }
                        if (supported)
                        {
                            if (can.TryGetComponent<Rigidbody>(out var rb))
                            {
                                rb.linearVelocity = Vector3.zero;
                                rb.angularVelocity = Vector3.zero;
                                rb.Sleep();
                            }
                            occupied.Add(surface.point);
                            break;
                        }
                        can.SetPositionAndRotation(original, originalRotation);
                    }
                }
                Physics.SyncTransforms();
            }
            private static float FindTabletop(Collider desk)
            {
                Bounds bounds = desk.bounds;
                float highest = float.NegativeInfinity;
                // A school desk's collider can include its bench and chair back. Find the
                // highest broad horizontal surface, rather than mistaking the seat for the top.
                for (int x = 0; x < 5; x++)
                    for (int z = 0; z < 5; z++)
                    {
                        Vector3 probe = new(Mathf.Lerp(bounds.min.x + .16f, bounds.max.x - .16f, x / 4f),
                            bounds.max.y + .25f, Mathf.Lerp(bounds.min.z + .16f, bounds.max.z - .16f, z / 4f));
                        if (!desk.Raycast(new Ray(probe, Vector3.down), out var hit, bounds.size.y + .4f) ||
                            hit.normal.y < .97f || hit.point.y < bounds.min.y + .45f) continue;
                        bool broad = true;
                        foreach (var offset in new[] { new Vector3(-.1f, 0, -.1f), new Vector3(.1f, 0, -.1f),
                                     new Vector3(-.1f, 0, .1f), new Vector3(.1f, 0, .1f) })
                            if (!desk.Raycast(new Ray(hit.point + offset + Vector3.up * .08f, Vector3.down), out var support, .16f) ||
                                Mathf.Abs(support.point.y - hit.point.y) > .02f) { broad = false; break; }
                        if (broad) highest = Mathf.Max(highest, hit.point.y);
                    }
                return highest;
            }
            internal static Bounds VisibleBoundsOf(Transform root) => VisibleBounds(root);
            private static Bounds VisibleBounds(Transform root)
            {
                Bounds result = default; bool found = false;
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    if (renderer.name.Contains("Outline") || !renderer.enabled) continue;
                    if (!found) { result = renderer.bounds; found = true; } else result.Encapsulate(renderer.bounds);
                }
                return found ? result : new Bounds(root.position, Vector3.one * .1f);
            }
        }

        private static int ChooseProgressiveCanCount(int day, int capacity, System.Random random)
        {
            if (day <= 1) return Mathf.Min(MinimumCans, capacity);

            int increase = Mathf.Min(day - 2, capacity);
            int min = Mathf.Min(MinimumCans + increase, capacity);
            int max = Mathf.Min(7 + increase, capacity);
            return random.Next(min, max + 1);
        }

        // Resume saves made before the progressive schedule with their exact count and shuffle.
        private static int ChoosePreviousCanCount(int day, int minimum, int maximum)
        {
            if (minimum == maximum) return maximum;

            // Exclude yesterday's count so two consecutive shifts cannot have the same layout.
            var random = new System.Random(unchecked(maximum * 104729));
            int count = random.Next(minimum, maximum + 1);
            for (int remainingDays = day; remainingDays > 1; remainingDays--)
            {
                int next = random.Next(minimum, maximum);
                count = next >= count ? next + 1 : next;
            }
            return count;
        }

        private static Transform FindTrashRoot(MissionSystem mission)
        {
            foreach (GameObject root in mission.gameObject.scene.GetRootGameObjects())
            {
                foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                {
                    if (child.name == TrashItemsRootName) return child;
                }
            }

            return null;
        }
    }
}
