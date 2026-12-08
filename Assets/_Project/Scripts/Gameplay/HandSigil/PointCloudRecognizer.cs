using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.HandSigil
{
    public enum SigilShape { Circle, Square, Diamond, CirclePentagon }

    /// <summary>
    /// $P point-cloud recognizer (Vatavu, Anthony, Wobbrock, ICMI 2012; New BSD): strokes become one cloud of points,
    /// so stroke order and direction do not matter. Clouds are resampled, scaled per axis to a unit box and centred,
    /// but NOT rotated: the diamond is the square turned 45°, so orientation must count.
    /// Templates are generated from the shapes, no training.
    /// </summary>
    public static class PointCloudRecognizer
    {
        public const int SampleCount = 64;
        /// <summary>Accept a match up to this cloud distance. Measured: noisy correct drawings ≤ 2.2, scribbles ≥ 3.2, a
        /// triangle 3.3 (see PointCloudRecognizerTests).</summary>
        public const float DefaultMaxDistance = 2.6f;

        static Dictionary<SigilShape, Vector2[]> _templates;

        public readonly struct Match
        {
            public readonly SigilShape Shape;
            public readonly float Distance;
            public readonly bool Valid;
            public Match(SigilShape shape, float distance, bool valid) { Shape = shape; Distance = distance; Valid = valid; }
        }

        /// <summary>Tilt tolerated by the matcher: a hand never draws level, but it must stay well under the 45° between
        /// the square and the diamond.</summary>
        public const float MaxTiltDegrees = 12f;
        const float TiltStepDegrees = 4f;

        /// <summary>
        /// Closest template; Valid is false for too little ink. Point clouds cannot tell the circle from the ringed
        /// pentagon (the pentagon's edges stay within 0.19 radius of the ring), so between those two the strokes decide:
        /// a second stroke with pentagon corners makes it the ringed pentagon.
        /// </summary>
        public static Match Recognize(IReadOnlyList<IReadOnlyList<Vector2>> strokes)
        {
            if (strokes == null || Normalize(strokes) == null) return new Match(SigilShape.Circle, float.PositiveInfinity, false);
            var distances = new Dictionary<SigilShape, float>();
            foreach (var shape in Templates.Keys) distances[shape] = float.PositiveInfinity;
            Vector2 pivot = Centroid(strokes);
            for (float tilt = -MaxTiltDegrees; tilt <= MaxTiltDegrees + 0.01f; tilt += TiltStepDegrees)
            {
                bool level = Mathf.Abs(tilt) < 0.01f;
                Vector2[] cloud = Normalize(level ? strokes : Rotate(strokes, pivot, tilt));
                foreach (var pair in Templates)
                {
                    // Round shapes do not change with tilt. Trying tilts on them would let a turned square (whose box
                    // rescale makes it an octagon) pass for a circle, so only the angular shapes get the tilt search.
                    if (!level && (pair.Key == SigilShape.Circle || pair.Key == SigilShape.CirclePentagon)) continue;
                    distances[pair.Key] = Mathf.Min(distances[pair.Key], CloudDistance(cloud, pair.Value));
                }
            }

            var best = SigilShape.Circle;
            foreach (var pair in distances) if (pair.Value < distances[best]) best = pair.Key;
            if (best == SigilShape.Circle || best == SigilShape.CirclePentagon)
                best = HasPentagonStroke(strokes) ? SigilShape.CirclePentagon : SigilShape.Circle;
            return new Match(best, distances[best], true);
        }

        /// <summary>
        /// At least two strokes, one of them closed with 3 to 8 sharp corners (a hand-drawn pentagon). A ring has no
        /// corners, and the pieces of a circle drawn in two strokes are open arcs.
        /// </summary>
        static bool HasPentagonStroke(IReadOnlyList<IReadOnlyList<Vector2>> strokes)
        {
            if (CountStrokes(strokes) < 2) return false;
            foreach (var stroke in strokes)
            {
                int corners = CountCorners(stroke, out bool closed);
                if (closed && corners >= 3 && corners <= 8) return true;
            }
            return false;
        }

        const float CornerDegrees = 35f;

        public static int CountCorners(IReadOnlyList<Vector2> stroke) => CountCorners(stroke, out _);

        /// <summary>Sharp turns (over 35° across ±2 resampled points, closed strokes wrap around).</summary>
        public static int CountCorners(IReadOnlyList<Vector2> stroke, out bool closed)
        {
            const int n = 40, k = 2;
            closed = false;
            if (stroke == null || stroke.Count < 3) return 0;
            // Resample by arc length only: angles do not depend on scale, and a per-axis stretch would bend them.
            float length = 0f;
            for (int i = 1; i < stroke.Count; i++) length += Vector2.Distance(stroke[i - 1], stroke[i]);
            if (length <= 1e-6f) return 0;
            var q = new Vector2[n];
            int segment = 1;
            float walked = 0f;
            for (int i = 0; i < n; i++)
            {
                float target = length * i / (n - 1);
                while (segment < stroke.Count - 1 && walked + Vector2.Distance(stroke[segment - 1], stroke[segment]) < target)
                {
                    walked += Vector2.Distance(stroke[segment - 1], stroke[segment]);
                    segment++;
                }
                float d = Vector2.Distance(stroke[segment - 1], stroke[segment]);
                q[i] = Vector2.Lerp(stroke[segment - 1], stroke[segment], d > 1e-6f ? Mathf.Clamp01((target - walked) / d) : 0f);
            }
            var s = new Vector2[n];
            for (int i = 0; i < n; i++) s[i] = (q[Mathf.Max(0, i - 1)] + q[i] + q[Mathf.Min(n - 1, i + 1)]) / 3f;
            float perimeter = 0f;
            for (int i = 1; i < n; i++) perimeter += Vector2.Distance(s[i - 1], s[i]);
            closed = Vector2.Distance(s[0], s[n - 1]) < 0.15f * perimeter;
            int m = closed ? n - 1 : n;   // a closed stroke repeats its first point at the end
            var turn = new float[m];
            for (int i = 0; i < m; i++)
            {
                int a = i - k, b = i + k;
                if (!closed && (a < 0 || b >= m)) continue;
                Vector2 before = s[i] - s[(a % m + m) % m], after = s[(b % m + m) % m] - s[i];
                if (before.sqrMagnitude < 1e-8f || after.sqrMagnitude < 1e-8f) continue;
                turn[i] = Vector2.Angle(before, after);
            }
            int corners = 0;
            for (int i = 0; i < m; i++)
            {
                if (turn[i] < CornerDegrees) continue;
                bool peak = true;
                for (int j = 1; j <= k && peak; j++)
                {
                    int left = closed ? (i - j + m) % m : i - j, right = closed ? (i + j) % m : i + j;
                    if (left >= 0 && turn[left] > turn[i]) peak = false;
                    if (right < m && (turn[right] > turn[i] || (turn[right] == turn[i] && j == 1))) peak = false;
                }
                if (peak) corners++;
            }
            return corners;
        }

        static Vector2 Centroid(IReadOnlyList<IReadOnlyList<Vector2>> strokes)
        {
            Vector2 sum = Vector2.zero;
            int count = 0;
            foreach (var stroke in strokes)
                if (stroke != null)
                    foreach (var p in stroke) { sum += p; count++; }
            return count > 0 ? sum / count : Vector2.zero;
        }

        static IReadOnlyList<IReadOnlyList<Vector2>> Rotate(IReadOnlyList<IReadOnlyList<Vector2>> strokes, Vector2 pivot, float degrees)
        {
            float r = degrees * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
            var result = new List<IReadOnlyList<Vector2>>(strokes.Count);
            foreach (var stroke in strokes)
            {
                var rotated = new List<Vector2>(stroke?.Count ?? 0);
                if (stroke != null)
                    foreach (var p in stroke)
                    {
                        Vector2 d = p - pivot;
                        rotated.Add(pivot + new Vector2(d.x * c - d.y * s, d.x * s + d.y * c));
                    }
                result.Add(rotated);
            }
            return result;
        }

        /// <summary>
        /// Cloud distance from the drawing to one sigil's template (same tilt search as <see cref="Recognize"/>), for a
        /// live closeness read-out while drawing; infinity for too little ink.
        /// </summary>
        public static float DistanceTo(IReadOnlyList<IReadOnlyList<Vector2>> strokes, SigilShape target)
        {
            if (strokes == null || Normalize(strokes) == null || !Templates.TryGetValue(target, out Vector2[] template))
                return float.PositiveInfinity;
            bool round = target == SigilShape.Circle || target == SigilShape.CirclePentagon;
            Vector2 pivot = Centroid(strokes);
            float best = float.PositiveInfinity;
            for (float tilt = -MaxTiltDegrees; tilt <= MaxTiltDegrees + 0.01f; tilt += TiltStepDegrees)
            {
                bool level = Mathf.Abs(tilt) < 0.01f;
                if (!level && round) continue;
                best = Mathf.Min(best, CloudDistance(Normalize(level ? strokes : Rotate(strokes, pivot, tilt)), template));
            }
            return best;
        }

        /// <summary>True when the drawing is recognised as <paramref name="target"/> within <paramref name="maxDistance"/>.</summary>
        public static bool Matches(IReadOnlyList<IReadOnlyList<Vector2>> strokes, SigilShape target, float maxDistance = DefaultMaxDistance)
        {
            Match match = Recognize(strokes);
            return match.Valid && match.Shape == target && match.Distance <= maxDistance;
        }

        public static IReadOnlyList<IReadOnlyList<Vector2>> TemplateStrokes(SigilShape shape)
        {
            switch (shape)
            {
                case SigilShape.Circle: return new[] { Circle() };
                case SigilShape.Square: return new[] { Polygon(4, 45f) };
                case SigilShape.Diamond: return new[] { Polygon(4, 90f) };
                default: return new[] { Circle(), Polygon(5, 90f) };
            }
        }

        static Dictionary<SigilShape, Vector2[]> Templates
        {
            get
            {
                if (_templates != null) return _templates;
                _templates = new Dictionary<SigilShape, Vector2[]>();
                foreach (SigilShape shape in System.Enum.GetValues(typeof(SigilShape)))
                    _templates[shape] = Normalize(TemplateStrokes(shape));
                return _templates;
            }
        }

        static IReadOnlyList<Vector2> Circle()
        {
            var points = new List<Vector2>();
            for (int i = 0; i <= 64; i++)
            {
                float a = i / 64f * Mathf.PI * 2f;
                points.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)));
            }
            return points;
        }

        /// <summary>Closed regular polygon on the unit circle, first vertex at <paramref name="startDegrees"/> (y up).</summary>
        static IReadOnlyList<Vector2> Polygon(int sides, float startDegrees)
        {
            var points = new List<Vector2>();
            for (int i = 0; i <= sides; i++)
            {
                float a = (startDegrees + i * 360f / sides) * Mathf.Deg2Rad;
                points.Add(new Vector2(Mathf.Cos(a), Mathf.Sin(a)));
            }
            return points;
        }

        static int CountStrokes(IReadOnlyList<IReadOnlyList<Vector2>> strokes)
        {
            int count = 0;
            foreach (var stroke in strokes) if (stroke != null && stroke.Count > 1) count++;
            return count;
        }

        /// <summary>Resample to <see cref="SampleCount"/> points along all strokes, scale to a unit box, centre. Null if no ink.</summary>
        public static Vector2[] Normalize(IReadOnlyList<IReadOnlyList<Vector2>> strokes)
        {
            float length = 0f;
            foreach (var stroke in strokes)
                if (stroke != null)
                    for (int i = 1; i < stroke.Count; i++) length += Vector2.Distance(stroke[i - 1], stroke[i]);
            if (length <= 1e-5f) return null;

            float interval = length / (SampleCount - 1);
            var result = new List<Vector2>(SampleCount);
            float carried = 0f;
            foreach (var stroke in strokes)
            {
                if (stroke == null || stroke.Count < 2) continue;
                Vector2 previous = stroke[0];
                if (result.Count == 0) result.Add(previous);
                for (int i = 1; i < stroke.Count; i++)
                {
                    Vector2 next = stroke[i];
                    float d = Vector2.Distance(previous, next);
                    while (carried + d >= interval && d > 0f && result.Count < SampleCount)
                    {
                        float t = (interval - carried) / d;
                        previous = Vector2.Lerp(previous, next, t);
                        result.Add(previous);
                        d = Vector2.Distance(previous, next);
                        carried = 0f;
                    }
                    carried += d;
                    previous = next;
                }
            }
            var last = strokes[strokes.Count - 1];
            while (result.Count < SampleCount) result.Add(last != null && last.Count > 0 ? last[last.Count - 1] : result[result.Count - 1]);

            // Per-axis scale to a unit box (as $1 does): hand-drawn squares come out as rectangles and circles as ellipses.
            // Orientation survives, so the square and the diamond stay apart. A near-flat axis is not stretched.
            Vector2 min = result[0], max = result[0], centre = Vector2.zero;
            foreach (var p in result) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
            float longest = Mathf.Max(max.x - min.x, max.y - min.y, 1e-5f);
            var size = new Vector2(Mathf.Max(max.x - min.x, 0.3f * longest), Mathf.Max(max.y - min.y, 0.3f * longest));
            var cloud = new Vector2[SampleCount];
            for (int i = 0; i < SampleCount; i++) { cloud[i] = (result[i] - min) / size; centre += cloud[i]; }
            centre /= SampleCount;
            for (int i = 0; i < SampleCount; i++) cloud[i] -= centre;
            return cloud;
        }

        /// <summary>$P greedy cloud match, both directions, every sqrt(n)-th start point.</summary>
        public static float CloudDistance(Vector2[] a, Vector2[] b)
        {
            int n = a.Length;
            int step = Mathf.Max(1, Mathf.FloorToInt(Mathf.Sqrt(n)));
            float best = float.PositiveInfinity;
            for (int start = 0; start < n; start += step)
                best = Mathf.Min(best, Mathf.Min(Greedy(a, b, start), Greedy(b, a, start)));
            return best;
        }

        static float Greedy(Vector2[] a, Vector2[] b, int start)
        {
            int n = a.Length;
            var matched = new bool[n];
            float sum = 0f;
            int i = start;
            do
            {
                int index = -1;
                float min = float.PositiveInfinity;
                for (int j = 0; j < n; j++)
                {
                    if (matched[j]) continue;
                    float d = Vector2.Distance(a[i], b[j]);
                    if (d < min) { min = d; index = j; }
                }
                matched[index] = true;
                float weight = 1f - ((i - start + n) % n) / (float)n;
                sum += weight * min;
                i = (i + 1) % n;
            } while (i != start);
            return sum;
        }
    }
}
