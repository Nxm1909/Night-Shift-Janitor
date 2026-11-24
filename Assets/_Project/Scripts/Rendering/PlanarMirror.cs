using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Rendering
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class PlanarMirror : MonoBehaviour
    {
        [SerializeField] private Shader reflectionShader;
        [SerializeField] private Vector3 localNormal = Vector3.right;
        [SerializeField, Min(1f)] private float viewDistance = 16f;
        [SerializeField, Range(0.25f, 1f)] private float renderScale = 0.45f;
        [SerializeField, Range(5, 60)] private int reflectionFrameRate = 20;

        private const int MaxReflectionDimension = 768;

        private static readonly int ReflectionTexture = Shader.PropertyToID("_MirrorReflection");
        private readonly Plane[] _frustum = new Plane[6];
        private MeshRenderer _surface;
        private Material[] _originalMaterials;
        private Material[] _reflectionMaterials;
        private bool _materialApplied;
        private Material _material;
        private Camera _reflectionCamera;
        private RenderTexture _texture;
        private Camera _viewer;
        private double _nextReflectionTime;

        private void Awake()
        {
            _surface = GetComponent<MeshRenderer>();
            _originalMaterials = _surface.sharedMaterials;
        }

        private void LateUpdate()
        {
            if (reflectionShader == null || GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset)
                return;

            if (_viewer == null || !_viewer.isActiveAndEnabled)
            {
                _viewer = Camera.main;
                _nextReflectionTime = 0;
            }
            if (_viewer == null || !_viewer.isActiveAndEnabled) return;

            double now = Time.unscaledTimeAsDouble;
            if (now < _nextReflectionTime) return;

            Vector3 position = _surface.bounds.center;
            Vector3 normal = transform.TransformDirection(localNormal).normalized;
            Vector3 toViewer = _viewer.transform.position - position;
            if (Vector3.Dot(toViewer, normal) <= 0f || toViewer.sqrMagnitude > viewDistance * viewDistance)
                return;

            GeometryUtility.CalculateFrustumPlanes(_viewer, _frustum);
            if (!GeometryUtility.TestPlanesAABB(_frustum, _surface.bounds)) return;

            PrepareReflectionCamera();
            RenderReflection(position, normal);
            _nextReflectionTime = now + 1.0 / Mathf.Max(1, reflectionFrameRate);
        }

        private void PrepareReflectionCamera()
        {
            if (_reflectionCamera == null)
            {
                var cameraObject = new GameObject("Restroom mirror camera") { hideFlags = HideFlags.HideAndDontSave };
                _reflectionCamera = cameraObject.AddComponent<Camera>();
                _reflectionCamera.enabled = false;
                var cameraData = _reflectionCamera.GetUniversalAdditionalCameraData();
                cameraData.renderPostProcessing = false;
                // The mirror reuses scene lighting without drawing a second set of shadow maps.
                cameraData.renderShadows = false;
            }

            int longestSide = Mathf.Max(_viewer.pixelWidth, _viewer.pixelHeight);
            float scale = Mathf.Min(renderScale, (float)MaxReflectionDimension / Mathf.Max(1, longestSide));
            int width = Mathf.Max(32, Mathf.RoundToInt(_viewer.pixelWidth * scale));
            int height = Mathf.Max(32, Mathf.RoundToInt(_viewer.pixelHeight * scale));
            if (_texture == null || _texture.width != width || _texture.height != height)
            {
                if (_texture != null) Destroy(_texture);
                _texture = new RenderTexture(width, height, 24, RenderTextureFormat.DefaultHDR)
                {
                    name = "Restroom mirror reflection",
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp
                };
            }

            if (_material == null)
            {
                _material = new Material(reflectionShader) { hideFlags = HideFlags.HideAndDontSave };
                _reflectionMaterials = new Material[_originalMaterials.Length];
                System.Array.Fill(_reflectionMaterials, _material);
            }
            _material.SetTexture(ReflectionTexture, _texture);
        }

        private void RenderReflection(Vector3 position, Vector3 normal)
        {
            _reflectionCamera.CopyFrom(_viewer);
            _reflectionCamera.enabled = false;
            _reflectionCamera.cameraType = CameraType.Reflection;
            // The reflected camera sits behind the mirror, outside the viewer's occlusion cells.
            _reflectionCamera.useOcclusionCulling = false;
            _reflectionCamera.targetTexture = _texture;
            int bodyLayer = LayerMask.NameToLayer("FirstPersonBody");
            if (bodyLayer >= 0) _reflectionCamera.cullingMask |= 1 << bodyLayer;
            _reflectionCamera.transform.SetPositionAndRotation(
                _viewer.transform.position - 2f * Vector3.Dot(_viewer.transform.position - position, normal) * normal,
                Quaternion.LookRotation(Vector3.Reflect(_viewer.transform.forward, normal),
                    Vector3.Reflect(_viewer.transform.up, normal)));

            Matrix4x4 reflection = Matrix4x4.identity;
            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 3; column++)
                    reflection[row, column] -= 2f * normal[row] * normal[column];
                reflection[row, 3] = 2f * Vector3.Dot(position, normal) * normal[row];
            }

            Matrix4x4 view = _viewer.worldToCameraMatrix * reflection;
            _reflectionCamera.worldToCameraMatrix = view;
            float distance = -Vector3.Dot(position + normal * 0.015f, normal);
            Vector4 clipPlane = view.inverse.transpose * new Vector4(normal.x, normal.y, normal.z, distance);
            _reflectionCamera.projectionMatrix = _viewer.projectionMatrix;
            _reflectionCamera.projectionMatrix = _reflectionCamera.CalculateObliqueMatrix(clipPlane);
            _reflectionCamera.cullingMatrix = _reflectionCamera.projectionMatrix * view;

            bool cullingInverted = GL.invertCulling;
            bool surfaceHidden = _surface.forceRenderingOff;
            try
            {
                _surface.forceRenderingOff = true;
                GL.invertCulling = !cullingInverted;
                RenderPipeline.SubmitRenderRequest(_reflectionCamera,
                    new UniversalRenderPipeline.SingleCameraRequest { destination = _texture });
                if (!_materialApplied)
                {
                    _surface.sharedMaterials = _reflectionMaterials;
                    _materialApplied = true;
                }
            }
            finally
            {
                GL.invertCulling = cullingInverted;
                _surface.forceRenderingOff = surfaceHidden;
            }
        }

        private void OnDisable()
        {
            if (_surface != null && _materialApplied) _surface.sharedMaterials = _originalMaterials;
            _materialApplied = false;
            if (_reflectionCamera != null) Destroy(_reflectionCamera.gameObject);
            if (_texture != null) Destroy(_texture);
            if (_material != null) Destroy(_material);
            _reflectionCamera = null;
            _texture = null;
            _material = null;
            _reflectionMaterials = null;
            _nextReflectionTime = 0;
        }
    }
}
