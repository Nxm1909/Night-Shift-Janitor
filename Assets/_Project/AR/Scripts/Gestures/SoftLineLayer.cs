using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.AR.Gestures
{
    /// <summary>
    /// Glowing lines rasterised on the CPU into a texture that a RawImage shows (the same path as the webcam picture):
    /// a wide soft outer glow and a thin bright core, as the maximum coverage per pixel so joints and overlaps stay even.
    /// Points are normalised 0..1 in the image (x right, y up); widths are UI units of the image's RectTransform.
    /// Only the touched area is cleared and recomposed, the texture is uploaded when something changed.
    /// </summary>
    public sealed class SoftLineLayer
    {
        const int TextureWidth = 640;

        readonly RawImage _image;
        readonly float _outerWidth, _innerWidth;
        readonly Color _glow, _core;
        Texture2D _texture;
        Color32[] _pixels;
        float[] _outer, _inner;
        int _w, _h;
        float _pixelsPerUnit = 1f;
        // Inclusive pixel bounds: everything drawn since the last Clear, and what changed since the last Flush.
        int _dx0, _dy0, _dx1, _dy1, _cx0, _cy0, _cx1, _cy1;
        bool _upload;

        /// <summary>The RawImage that shows the lines.</summary>
        public RawImage Image => _image;

        public SoftLineLayer(RawImage image, float outerWidth, float innerWidth, Color glow, Color core)
        {
            _image = image;
            _outerWidth = outerWidth;
            _innerWidth = innerWidth;
            _glow = glow;
            _core = core;
            _image.color = Color.white;
            _image.texture = null;
            _image.enabled = false;
            ResetDrawn();
            ResetChanged();
        }

        /// <summary>Matches the texture to the image's aspect and on-screen width. True when it was recreated (empty).</summary>
        public bool Prepare(float aspect, float rectWidth)
        {
            _pixelsPerUnit = rectWidth > 1f ? TextureWidth / rectWidth : 1f;
            int height = Mathf.Clamp(Mathf.RoundToInt(TextureWidth / Mathf.Max(0.1f, aspect)), 64, 1440);
            if (_texture != null && _h == height) return false;
            if (_texture != null) Object.Destroy(_texture);
            _w = TextureWidth;
            _h = height;
            _texture = new Texture2D(_w, _h, TextureFormat.RGBA32, false)
                { name = "HandSkeletonLines", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
            _pixels = new Color32[_w * _h];
            _outer = new float[_w * _h];
            _inner = new float[_w * _h];
            ResetDrawn();
            ResetChanged();
            _upload = true;
            _image.texture = _texture;
            _image.enabled = true;
            return true;
        }

        /// <summary>Erases everything drawn since the last clear.</summary>
        public void Clear()
        {
            if (_pixels == null || _dx0 > _dx1) return;
            for (int y = _dy0; y <= _dy1; y++)
            {
                int row = y * _w;
                for (int x = _dx0; x <= _dx1; x++)
                {
                    int i = row + x;
                    _pixels[i] = default;
                    _outer[i] = 0f;
                    _inner[i] = 0f;
                }
            }
            ResetDrawn();
            _upload = true;
        }

        public void Segment(Vector2 a, Vector2 b) => Raster(a, b, 1f);

        /// <summary>A round spot, <paramref name="scale"/> times the line width.</summary>
        public void Dot(Vector2 point, float scale) => Raster(point, point, scale);

        void Raster(Vector2 na, Vector2 nb, float widthScale)
        {
            if (_pixels == null || !Finite(na) || !Finite(nb)) return;
            var a = new Vector2(na.x * _w, na.y * _h);
            var b = new Vector2(nb.x * _w, nb.y * _h);
            float outer = Mathf.Max(1f, 0.5f * _outerWidth * _pixelsPerUnit * widthScale);
            float inner = Mathf.Max(0.75f, 0.5f * _innerWidth * _pixelsPerUnit * widthScale);
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - outer - 1f));
            int x1 = Mathf.Min(_w - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + outer + 1f));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - outer - 1f));
            int y1 = Mathf.Min(_h - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + outer + 1f));
            if (x0 > x1 || y0 > y1) return;

            Vector2 ab = b - a;
            float length2 = ab.sqrMagnitude;
            for (int y = y0; y <= y1; y++)
            {
                int row = y * _w;
                float py = y + 0.5f;
                for (int x = x0; x <= x1; x++)
                {
                    var p = new Vector2(x + 0.5f, py);
                    float t = length2 > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / length2) : 0f;
                    float d = (p - (a + ab * t)).magnitude;
                    if (d >= outer) continue;
                    int i = row + x;
                    float glow = Mathf.Sqrt(1f - d / outer);
                    if (glow > _outer[i]) _outer[i] = glow;
                    float core = Mathf.Clamp01(inner - d + 0.5f);   // 1 px anti-aliased edge
                    if (core > _inner[i]) _inner[i] = core;
                }
            }
            _dx0 = Mathf.Min(_dx0, x0); _dy0 = Mathf.Min(_dy0, y0); _dx1 = Mathf.Max(_dx1, x1); _dy1 = Mathf.Max(_dy1, y1);
            _cx0 = Mathf.Min(_cx0, x0); _cy0 = Mathf.Min(_cy0, y0); _cx1 = Mathf.Max(_cx1, x1); _cy1 = Mathf.Max(_cy1, y1);
        }

        /// <summary>Composes the changed area (core over glow) and uploads the texture if anything changed.</summary>
        public void Flush()
        {
            if (_pixels == null) return;
            if (_cx0 <= _cx1)
            {
                for (int y = _cy0; y <= _cy1; y++)
                {
                    int row = y * _w;
                    for (int x = _cx0; x <= _cx1; x++)
                    {
                        int i = row + x;
                        float glowAlpha = _glow.a * _outer[i];
                        float coreAlpha = _core.a * _inner[i];
                        float alpha = coreAlpha + glowAlpha * (1f - coreAlpha);
                        if (alpha <= 0.002f)
                        {
                            _pixels[i] = default;
                            continue;
                        }
                        float glowPart = glowAlpha * (1f - coreAlpha);
                        _pixels[i] = new Color32(
                            Byte((_core.r * coreAlpha + _glow.r * glowPart) / alpha),
                            Byte((_core.g * coreAlpha + _glow.g * glowPart) / alpha),
                            Byte((_core.b * coreAlpha + _glow.b * glowPart) / alpha),
                            Byte(alpha));
                    }
                }
                ResetChanged();
                _upload = true;
            }
            if (!_upload) return;
            _texture.SetPixels32(_pixels);
            _texture.Apply(false);
            _upload = false;
        }

        public void Dispose()
        {
            if (_texture != null) Object.Destroy(_texture);
            _texture = null;
            _pixels = null;
        }

        void ResetDrawn()
        {
            _dx0 = _dy0 = int.MaxValue;
            _dx1 = _dy1 = int.MinValue;
        }

        void ResetChanged()
        {
            _cx0 = _cy0 = int.MaxValue;
            _cx1 = _cy1 = int.MinValue;
        }

        static byte Byte(float value) => (byte)(Mathf.Clamp01(value) * 255f + 0.5f);
        static bool Finite(Vector2 v) => !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsInfinity(v.x) && !float.IsInfinity(v.y);
    }
}
