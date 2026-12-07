using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Gameplay.HandSigil
{
    /// <summary>
    /// Tells whether a decal can really be seen from the front: renders a small picture from where a player would stand,
    /// once with the decal and once without, and compares them. This catches every way a decal can vanish, including the
    /// ones physics cannot see: behind a wall mesh that has no collider, inside a wall, facing the wrong way, covered by
    /// a prop. Both pictures are taken in the same frame with the same fill light, so animated screen effects cancel out.
    /// </summary>
    public sealed class SigilVisibilityProbe : IDisposable
    {
        const int Size = 128;
        const float ChangedThreshold = 0.07f;   // per-pixel colour change (0..3 summed over RGB) that counts as a change

        GameObject _rig;
        Camera _camera;
        Light _light;
        RenderTexture _target;
        Texture2D _read;
        Color32[] _with, _without;

        /// <summary>Share of the decal area that changes when the decal is shown, minus the same share around it.</summary>
        public float LastScore { get; private set; }

        /// <param name="decal">The decal's renderer (switched off for the second picture).</param>
        /// <param name="surfacePoint">Centre of the decal.</param>
        /// <param name="eye">Where the picture is taken from (a player's eyes).</param>
        /// <param name="decalSize">Side of the decal in metres.</param>
        /// <param name="cullingMask">What the player's camera draws.</param>
        public bool Visible(Renderer decal, Vector3 surfacePoint, Vector3 eye, float decalSize, int cullingMask, float minimumScore)
        {
            LastScore = 0f;
            Vector3 look = surfacePoint - eye;
            float distance = look.magnitude;
            if (decal == null || distance < 0.05f) return false;
            Ensure();
            // The decal fills about the middle half of the picture.
            _camera.fieldOfView = 2f * Mathf.Atan(decalSize / distance) * Mathf.Rad2Deg;
            _camera.nearClipPlane = 0.03f;
            _camera.farClipPlane = distance + 2f;
            _camera.cullingMask = cullingMask;
            Vector3 up = Mathf.Abs(Vector3.Dot(look / distance, Vector3.up)) > 0.98f ? decal.transform.up : Vector3.up;
            _rig.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look, up));
            _light.range = distance + 1.5f;

            bool wasEnabled = decal.enabled;
            _rig.SetActive(true);
            _light.enabled = true;
            try
            {
                decal.enabled = true;
                if (!Render(_with)) return true;   // cannot render here: do not reject the spot for it
                decal.enabled = false;
                if (!Render(_without)) return true;
            }
            finally
            {
                decal.enabled = wasEnabled;
                _light.enabled = false;
                _rig.SetActive(false);
            }

            int centre = 0, centreChanged = 0, border = 0, borderChanged = 0;
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int i = y * Size + x;
                Color32 a = _with[i], b = _without[i];
                float change = (Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b)) / 255f;
                bool inside = x >= Size / 4 && x < Size * 3 / 4 && y >= Size / 4 && y < Size * 3 / 4;
                bool outside = x < Size / 8 || x >= Size * 7 / 8 || y < Size / 8 || y >= Size * 7 / 8;
                if (inside) { centre++; if (change > ChangedThreshold) centreChanged++; }
                else if (outside) { border++; if (change > ChangedThreshold) borderChanged++; }
            }
            LastScore = centreChanged / (float)Mathf.Max(1, centre) - borderChanged / (float)Mathf.Max(1, border);
            return LastScore >= minimumScore;
        }

        bool Render(Color32[] pixels)
        {
            var request = new RenderPipeline.StandardRequest { destination = _target };
            if (RenderPipeline.SupportsRenderRequest(_camera, request)) RenderPipeline.SubmitRenderRequest(_camera, request);
            else
            {
                _camera.targetTexture = _target;
                _camera.Render();
            }
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = _target;
            _read.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
            _read.Apply(false);
            RenderTexture.active = previous;
            Color32[] read = _read.GetPixels32();
            if (read.Length != pixels.Length) return false;
            Array.Copy(read, pixels, read.Length);
            return true;
        }

        void Ensure()
        {
            if (_rig != null) return;
            _rig = new GameObject("SigilVisibilityProbe") { hideFlags = HideFlags.HideAndDontSave };
            _rig.SetActive(false);
            _target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32)
                { name = "SigilVisibilityProbe", hideFlags = HideFlags.HideAndDontSave };
            _read = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            _with = new Color32[Size * Size];
            _without = new Color32[Size * Size];
            _camera = _rig.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Color.black;
            _camera.allowMSAA = false;
            _camera.allowHDR = false;
            _camera.targetTexture = _target;
            var data = _camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.antialiasing = AntialiasingMode.None;
            data.renderShadows = false;

            var lightObject = new GameObject("SigilVisibilityProbeLight") { hideFlags = HideFlags.HideAndDontSave };
            lightObject.transform.SetParent(_rig.transform, false);
            _light = lightObject.AddComponent<Light>();
            _light.type = LightType.Spot;
            _light.spotAngle = 70f;
            _light.innerSpotAngle = 40f;
            _light.intensity = 2.5f;
            _light.color = Color.white;
            _light.shadows = LightShadows.None;
            _light.enabled = false;
        }

        public void Dispose()
        {
            if (_target != null) _target.Release();
            Free(_target);
            Free(_read);
            Free(_rig);
            _target = null;
            _read = null;
            _rig = null;
        }

        /// <summary>Works in Edit mode too (the editor spot check).</summary>
        static void Free(UnityEngine.Object item)
        {
            if (item == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(item);
            else UnityEngine.Object.DestroyImmediate(item);
        }
    }
}
