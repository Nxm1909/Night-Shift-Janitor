using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// Where the chibi can really walk on a placed mini map, measured from the map's own colliders in map space (so it
    /// works for every area, tilted or turned, on the QR code or on a table):
    /// - a cell is floor when a ray coming down from just above the chibi's head first meets the map at floor level
    ///   (not a wall top, a desk, or nothing at all outside the building);
    /// - two neighbouring floor cells are connected when nothing stands between them at the chibi's body height;
    /// - only the connected region around the chibi's start is kept.
    /// Trash outside that region is moved to the nearest reachable cell, and the chibi cannot leave it.
    /// </summary>
    public sealed class ArWalkGrid
    {
        public readonly Rect Area;
        public readonly float Cell;
        public int ReachableCount { get; private set; }
        public int FloorCount { get; private set; }
        public Vector3 Start { get; private set; }

        readonly int _nx, _nz;
        readonly bool[] _reachable;

        ArWalkGrid(Rect area, float cell)
        {
            Area = area;
            Cell = cell;
            _nx = Mathf.Max(1, Mathf.CeilToInt(area.width / cell));
            _nz = Mathf.Max(1, Mathf.CeilToInt(area.height / cell));
            _reachable = new bool[_nx * _nz];
        }

        /// <param name="mapRoot">transform whose local space is the area's map space (floor at y = 0)</param>
        /// <param name="colliders">the map's colliders only</param>
        /// <param name="area">walkable XZ rectangle in map space</param>
        /// <param name="bodyHeight">chibi height in map metres</param>
        /// <param name="start">preferred start in map space</param>
        public static ArWalkGrid Build(Transform mapRoot, IReadOnlyList<Collider> colliders, Rect area, float cell,
            float bodyHeight, Vector3 start, float floorTolerance = 0.6f)
        {
            var grid = new ArWalkGrid(area, cell);
            Physics.SyncTransforms();
            // single-sided wall meshes must still block the way, whichever side the ray comes from
            bool backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            try { grid.Fill(mapRoot, colliders, bodyHeight, start, floorTolerance); }
            finally { Physics.queriesHitBackfaces = backfaces; }
            return grid;
        }

        void Fill(Transform mapRoot, IReadOnlyList<Collider> colliders, float bodyHeight, Vector3 start, float floorTolerance)
        {
            var grid = this;
            int n = grid._nx * grid._nz;
            var floor = new bool[n];
            float top = bodyHeight * 0.9f;
            for (int iz = 0; iz < grid._nz; iz++)
            for (int ix = 0; ix < grid._nx; ix++)
            {
                Vector3 centre = grid.CellCentre(ix, iz);
                Vector3 from = mapRoot.TransformPoint(new Vector3(centre.x, top, centre.z));
                Vector3 to = mapRoot.TransformPoint(new Vector3(centre.x, -floorTolerance * 2f, centre.z));
                if (!FirstHit(colliders, from, to, out Vector3 hit)) continue;
                float y = mapRoot.InverseTransformPoint(hit).y;
                if (Mathf.Abs(y) <= floorTolerance) floor[ix + iz * grid._nx] = true;
            }
            grid.FloorCount = 0;
            foreach (bool f in floor) if (f) grid.FloorCount++;

            // connected regions of floor cells
            var region = new int[n];
            for (int i = 0; i < n; i++) region[i] = -1;
            var sizes = new List<int>();
            var queue = new Queue<int>();
            float body = bodyHeight * 0.35f;
            for (int seed = 0; seed < n; seed++)
            {
                if (!floor[seed] || region[seed] >= 0) continue;
                int id = sizes.Count, size = 0;
                region[seed] = id;
                queue.Enqueue(seed);
                while (queue.Count > 0)
                {
                    int c = queue.Dequeue();
                    size++;
                    int cx = c % grid._nx, cz = c / grid._nx;
                    for (int k = 0; k < 4; k++)
                    {
                        int nxCell = cx + (k == 0 ? 1 : k == 1 ? -1 : 0), nzCell = cz + (k == 2 ? 1 : k == 3 ? -1 : 0);
                        if (nxCell < 0 || nzCell < 0 || nxCell >= grid._nx || nzCell >= grid._nz) continue;
                        int nb = nxCell + nzCell * grid._nx;
                        if (!floor[nb] || region[nb] >= 0) continue;
                        Vector3 a = grid.CellCentre(cx, cz), b = grid.CellCentre(nxCell, nzCell);
                        a.y = b.y = body;
                        if (FirstHit(colliders, mapRoot.TransformPoint(a), mapRoot.TransformPoint(b), out _)) continue;
                        region[nb] = id;
                        queue.Enqueue(nb);
                    }
                }
                sizes.Add(size);
            }
            if (sizes.Count == 0)
            {
                grid.Start = start;
                return;
            }

            // the start's region, unless it is a small pocket compared with the main floor
            int largest = 0;
            for (int i = 1; i < sizes.Count; i++) if (sizes[i] > sizes[largest]) largest = i;
            int chosen = largest;
            int startCell = grid.CellIndex(start);
            if (startCell >= 0 && region[startCell] >= 0 && sizes[region[startCell]] >= sizes[largest] / 4) chosen = region[startCell];
            for (int i = 0; i < n; i++)
                if (region[i] == chosen)
                {
                    grid._reachable[i] = true;
                    grid.ReachableCount++;
                }
            grid.Start = grid.CanStand(start) ? new Vector3(start.x, 0f, start.z) : grid.Nearest(start, null, 0f);
        }

        /// <summary>The cell at this map-space point is part of the reachable floor.</summary>
        public bool CanStand(Vector3 local)
        {
            int i = CellIndex(local);
            return i >= 0 && _reachable[i];
        }

        /// <summary>
        /// Reachable cell centre nearest to <paramref name="local"/>, at least <paramref name="spacing"/> from every
        /// point in <paramref name="taken"/> when possible.
        /// </summary>
        public Vector3 Nearest(Vector3 local, IReadOnlyList<Vector3> taken, float spacing)
        {
            Vector3 best = local, fallback = local;
            float bestDistance = float.MaxValue, fallbackDistance = float.MaxValue;
            for (int iz = 0; iz < _nz; iz++)
            for (int ix = 0; ix < _nx; ix++)
            {
                if (!_reachable[ix + iz * _nx]) continue;
                Vector3 c = CellCentre(ix, iz);
                float d = new Vector2(c.x - local.x, c.z - local.z).sqrMagnitude;
                if (d < fallbackDistance)
                {
                    fallbackDistance = d;
                    fallback = c;
                }
                if (d >= bestDistance || !FarFrom(c, taken, spacing)) continue;
                bestDistance = d;
                best = c;
            }
            return bestDistance < float.MaxValue ? best : fallback;
        }

        static bool FarFrom(Vector3 c, IReadOnlyList<Vector3> taken, float spacing)
        {
            if (taken == null) return true;
            foreach (var t in taken)
                if (new Vector2(c.x - t.x, c.z - t.z).sqrMagnitude < spacing * spacing) return false;
            return true;
        }

        Vector3 CellCentre(int ix, int iz) =>
            new Vector3(Area.xMin + (ix + 0.5f) * Cell, 0f, Area.yMin + (iz + 0.5f) * Cell);

        int CellIndex(Vector3 local)
        {
            int ix = Mathf.FloorToInt((local.x - Area.xMin) / Cell);
            int iz = Mathf.FloorToInt((local.z - Area.yMin) / Cell);
            if (ix < 0 || iz < 0 || ix >= _nx || iz >= _nz) return -1;
            return ix + iz * _nx;
        }

        /// <summary>Closest hit of the segment on the given colliders only (no layers needed, other scene colliders ignored).</summary>
        static bool FirstHit(IReadOnlyList<Collider> colliders, Vector3 from, Vector3 to, out Vector3 point)
        {
            point = default;
            Vector3 d = to - from;
            float length = d.magnitude;
            if (length < 1e-7f) return false;
            var ray = new Ray(from, d / length);
            float best = float.MaxValue;
            foreach (var collider in colliders)
            {
                if (collider == null || !collider.enabled || collider.isTrigger) continue;
                if (collider.Raycast(ray, out RaycastHit hit, length) && hit.distance < best)
                {
                    best = hit.distance;
                    point = hit.point;
                }
            }
            return best < float.MaxValue;
        }
    }
}
