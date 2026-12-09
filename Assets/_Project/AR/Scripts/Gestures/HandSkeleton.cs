using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.AR.Gestures
{
    /// <summary>
    /// The 21-joint hand drawing shared by the PC hand-sigil panel and the AR app: glowing bones (white) and joints
    /// (red glow, white core), the wrist and fingertips a little larger. Points are normalised 0..1, x right, y up.
    /// </summary>
    public static class HandSkeleton
    {
        /// <summary>MediaPipe's hand: the four fingers and the thumb from the wrist, and the palm across the knuckles.</summary>
        public static readonly int[][] Bones =
        {
            new[] { 0, 1, 2, 3, 4 }, new[] { 0, 5, 6, 7, 8 }, new[] { 9, 10, 11, 12 },
            new[] { 13, 14, 15, 16 }, new[] { 0, 17, 18, 19, 20 }, new[] { 5, 9, 13, 17 }
        };
        public static readonly int[] Tips = { 4, 8, 12, 16, 20 };

        public static SoftLineLayer BonesLayer(RawImage image) =>
            new SoftLineLayer(image, 7f, 2.2f, new Color(1f, 1f, 1f, 0.3f), new Color(0.95f, 0.95f, 0.93f, 0.85f));

        public static SoftLineLayer JointsLayer(RawImage image) =>
            new SoftLineLayer(image, 13f, 6.5f, new Color(0.93f, 0.28f, 0.23f, 0.6f), new Color(1f, 0.97f, 0.93f, 1f));

        public static void Draw(SoftLineLayer bones, SoftLineLayer joints, Vector2[] points)
        {
            foreach (var bone in Bones)
                for (int k = 1; k < bone.Length; k++) bones.Segment(points[bone[k - 1]], points[bone[k]]);
            for (int i = 0; i < points.Length; i++) joints.Dot(points[i], i == 0 ? 1.5f : 1f);
            foreach (int tip in Tips) joints.Dot(points[tip], 1.35f);
        }
    }
}
