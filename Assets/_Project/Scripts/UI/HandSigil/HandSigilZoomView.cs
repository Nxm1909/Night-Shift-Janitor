using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// A close-up of the sigil on the wall, rendered live from inside the game: a camera square in front of the decal
    /// with a small fill light that is switched on only while this camera renders (the player's view stays as dark as it
    /// was). The camera drifts very slightly, like a hand-held zoom. Only renders while the panel is open.
    /// </summary>
    internal sealed class HandSigilZoomView : System.IDisposable
    {
        const int Resolution = 640;
        const float FieldOfView = 30f;

        GameObject _rig;
        Camera _camera;
        Light _light;
        RenderTexture _texture;
        Transform _target;
        float _distance;
        bool _subscribed;

        public Texture Texture => _texture;

        /// <param name="wall">The sigil: position on the surface, +Z into it.</param>
        /// <param name="size">Side of the decal in metres.</param>
        /// <param name="reference">The player's camera (its layers, minus the player's own body).</param>
        public void Begin(Transform wall, float size, Camera reference)
        {
            if (wall == null) return;
            Ensure();
            _target = wall;
            // Frame the decal with a margin: half its side * 1.35 fills half the vertical field of view.
            _distance = size * 0.5f * 1.35f / Mathf.Tan(FieldOfView * 0.5f * Mathf.Deg2Rad);
            _camera.nearClipPlane = Mathf.Max(0.03f, _distance - 0.35f);   // never sees the player standing close
            _camera.farClipPlane = _distance + 3f;
            int mask = reference != null ? reference.cullingMask : ~0;
            int body = LayerMask.NameToLayer("FirstPersonBody");
            if (body >= 0) mask &= ~(1 << body);
            _camera.cullingMask = mask;
            _light.range = _distance + 1f;
            Place(Time.unscaledTime);
            _rig.SetActive(true);
            _camera.enabled = true;
            if (!_subscribed)
            {
                RenderPipelineManager.beginCameraRendering += OnBeginCamera;
                RenderPipelineManager.endCameraRendering += OnEndCamera;
                _subscribed = true;
            }
        }

        public void Tick(float time)
        {
            if (_target != null && _rig != null && _rig.activeSelf) Place(time);
        }

        public void End()
        {
            if (_subscribed)
            {
                RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
                RenderPipelineManager.endCameraRendering -= OnEndCamera;
                _subscribed = false;
            }
            if (_camera != null) _camera.enabled = false;
            if (_light != null) _light.enabled = false;
            if (_rig != null) _rig.SetActive(false);
            _target = null;
        }

        public void Dispose()
        {
            End();
            if (_texture != null)
            {
                _texture.Release();
                Object.Destroy(_texture);
            }
            if (_rig != null) Object.Destroy(_rig);
            _texture = null;
            _rig = null;
        }

        void Place(float time)
        {
            Vector3 into = _target.forward;
            Vector3 drift = _target.right * (Mathf.Sin(time * 0.53f) * 0.006f + Mathf.Sin(time * 1.37f) * 0.002f)
                          + _target.up * (Mathf.Sin(time * 0.71f + 1.3f) * 0.005f);
            _rig.transform.SetPositionAndRotation(_target.position - into * _distance + drift,
                Quaternion.LookRotation(into, _target.up));
        }

        void Ensure()
        {
            if (_rig != null) return;
            _rig = new GameObject("HandSigilZoomCamera") { hideFlags = HideFlags.DontSave };
            _rig.SetActive(false);
            _texture = new RenderTexture(Resolution, Resolution, 24) { name = "HandSigilZoom", hideFlags = HideFlags.DontSave };
            _camera = _rig.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.fieldOfView = FieldOfView;
            _camera.targetTexture = _texture;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Color.black;
            _camera.allowMSAA = false;
            _camera.depth = -50f;
            var data = _camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.None;
            data.renderShadows = false;

            var lightObject = new GameObject("HandSigilZoomLight") { hideFlags = HideFlags.DontSave };
            lightObject.transform.SetParent(_rig.transform, false);
            lightObject.transform.localPosition = new Vector3(0.05f, 0.08f, 0f);
            _light = lightObject.AddComponent<Light>();
            _light.type = LightType.Spot;
            _light.spotAngle = FieldOfView * 2.2f;
            _light.innerSpotAngle = FieldOfView;
            _light.intensity = 1.6f;
            _light.color = new Color(1f, 0.92f, 0.8f);
            _light.shadows = LightShadows.None;
            _light.enabled = false;
        }

        // The fill light exists only for the zoom camera: on right before it culls, off for every other camera.
        void OnBeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (_light != null) _light.enabled = camera == _camera;
        }

        void OnEndCamera(ScriptableRenderContext context, Camera camera)
        {
            if (_light != null && camera == _camera) _light.enabled = false;
        }
    }
}
