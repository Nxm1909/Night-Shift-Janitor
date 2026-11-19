using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.AR
{
    /// <summary>One decode of the QR code: camera pose and the three finder-pattern centres as rays in world space.</summary>
    public readonly struct QrSighting
    {
        public readonly Vector3 Origin;
        /// <summary>World directions towards the finder centres, ZXing order: bottom-left, top-left, top-right.</summary>
        public readonly Vector3[] Directions;

        public QrSighting(Vector3 origin, Vector3[] directions)
        {
            Origin = origin;
            Directions = directions;
        }

        /// <summary>
        /// Ray through a CPU-image pixel (x right, y down, the space of the ARCore intrinsics) for a camera whose
        /// image x/y match the camera transform's right/down.
        /// </summary>
        public static Vector3 RayDirection(Vector2 pixel, Vector2 focalLength, Vector2 principalPoint, Quaternion cameraRotation)
        {
            var local = new Vector3((pixel.x - principalPoint.x) / focalLength.x, -(pixel.y - principalPoint.y) / focalLength.y, 1f);
            return (cameraRotation * local).normalized;
        }
    }

    /// <summary>Where the QR code is in the world, from <see cref="QrTriangulator"/>.</summary>
    public readonly struct QrLocation
    {
        public readonly Vector3 BottomLeft, TopLeft, TopRight;

        public QrLocation(Vector3 bottomLeft, Vector3 topLeft, Vector3 topRight)
        {
            BottomLeft = bottomLeft;
            TopLeft = topLeft;
            TopRight = topRight;
        }

        public Vector3 Centre => (BottomLeft + TopRight) * 0.5f;
        /// <summary>Distance between finder centres (about 80 % of the printed code's side).</summary>
        public float Width => Vector3.Distance(TopLeft, TopRight);
        /// <summary>Unit normal of the code's plane, pointing towards <paramref name="viewer"/>.</summary>
        public Vector3 NormalTowards(Vector3 viewer)
        {
            var n = Vector3.Cross(TopRight - TopLeft, BottomLeft - TopLeft).normalized;
            return Vector3.Dot(n, viewer - Centre) >= 0f ? n : -n;
        }
        /// <summary>Lowest world height of the code (its four corners, finder centres pushed out to the edge).</summary>
        public float LowestY(float edgeFactor = 1.27f)
        {
            Vector3 c = Centre;
            Vector3 bottomRight = BottomLeft + TopRight - TopLeft;
            float lowest = float.MaxValue;
            foreach (var p in new[] { BottomLeft, TopLeft, TopRight, bottomRight })
                lowest = Mathf.Min(lowest, (c + (p - c) * edgeFactor).y);
            return lowest;
        }
    }

    /// <summary>
    /// Locates a QR code in 3D from several decodes while the device moves a little: each finder-pattern centre is the
    /// least-squares meeting point of its rays (sum of (I - d dᵀ) p = sum of (I - d dᵀ) o). Needs enough viewing angle
    /// between the rays (parallax) and rays that agree, otherwise it keeps waiting for more sightings.
    /// Used because the code is shown on a monitor (no reliable AR plane) and its content changes every shift (no
    /// fixed reference image).
    /// </summary>
    public sealed class QrTriangulator
    {
        public int MinSightings = 4;
        public float MinSpreadDegrees = 3f;
        /// <summary>Largest RMS distance (m) between a solved point and its rays.</summary>
        public float MaxRms = 0.012f;
        public int MaxSightings = 40;

        readonly List<QrSighting> _sightings = new List<QrSighting>();

        public int Count => _sightings.Count;
        /// <summary>Largest angle between two rays to the top-left finder, in degrees (progress for the UI).</summary>
        public float SpreadDegrees { get; private set; }
        public float LastRms { get; private set; }

        public void Clear()
        {
            _sightings.Clear();
            SpreadDegrees = 0f;
            LastRms = 0f;
        }

        public void Add(QrSighting sighting)
        {
            if (sighting.Directions == null || sighting.Directions.Length < 3) return;
            _sightings.Add(sighting);
            if (_sightings.Count > MaxSightings) _sightings.RemoveAt(0);
            SpreadDegrees = Spread(1);
        }

        public bool TrySolve(out QrLocation location)
        {
            location = default;
            if (_sightings.Count < MinSightings || SpreadDegrees < MinSpreadDegrees) return false;
            var points = new Vector3[3];
            float worst = 0f;
            for (int k = 0; k < 3; k++)
            {
                if (!Intersect(k, out points[k], out float rms)) return false;
                worst = Mathf.Max(worst, rms);
            }
            LastRms = worst;
            if (worst > MaxRms) return false;
            // every point must lie in front of the cameras
            foreach (var s in _sightings)
                for (int k = 0; k < 3; k++)
                    if (Vector3.Dot(points[k] - s.Origin, s.Directions[k]) <= 0f) return false;
            location = new QrLocation(points[0], points[1], points[2]);
            return location.Width > 0.01f;
        }

        float Spread(int k)
        {
            float best = 0f;
            for (int i = 0; i < _sightings.Count; i++)
                for (int j = i + 1; j < _sightings.Count; j++)
                    best = Mathf.Max(best, Vector3.Angle(_sightings[i].Directions[k], _sightings[j].Directions[k]));
            return best;
        }

        bool Intersect(int k, out Vector3 point, out float rms)
        {
            double a00 = 0, a01 = 0, a02 = 0, a11 = 0, a12 = 0, a22 = 0, b0 = 0, b1 = 0, b2 = 0;
            foreach (var s in _sightings)
            {
                Vector3 d = s.Directions[k], o = s.Origin;
                double m00 = 1 - d.x * d.x, m01 = -d.x * d.y, m02 = -d.x * d.z;
                double m11 = 1 - d.y * d.y, m12 = -d.y * d.z, m22 = 1 - d.z * d.z;
                a00 += m00; a01 += m01; a02 += m02; a11 += m11; a12 += m12; a22 += m22;
                b0 += m00 * o.x + m01 * o.y + m02 * o.z;
                b1 += m01 * o.x + m11 * o.y + m12 * o.z;
                b2 += m02 * o.x + m12 * o.y + m22 * o.z;
            }
            // symmetric 3x3 solve (Cramer)
            double det = a00 * (a11 * a22 - a12 * a12) - a01 * (a01 * a22 - a12 * a02) + a02 * (a01 * a12 - a11 * a02);
            point = default;
            rms = float.MaxValue;
            if (System.Math.Abs(det) < 1e-12) return false;
            double x = (b0 * (a11 * a22 - a12 * a12) - a01 * (b1 * a22 - a12 * b2) + a02 * (b1 * a12 - a11 * b2)) / det;
            double y = (a00 * (b1 * a22 - a12 * b2) - b0 * (a01 * a22 - a12 * a02) + a02 * (a01 * b2 - b1 * a02)) / det;
            double z = (a00 * (a11 * b2 - b1 * a12) - a01 * (a01 * b2 - b1 * a02) + b0 * (a01 * a12 - a11 * a02)) / det;
            point = new Vector3((float)x, (float)y, (float)z);
            double sum = 0;
            foreach (var s in _sightings)
            {
                Vector3 v = point - s.Origin;
                Vector3 d = s.Directions[k];
                sum += (v - Vector3.Dot(v, d) * d).sqrMagnitude;
            }
            rms = (float)System.Math.Sqrt(sum / _sightings.Count);
            return true;
        }

        /// <summary>
        /// Pose for a level map next to the code. Upright code (a monitor): the map sticks out of the screen towards the
        /// viewer like a shelf, its back edge under the code's lower edge, its +Z pointing into the screen. Code lying flat:
        /// the map is centred on it, +Z pointing away from the viewer.
        /// </summary>
        public static Pose MapPose(QrLocation qr, Vector3 viewer, float mapDepth)
        {
            Vector3 normal = qr.NormalTowards(viewer);
            if (Mathf.Abs(normal.y) < 0.7f)
            {
                Vector3 outward = Vector3.ProjectOnPlane(normal, Vector3.up).normalized;
                Vector3 centre = qr.Centre + outward * (mapDepth * 0.5f + 0.01f);
                centre.y = qr.LowestY();
                return new Pose(centre, Quaternion.LookRotation(-outward, Vector3.up));
            }
            Vector3 away = Vector3.ProjectOnPlane(qr.Centre - viewer, Vector3.up);
            var rotation = away.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(away.normalized, Vector3.up) : Quaternion.identity;
            return new Pose(qr.Centre, rotation);
        }
    }
}
