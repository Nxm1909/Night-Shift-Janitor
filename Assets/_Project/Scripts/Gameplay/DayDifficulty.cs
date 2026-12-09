using System;
using System.Collections.Generic;
using NightShiftJanitor.Gameplay.Stress;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// How hard a given day is, the way quota games ramp up (R.E.P.O., Lethal Company): more cleaning each day, spread
    /// from the first classroom to the other classrooms and then the whole floor, and the cleaning-triggered events
    /// only sometimes. Growth is fast over the first days and then levels off. Everything random comes from the run's
    /// seed and the day number, so loading a save rebuilds exactly the same layout.
    /// </summary>
    public readonly struct DayPlan
    {
        public readonly int Day, Cans, Stains, Litter;
        /// <summary>Share of tasks in: the first classroom, the other classrooms, the hallways.</summary>
        public readonly float FirstClassroom, OtherClassrooms, Hallways;
        /// <summary>Whether cleaning today's last water stain makes blood drip (not every day).</summary>
        public readonly bool BloodAfterStains;

        public DayPlan(int day, int cans, int stains, int litter, Vector3 shares, bool blood)
        {
            Day = day; Cans = cans; Stains = stains; Litter = litter;
            float sum = Mathf.Max(0.0001f, shares.x + shares.y + shares.z);
            FirstClassroom = shares.x / sum; OtherClassrooms = shares.y / sum; Hallways = shares.z / sum;
            BloodAfterStains = blood;
        }

        /// <summary>0 = first classroom, 1 = another classroom, 2 = a hallway, for a uniform roll in [0, 1).</summary>
        public int TierFor(double roll) => roll < FirstClassroom ? 0 : roll < FirstClassroom + OtherClassrooms ? 1 : 2;
    }

    public static class DayDifficulty
    {
        // Where the tasks are by day (the last row holds for later days).
        private static readonly Vector3[] Shares =
        {
            new(1f, 0f, 0f),        // day 1: the first classroom only
            new(.6f, .4f, 0f),      // day 2: the neighbouring classrooms open up
            new(.4f, .35f, .25f),   // day 3: the hallways too
            new(.3f, .35f, .35f),   // day 4
            new(.25f, .35f, .4f),   // day 5 on: the whole floor
        };

        /// <summary>0 on day 1, rising quickly and levelling off near 1 (about 0.5 on day 3, 0.86 on day 7).</summary>
        public static float Progress(int day) => 1f - Mathf.Exp(-(Mathf.Max(1, day) - 1) / 3f);

        public static DayPlan For(int day, int runSeed)
        {
            day = Mathf.Max(1, day);
            var random = new System.Random(unchecked(runSeed * 31 ^ day * 92821 ^ 0x5bd1e995));
            float p = Progress(day);
            int Jitter() => day == 1 ? 0 : random.Next(-1, 2);
            int cans = Mathf.Clamp(3 + Mathf.RoundToInt(p * 9f) + Jitter(), 3, 14);
            int stains = Mathf.Clamp(3 + Mathf.RoundToInt(p * 4f) + Jitter(), 2, 8);
            int litter = Mathf.Clamp(3 + Mathf.RoundToInt(p * 3f) + Jitter(), 3, 7);
            float bloodChance = Mathf.Min(.65f, .4f + .05f * (day - 1));
            bool blood = random.NextDouble() < bloodChance;
            return new DayPlan(day, cans, stains, litter, Shares[Mathf.Min(day, Shares.Length) - 1], blood);
        }
    }

    /// <summary>
    /// Free floor spots for a day's tasks in the three kinds of place: the first classroom, the other (unlocked)
    /// classrooms and the hallways. A spot has standing room (no desk, chair or wall within reach), lies on the floor
    /// and keeps its distance from the spots already handed out.
    /// </summary>
    public sealed class DaySpawnPlanner
    {
        private readonly Collider _floor;
        private readonly AbnormalArea _firstClassroom;
        private readonly Bounds? _firstClassroomInterior;
        private readonly List<Bounds>[] _regions = { new(), new(), new() };
        private readonly List<Vector3>[] _free = { new(), new(), new() };
        private readonly List<Vector3> _taken = new();
        private readonly List<AbnormalArea> _hallways = new();
        private readonly System.Random _random;
        private readonly List<Bounds> _furniture;
        public DayPlan Plan { get; }

        public DaySpawnPlanner(DayPlan plan, int seed, AbnormalArea firstClassroom, Collider floor,
            IEnumerable<AbnormalArea> hallways)
        {
            Plan = plan;
            _floor = floor;
            _firstClassroom = firstClassroom;
            _firstClassroomInterior = DailyPuddleTaskSetup.TryGetFirstClassroomBounds(out Bounds interiorBounds)
                ? interiorBounds
                : null;
            _random = new System.Random(unchecked(seed ^ plan.Day * 15485863));
            _furniture = FindFurniture(floor != null ? floor.gameObject.scene : default);
            if (firstClassroom != null) _regions[0].AddRange(WorldBounds(firstClassroom));
            foreach (var door in UnityEngine.Object.FindObjectsByType<ClassroomHidingDoor>(FindObjectsSortMode.None))
            {
                if (door == null || !door.IsPrimaryLeaf || door.IsLocked) continue;
                Bounds room = door.Shelter;
                if (room.size == Vector3.zero || (firstClassroom != null && firstClassroom.Contains(new Vector3(room.center.x,
                        firstClassroom.transform.position.y, room.center.z)))) continue;
                room.Expand(new Vector3(-1.6f, 0f, -1.6f));   // off the walls and doorway
                _regions[1].Add(room);
            }
            if (hallways != null)
                foreach (var hall in hallways)
                    if (hall != null && hall != firstClassroom)
                    {
                        _hallways.Add(hall);
                        _regions[2].AddRange(WorldBounds(hall));
                    }
            for (int tier = 0; tier < 3; tier++) Scan(tier);
        }

        public bool HasRoom(int tier) => tier >= 0 && tier < 3 && _free[tier].Count > 0;

        /// <summary>The tier a task goes to by the day's shares; falls back to a tier that still has room.</summary>
        public int NextTier()
        {
            int tier = Plan.TierFor(_random.NextDouble());
            if (HasRoom(tier)) return tier;
            for (int t = 0; t < 3; t++) if (HasRoom(t)) return t;
            return 0;
        }

        /// <summary>A free floor spot in that tier, at least <paramref name="spacing"/> from every spot taken so far.</summary>
        public bool TryTake(int tier, float spacing, out Vector3 point)
        {
            point = default;
            if (tier < 0 || tier > 2) return false;
            var free = _free[tier];
            while (free.Count > 0)
            {
                int index = _random.Next(free.Count);
                Vector3 candidate = free[index];
                free[index] = free[free.Count - 1];
                free.RemoveAt(free.Count - 1);
                if (_taken.Exists(other => (other - candidate).sqrMagnitude < spacing * spacing)) continue;
                _taken.Add(candidate);
                point = candidate;
                return true;
            }
            return false;
        }

        /// <summary>Spots already used by tasks placed some other way (the first classroom's authored cans).</summary>
        public void Reserve(Vector3 point) => _taken.Add(point);

        public int NextInt(int maxExclusive) => _random.Next(maxExclusive);
        public double NextDouble() => _random.NextDouble();

        private void Scan(int tier)
        {
            if (_floor == null) return;
            Bounds floorBounds = _floor.bounds;
            foreach (Bounds region in _regions[tier])
                for (float x = region.min.x + .4f; x < region.max.x; x += .7f)
                    for (float z = region.min.z + .4f; z < region.max.z; z += .7f)
                    {
                        // One floor collider for the whole work floor; a room's shelter box sits at its roof.
                        var ray = new Ray(new Vector3(x, floorBounds.max.y + .6f, z), Vector3.down);
                        if (!_floor.Raycast(ray, out RaycastHit hit, floorBounds.size.y + 1.2f) || hit.normal.y < .95f) continue;
                        if (_firstClassroom != null && tier != 0 && _firstClassroom.Contains(hit.point + Vector3.up * .3f)) continue;
                        if (tier == 0 && _firstClassroomInterior.HasValue && !_firstClassroomInterior.Value.Contains(hit.point + Vector3.up * .3f)) continue;
                        if (tier == 0 && _hallways.Exists(hall => hall.Contains(hit.point + Vector3.up * .3f))) continue;
                        if (StandingRoom(hit.point)) _free[tier].Add(hit.point);
                    }
        }

        private bool StandingRoom(Vector3 point)
        {
            const float clearance = .7f;
            for (int x = -1; x <= 1; x += 2)
                for (int z = -1; z <= 1; z += 2)
                    if (!_floor.Raycast(new Ray(point + new Vector3(x * clearance, .3f, z * clearance), Vector3.down), out var hit, .45f) ||
                        Mathf.Abs(hit.point.y - point.y) > .06f) return false;
            Vector3 center = point + Vector3.up * .92f, half = new(clearance, .88f, clearance);
            var standing = new Bounds(center, half * 2f);
            if (_furniture.Exists(standing.Intersects)) return false;
            foreach (Collider obstacle in Physics.OverlapBox(center, half, Quaternion.identity, Physics.DefaultRaycastLayers,
                         QueryTriggerInteraction.Ignore))
                if (obstacle != _floor && obstacle is not CharacterController && obstacle.attachedRigidbody == null) return false;
            return true;
        }

        private static IEnumerable<Bounds> WorldBounds(AbnormalArea area)
        {
            foreach (Bounds local in area.LocalBounds)
            {
                Vector3 a = area.transform.TransformPoint(local.min), b = area.transform.TransformPoint(local.max);
                var world = new Bounds((a + b) * .5f, Vector3.zero);
                world.Encapsulate(a); world.Encapsulate(b);
                yield return world;
            }
        }

        private static List<Bounds> FindFurniture(UnityEngine.SceneManagement.Scene scene)
        {
            var furniture = new List<Bounds>();
            if (!scene.IsValid()) return furniture;
            foreach (MeshRenderer renderer in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (renderer.gameObject.scene != scene || !renderer.enabled) continue;
                for (Transform parent = renderer.transform; parent != null; parent = parent.parent)
                {
                    string name = parent.name;
                    if (name.IndexOf("desk", StringComparison.OrdinalIgnoreCase) < 0 &&
                        name.IndexOf("chair", StringComparison.OrdinalIgnoreCase) < 0 &&
                        name.IndexOf("table", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    Bounds bounds = renderer.bounds;
                    bounds.Expand(new Vector3(.7f, 0f, .7f));
                    furniture.Add(bounds);
                    break;
                }
            }
            return furniture;
        }
    }
}
