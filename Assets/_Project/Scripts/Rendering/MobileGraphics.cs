using System.Collections.Generic;
using NightShiftJanitor.Core;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.Rendering
{
    /// <summary>
    /// Mobile rendering: the "Mobile Game" quality level (Forward+ renderer with the same horror passes as PC),
    /// the player's graphics settings (<see cref="GameGraphics"/>: render resolution, dynamic resolution, shadows,
    /// anti-aliasing, SSAO, VHS, detail distance, textures), distance culling of small props, and animator culling
    /// off screen.
    /// Nothing here runs on PC. In the Editor (touch simulation) the project assets are left untouched.
    /// </summary>
    public sealed class MobileGraphics : MonoBehaviour
    {
        public const string QualityLevelName = "Mobile Game";
        public const string DetailLayerName = "MobileDetail";

        private const float DetailMaxSize = .8f;

        private static MobileGraphics _instance;
        private UniversalRenderPipelineAsset _asset;
        private float _scale, _minScale = 1f, _maxScale = 1f;
        private bool _dynamic;
        private bool _arMode;
        private AntialiasingMode _antiAliasing;
        private float _overBudgetSeconds, _underBudgetSeconds, _nextProbeUp;
        private int _probeFailures;
        private readonly FrameTiming[] _timings = new FrameTiming[1];
        private int _detailLayer = -1;
        private float[] _cullDistances;
        private readonly HashSet<int> _configuredCameras = new HashSet<int>();
        private float _nextLightScan;
        private readonly HashSet<int> _configuredLights = new HashSet<int>();

        // ---- Diagnostics (Settings > Display > Graphics: hold the title) --------------------------------------------

        private readonly Dictionary<int, bool> _postProcessingDefault = new Dictionary<int, bool>();
        private readonly Dictionary<int, bool> _hdrDefault = new Dictionary<int, bool>();
        private Volume _bloomOff;

        /// <summary>A top-priority global volume that zeroes bloom (URP then skips its passes) while HDR/bloom is off.</summary>
        private void CreateBloomOverride()
        {
            var go = new GameObject("Mobile Bloom Off");
            go.transform.SetParent(transform, false);
            _bloomOff = go.AddComponent<Volume>();
            _bloomOff.isGlobal = true;
            _bloomOff.priority = 10000f;
            _bloomOff.profile = ScriptableObject.CreateInstance<VolumeProfile>();
            _bloomOff.profile.Add<Bloom>(true).intensity.Override(0f);
            _bloomOff.enabled = false;
        }
        public static bool DiagnosticStopNaN { get; private set; } = true;
        public static bool DiagnosticPostProcessing { get; private set; } = true;

        /// <summary>The renderer passes the diagnostics panel can switch off, by their names in the renderer asset.</summary>
        public static readonly string[] DiagnosticFeatures =
            { "Darkness Fog", "CRT Curvature", "VHSRendererFeature", "ScreenSpaceAmbientOcclusion", "Clear Through-Wall Guidance" };

        public static bool? FeatureActive(string name)
        {
            ScriptableRendererFeature feature = FindFeature(name);
            return feature != null ? feature.isActive : null;
        }

        public static void SetFeatureActive(string name, bool active) => FindFeature(name)?.SetActive(active);

        public static void SetStopNaN(bool on) { DiagnosticStopNaN = on; Reconfigure(); }
        public static void SetPostProcessing(bool on) { DiagnosticPostProcessing = on; Reconfigure(); }

        private static void Reconfigure()
        {
            if (_instance != null) _instance._configuredCameras.Clear();
        }

        private static ScriptableRendererFeature FindFeature(string name)
        {
            // Device only: in the Editor this would edit the project's renderer asset.
            if (_instance == null || _instance._asset == null) return null;
            foreach (ScriptableRendererData data in _instance._asset.rendererDataList)
            {
                if (data == null) continue;
                foreach (ScriptableRendererFeature feature in data.rendererFeatures)
                    if (feature != null && (feature.name == name || feature.GetType().Name == name)) return feature;
            }
            return null;
        }

        /// <summary>Current render scale (for a debug overlay).</summary>
        public static float RenderScale => _instance != null ? _instance._scale : 1f;

        /// <summary>
        /// While the AR minigame runs the camera picture is drawn at full resolution (the dynamic resolution would blur
        /// it); the game's scale comes back afterwards.
        /// </summary>
        public static void SetArMode(bool on)
        {
            if (_instance == null || _instance._arMode == on) return;
            _instance._arMode = on;
            if (_instance._asset == null) return;
            if (on)
            {
                _instance._asset.renderScale = 1f;
                _instance._asset.upscalingFilter = UpscalingFilterSelection.Auto;
            }
            else _instance.SetScale(_instance._scale);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Boot()
        {
            if (!MobilePlatform.IsMobile || _instance != null) return;
            if (!Application.isEditor) SelectQualityLevel();
            var root = new GameObject("Mobile Graphics");
            DontDestroyOnLoad(root);
            _instance = root.AddComponent<MobileGraphics>();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => _instance = null;

        private static void SelectQualityLevel()
        {
            string[] names = QualitySettings.names;
            for (int i = 0; i < names.Length; i++)
                if (names[i] == QualityLevelName)
                {
                    if (QualitySettings.GetQualityLevel() != i) QualitySettings.SetQualityLevel(i, true);
                    return;
                }
            Debug.LogWarning($"[MobileGraphics] Quality level '{QualityLevelName}' is missing; run Tools > Night Shift Janitor > Mobile > Setup Rendering.");
        }

        private void Awake()
        {
            // Only the device build edits the pipeline asset at runtime; in the Editor that would dirty the project.
            if (!Application.isEditor) _asset = QualitySettings.renderPipeline as UniversalRenderPipelineAsset ??
                                                GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            _detailLayer = LayerMask.NameToLayer(DetailLayerName);
            CreateBloomOverride();
            ApplyOptions();
            GameGraphics.Changed += ApplyOptions;
            GameSettings.DisplayChanged += ApplyFrameCap;   // the menu re-applies the player's cap
            SceneManager.sceneLoaded += OnSceneLoaded;
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            Application.lowMemory += OnLowMemory;
            PrepareScene();
        }

        private void OnDestroy()
        {
            GameGraphics.Changed -= ApplyOptions;
            GameSettings.DisplayChanged -= ApplyFrameCap;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
            Application.lowMemory -= OnLowMemory;
            if (_instance == this) _instance = null;
        }

        private static void OnLowMemory() => Resources.UnloadUnusedAssets();

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _configuredCameras.Clear();
            _configuredLights.Clear();
            PrepareScene();
        }

        // ---- Settings --------------------------------------------------------------------------------------------

        private static readonly int[] MainShadowSize = { 512, 1024, 1024, 2048, 2048 };
        private static readonly int[] ExtraShadowSize = { 256, 512, 1024, 1024, 2048 };
        private static readonly int[] Cascades = { 1, 1, 2, 2, 4 };
        private static readonly float[] ShadowDistance = { 0f, 12f, 15f, 20f, 20f };   // 0 = no shadows at all

        private void ApplyOptions()
        {
            _maxScale = GameGraphics.RenderScale;
            _dynamic = GameGraphics.DynamicResolution;
            // The floor is 40 %: on weak GPUs that is what holds 30 FPS in the heaviest rooms.
            _minScale = _dynamic ? Mathf.Max(.4f, _maxScale - .25f) : _maxScale;
            _scale = _maxScale;
            _overBudgetSeconds = _underBudgetSeconds = 0f;
            _probeFailures = 0;
            _nextProbeUp = Time.unscaledTime + 4f;
            _antiAliasing = GameGraphics.AntiAliasing switch
            {
                1 => AntialiasingMode.FastApproximateAntialiasing,
                2 => AntialiasingMode.SubpixelMorphologicalAntiAliasing,
                _ => AntialiasingMode.None,
            };
            BuildCullDistances();
            _configuredCameras.Clear();   // cameras pick up the new cull distances, anti-aliasing and HDR
            // CRT off: no CRT pass and no extra UI camera (the player's own curvature setting is kept).
            NightShiftJanitor.UI.DisplayCurvature.ForcedOff = !GameGraphics.ScreenCurvature;
            if (_bloomOff != null) _bloomOff.enabled = !GameGraphics.HdrBloom;
            ApplyFrameCap();
            if (_asset == null) return;

            int shadows = Mathf.Clamp(GameGraphics.ShadowLevel, 0, MainShadowSize.Length - 1);
            _asset.shadowDistance = ShadowDistance[shadows];
            _asset.mainLightShadowmapResolution = MainShadowSize[shadows];
            _asset.additionalLightsShadowmapResolution = ExtraShadowSize[shadows];
            _asset.shadowCascadeCount = Cascades[shadows];
            _asset.renderScale = _scale;
            _asset.upscalingFilter = UpscalerFor(_scale);
            foreach (ScriptableRendererData data in _asset.rendererDataList)
            {
                if (data == null) continue;
                foreach (ScriptableRendererFeature feature in data.rendererFeatures)
                {
                    if (feature == null) continue;
                    string type = feature.GetType().Name;
                    if (type == "ScreenSpaceAmbientOcclusion") feature.SetActive(GameGraphics.AmbientOcclusion);
                    else if (type == "VHSRendererFeature") feature.SetActive(GameGraphics.PostEffects);
                }
            }
            QualitySettings.globalTextureMipmapLimit = GameGraphics.TextureMipLimit;
        }

        // ---- Dynamic resolution --------------------------------------------------------------------------------

        private void Update()
        {
            if (Time.unscaledTime >= _nextLightScan) ConfigureLights();
            if (_asset == null || !_dynamic || _arMode) return;
            // Up to 90 FPS the resolution follows the cap; above that (120 / unlimited) picture quality wins.
            float target = 1f / (SteadyThirty ? 30 : Mathf.Clamp(Application.targetFrameRate > 0 ? Application.targetFrameRate : 60, 15, 90));
            float dt = Time.unscaledDeltaTime;
            if (dt <= 0f || dt > .5f) return;   // loading hitch or app resumed

            // The GPU time tells how close to the budget the frame really is even when it is capped by the target.
            FrameTimingManager.CaptureFrameTimings();
            float busy = dt;
            bool haveGpu = FrameTimingManager.GetLatestTimings(1, _timings) > 0 && _timings[0].gpuFrameTime > 0.0;
            if (haveGpu) busy = (float)System.Math.Max(_timings[0].gpuFrameTime, _timings[0].cpuMainThreadFrameTime) / 1000f;

            if (busy > target * 1.08f) { _overBudgetSeconds += dt; _underBudgetSeconds = 0f; }
            else if (busy < target * .78f) { _underBudgetSeconds += dt; _overBudgetSeconds = 0f; }
            else { _overBudgetSeconds = Mathf.Max(0f, _overBudgetSeconds - dt); _underBudgetSeconds = 0f; }

            if (_overBudgetSeconds > 1.2f && _scale > _minScale + .001f)
            {
                SetScale(_scale - .05f);
                _overBudgetSeconds = 0f;
                if (!haveGpu) { _probeFailures++; _nextProbeUp = Time.unscaledTime + 6f * (1 + _probeFailures); }
            }
            else if (_scale < _maxScale - .001f)
            {
                // With GPU timings: step up once there is clear headroom. Without: probe up now and then.
                bool up = haveGpu ? _underBudgetSeconds > 3f : Time.unscaledTime >= _nextProbeUp && _overBudgetSeconds <= 0f;
                if (up)
                {
                    SetScale(_scale + .05f);
                    _underBudgetSeconds = 0f;
                    _nextProbeUp = Time.unscaledTime + 8f;
                }
            }
        }

        private void SetScale(float scale)
        {
            _scale = Mathf.Clamp(Mathf.Round(scale * 20f) / 20f, _minScale, _maxScale);
            if (_asset == null) return;
            _asset.renderScale = _scale;
            _asset.upscalingFilter = UpscalerFor(_scale);
        }

        /// <summary>
        /// FSR (two extra passes at the panel's full resolution) only pays off from 70 % up; below that, on the weak
        /// GPUs that run such scales, the plain bilinear upscale folded into the final blit is the faster choice.
        /// </summary>
        private UpscalingFilterSelection UpscalerFor(float scale) =>
            scale >= .999f && !_dynamic ? UpscalingFilterSelection.Auto
            : scale >= .7f ? UpscalingFilterSelection.FSR : UpscalingFilterSelection.Linear;

        /// <summary>
        /// Very low = a steady 30 FPS: the frame cap drops to 30 (smooth pacing, cooler phone) and the dynamic
        /// resolution aims for it. Other presets keep the player's cap.
        /// </summary>
        private static bool SteadyThirty => GameGraphics.Preset == GameGraphics.VeryLow;

        private static void ApplyFrameCap()
        {
            // Very low holds an even 30 (no 30/45/60 judder, less heat); other levels use the player's cap.
            int cap = GameSettings.MobileFrameTarget;
            Application.targetFrameRate = SteadyThirty ? Mathf.Min(cap, 30) : cap;
        }

        // ---- Culling -------------------------------------------------------------------------------------------

        private void BuildCullDistances()
        {
            _cullDistances = new float[32];
            float distance = GameGraphics.DetailDistance;
            if (distance <= 0f) return;   // Max: every prop drawn, like PC
            if (_detailLayer >= 0) _cullDistances[_detailLayer] = distance;
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera.cameraType != CameraType.Game || (camera.cullingMask & 1) == 0) return;
            if (!_configuredCameras.Add(camera.GetInstanceID())) return;
            if (_detailLayer >= 0) camera.cullingMask |= 1 << _detailLayer;
            camera.layerCullSpherical = true;
            camera.layerCullDistances = _cullDistances;
            if (camera.TryGetComponent(out UniversalAdditionalCameraData data) && data.renderType == CameraRenderType.Base)
            {
                data.antialiasing = _antiAliasing;
                // A NaN/Inf pixel from half-precision maths must not be smeared into blocks by bloom (no bloom: no pass).
                data.stopNaN = DiagnosticStopNaN && GameGraphics.HdrBloom;
                // HDR off: an 8-bit colour buffer, half the memory traffic of every pass on bandwidth-starved GPUs.
                _hdrDefault.TryAdd(camera.GetInstanceID(), camera.allowHDR);
                camera.allowHDR = GameGraphics.HdrBloom && _hdrDefault[camera.GetInstanceID()];
                _postProcessingDefault.TryAdd(camera.GetInstanceID(), data.renderPostProcessing);
                data.renderPostProcessing = DiagnosticPostProcessing && _postProcessingDefault[camera.GetInstanceID()];
            }
        }

        /// <summary>
        /// Small, collider-free props on the Default layer move to the MobileDetail layer so the camera can drop them
        /// at a distance. Physics, interaction rays and the through-wall guidance are untouched (no colliders move,
        /// the guidance draws its renderers explicitly).
        /// </summary>
        private void PrepareScene()
        {
            if (_detailLayer >= 0)
            {
                int moved = 0;
                foreach (MeshRenderer renderer in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    GameObject go = renderer.gameObject;
                    if (go.layer != 0 || go.TryGetComponent<Collider>(out _)) continue;
                    // Measure the mesh itself: renderer.bounds is empty for renderers that are switched off when the
                    // scene loads, which once put whole walls and floors on this layer and culled them by distance.
                    // Static-batched renderers share a combined mesh whose size says nothing about them: left alone.
                    if (renderer.isPartOfStaticBatch || !go.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) continue;
                    Vector3 scale = go.transform.lossyScale;
                    Vector3 size = Vector3.Scale(filter.sharedMesh.bounds.size, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
                    if (size.x > DetailMaxSize || size.y > DetailMaxSize || size.z > DetailMaxSize) continue;
                    if (renderer.GetComponentInParent<CharacterController>(true) != null) continue;   // the player
                    go.layer = _detailLayer;
                    moved++;
                }
                Debug.Log($"[MobileGraphics] {moved} small props on the distance-culled detail layer.");
            }

            // Animators of props and NPCs stop writing bones off screen. Characters that hunt the player keep animating
            // (their AI may read bone positions).
            foreach (Animator animator in FindObjectsByType<Animator>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (animator.cullingMode != AnimatorCullingMode.AlwaysAnimate) continue;
                if (animator.GetComponentInParent<NavMeshAgent>(true) != null || animator.GetComponentInChildren<NavMeshAgent>(true) != null) continue;
                if (animator.GetComponentInParent<CharacterController>(true) != null) continue;
                animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            }
            ConfigureLights();
        }

        /// <summary>Lights that reach the Default layer also light the props moved to the detail layer.</summary>
        private void ConfigureLights()
        {
            _nextLightScan = Time.unscaledTime + 2f;
            if (_detailLayer < 0) return;
            int bit = 1 << _detailLayer;
            foreach (Light light in FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!_configuredLights.Add(light.GetInstanceID())) continue;
                if ((light.cullingMask & 1) != 0) light.cullingMask |= bit;
            }
        }
    }
}
