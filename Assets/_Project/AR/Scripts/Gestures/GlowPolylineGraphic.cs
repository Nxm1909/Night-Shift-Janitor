using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.AR.Gestures
{
    /// <summary>
    /// Glowing lines in one UI draw call: every segment is drawn twice, a wide soft outer quad and a thin bright core,
    /// with a square cap at each point so joints stay closed. Points are normalised 0..1 in this RectTransform (y up).
    /// Used for the hand skeleton and the drawn sigil ink.
    /// </summary>
    public sealed class GlowPolylineGraphic : MaskableGraphic
    {
        public float OuterWidth = 12f;
        public float InnerWidth = 4f;
        public Color OuterColor = new Color(1f, 0.62f, 0.25f, 0.45f);
        public Color InnerColor = Color.white;

        static Texture2D _soft;

        /// <summary>Radial falloff: segments sample its middle column (soft edges across the line), caps the whole disc.</summary>
        public override Texture mainTexture
        {
            get
            {
                if (_soft != null) return _soft;
                const int size = 64;
                _soft = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f).magnitude / (size * 0.5f);
                    float a = Mathf.Clamp01(1f - d);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255f * Mathf.Sqrt(a)));
                }
                _soft.SetPixels32(pixels);
                _soft.Apply(false, true);
                return _soft;
            }
        }

        readonly List<List<Vector2>> _lines = new List<List<Vector2>>();
        readonly List<Vector2> _dots = new List<Vector2>();
        readonly List<float> _dotSizes = new List<float>();

        /// <summary>Starts a new frame of lines; add them with <see cref="AddLine"/> and <see cref="AddDot"/>.</summary>
        public void Clear()
        {
            foreach (var line in _lines) line.Clear();
            _used = 0;
            _dots.Clear();
            _dotSizes.Clear();
            SetVerticesDirty();
        }

        int _used;

        public List<Vector2> AddLine()
        {
            if (_used == _lines.Count) _lines.Add(new List<Vector2>());
            SetVerticesDirty();
            return _lines[_used++];
        }

        public void AddDot(Vector2 point, float size)
        {
            _dots.Add(point);
            _dotSizes.Add(size);
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect rect = rectTransform.rect;
            for (int pass = 0; pass < 2; pass++)
            {
                float width = pass == 0 ? OuterWidth : InnerWidth;
                Color32 tint = (pass == 0 ? OuterColor : InnerColor) * color;
                for (int l = 0; l < _used; l++)
                {
                    var line = _lines[l];
                    for (int i = 0; i < line.Count; i++)
                    {
                        Vector2 a = ToLocal(rect, line[i]);
                        Quad(vh, a, a, width, tint);   // joint / single point
                        if (i > 0) Quad(vh, ToLocal(rect, line[i - 1]), a, width, tint);
                    }
                }
                for (int d = 0; d < _dots.Count; d++)
                {
                    Vector2 p = ToLocal(rect, _dots[d]);
                    Quad(vh, p, p, _dotSizes[d] * (pass == 0 ? 1.8f : 1f), tint);
                }
            }
        }

        static Vector2 ToLocal(Rect rect, Vector2 n) => new Vector2(rect.xMin + n.x * rect.width, rect.yMin + n.y * rect.height);

        /// <summary>Quad around segment a-b of the given width (a square of that size when a == b).</summary>
        static void Quad(VertexHelper vh, Vector2 a, Vector2 b, float width, Color32 tint)
        {
            float half = 0.5f * width;
            Vector2 dir = b - a;
            Vector2 along = dir.sqrMagnitude > 1e-6f ? dir.normalized * half : new Vector2(half, 0f);
            Vector2 side = new Vector2(-along.y, along.x);
            bool cap = dir.sqrMagnitude <= 1e-6f;
            if (cap) { a -= along; b += along; }
            // Segments: u fixed at the centre column, v across the width. Caps: the full disc.
            float u0 = cap ? 0f : 0.5f, u1 = cap ? 1f : 0.5f;
            int start = vh.currentVertCount;
            vh.AddVert(a - side, tint, new Vector4(u0, 0f));
            vh.AddVert(a + side, tint, new Vector4(u0, 1f));
            vh.AddVert(b + side, tint, new Vector4(u1, 1f));
            vh.AddVert(b - side, tint, new Vector4(u1, 0f));
            vh.AddTriangle(start, start + 1, start + 2);
            vh.AddTriangle(start, start + 2, start + 3);
        }
    }
}
