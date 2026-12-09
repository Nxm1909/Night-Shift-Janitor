using UnityEngine;
using ZXing;
using ZXing.QrCode;

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// The QR code found in the mobile game, hidden on a real surface of the room (or floating, when ARCore found none).
    /// The phone cannot film its own screen, so this virtual copy is what the player looks for; "scanning" it means
    /// holding it in the frame, close enough and from the front. It glows (readable in a dark room) and stutters like a
    /// bad screen.
    /// </summary>
    public sealed class ArVirtualQr : MonoBehaviour
    {
        /// <summary>Side of the printed code, metres.</summary>
        public float Size { get; private set; }
        /// <summary>Direction the code faces (out of the surface).</summary>
        public Vector3 Normal => -transform.forward;
        public bool OnSurface { get; private set; }

        Renderer _code, _glow;
        Material _material;
        Texture2D _texture;
        float _phase;
        float _found = -1f;

        public static ArVirtualQr Create(string payload, Pose pose, float size, bool onSurface, Material codeMaterial, Material glowMaterial)
        {
            var go = new GameObject("Hidden QR code");
            go.transform.SetPositionAndRotation(pose.position, pose.rotation);
            var qr = go.AddComponent<ArVirtualQr>();
            qr.Size = size;
            qr.OnSurface = onSurface;
            qr.Build(payload, codeMaterial, glowMaterial);
            return qr;
        }

        /// <summary>Pose that shows a code facing <paramref name="normal"/> at <paramref name="position"/> (a Quad faces -Z).</summary>
        public static Pose Facing(Vector3 position, Vector3 normal, Vector3 viewer)
        {
            normal = normal.sqrMagnitude > 1e-6f ? normal.normalized : Vector3.up;
            // keep the code upright as seen by the player: its up follows the view direction on a floor, world up on a wall
            Vector3 up = Mathf.Abs(Vector3.Dot(normal, Vector3.up)) > 0.7f ? Vector3.ProjectOnPlane(position - viewer, normal) : Vector3.up;
            if (up.sqrMagnitude < 1e-6f) up = Vector3.forward;
            return new Pose(position + normal * 0.003f, Quaternion.LookRotation(-normal, up.normalized));
        }

        void Build(string payload, Material codeMaterial, Material glowMaterial)
        {
            transform.localScale = Vector3.one * Size;
            _texture = MakeTexture(payload);
            var code = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(code.GetComponent<Collider>());
            code.name = "Code";
            code.transform.SetParent(transform, false);
            _code = code.GetComponent<Renderer>();
            if (codeMaterial != null)
            {
                _material = new Material(codeMaterial);
                _material.SetTexture("_BaseMap", _texture);
                _material.SetTexture("_MainTex", _texture);
                _material.SetColor("_BaseColor", Color.white);
                _material.SetColor("_Color", Color.white);
                // glowing, so it can be read in a dark room
                _material.EnableKeyword("_EMISSION");
                _material.SetTexture("_EmissionMap", _texture);
                _material.SetColor("_EmissionColor", new Color(0.9f, 0.9f, 0.9f));
                _code.sharedMaterial = _material;
            }

            var glow = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(glow.GetComponent<Collider>());
            glow.name = "Glow";
            glow.transform.SetParent(transform, false);
            glow.transform.localPosition = new Vector3(0f, 0f, 0.002f);
            glow.transform.localScale = Vector3.one * 1.45f;
            _glow = glow.GetComponent<Renderer>();
            if (glowMaterial != null) _glow.sharedMaterial = glowMaterial;
            ArPrimitives.Tint(_glow, new Color(1f, 0.15f, 0.12f, 0.35f));
        }

        /// <summary>Corners for <see cref="QrTriangulator.MapPose"/>: the map grows out of the code like on the PC screen.</summary>
        public QrLocation Location() => new QrLocation(
            transform.TransformPoint(new Vector3(-0.5f, -0.5f, 0f)),
            transform.TransformPoint(new Vector3(-0.5f, 0.5f, 0f)),
            transform.TransformPoint(new Vector3(0.5f, 0.5f, 0f)));

        public void MarkFound() => _found = ArTime.Now;

        void Update()
        {
            _phase += ArTime.Delta;
            if (_found >= 0f)
            {
                float t = (ArTime.Now - _found) / 0.5f;
                ArPrimitives.Tint(_glow, new Color(0.3f, 1f, 0.55f, Mathf.Lerp(0.8f, 0f, t)));
                if (t >= 1f) gameObject.SetActive(false);
                return;
            }
            // a bad-screen stutter now and then, and a slow red pulse
            bool off = Mathf.PerlinNoise(_phase * 7f, 0.5f) < 0.18f;
            _code.enabled = !off;
            ArPrimitives.Tint(_glow, new Color(1f, 0.15f, 0.12f, 0.2f + 0.2f * (0.5f + 0.5f * Mathf.Sin(_phase * 3f))));
        }

        static Texture2D MakeTexture(string text)
        {
            var matrix = new QRCodeWriter().encode(string.IsNullOrEmpty(text) ? "nsj-ar" : text, BarcodeFormat.QR_CODE, 0, 0);
            int n = matrix.Width, margin = 2, size = n + margin * 2;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { name = "Hidden QR", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int mx = x - margin, my = n - 1 - (y - margin);
                bool dark = mx >= 0 && mx < n && my >= 0 && my < n && matrix[mx, my];
                pixels[y * size + x] = dark ? new Color32(0, 0, 0, 255) : new Color32(255, 255, 255, 255);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        void OnDestroy()
        {
            if (_material != null) Destroy(_material);
            if (_texture != null) Destroy(_texture);
        }
    }
}
