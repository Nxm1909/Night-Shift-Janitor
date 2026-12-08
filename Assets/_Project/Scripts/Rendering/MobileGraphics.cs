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
    /// Mobile rendering: the "Mobile Game" quality level (Forward+ renderer with the same horror passes as PC, no
    /// SSAO), a graphics tier from Settings, dynamic resolution that holds the frame-rate target while keeping the
    /// picture as sharp as the GPU allows, distance culling of small props, and animator culling off screen.
    /// Nothing here runs on PC. In the Editor (touch simulation) the project assets are left untouched.
    /// </summary>
    public sealed class MobileGraphics : MonoBehaviour
    {
        public const string QualityLevelName = "Mobile Game";
        public const string DetailLayerName = "MobileDetail";

        /// <summary>Per tier: render scale range, main/extra shadow maps, cascades, soft shadows, cull distance scale.</summary>
        private struct Tier
        {
            public float MinScale, MaxScale, StartScale;
            public int MainShadow, ExtraShadow, Cascades;
            public bool ExtraShadows;
            public float CullScale;
        }

        private static readonly Tier[] Tiers =
        {
            // High: native-looking picture, every shadow as on PC.
            new Tier { MinScale = .7f, MaxScale = 1f, StartScale = .85f, MainShadow = 2048, ExtraShadow = 1024, Cascades = 2,
                ExtraShadows = true, CullScale = 1f },
            // Balanced: a little softer picture and shadows, same effects.
            new Tier { MinScale = .6f, MaxScale = .85f, StartScale = .75f, MainShadow = 1024, ExtraShadow = 1024, Cascades = 1,
                ExtraShadows = true, CullScale = .85f },
            // Battery saver: lower resolution, smallest shadow maps.
            new Tier { MinScale = .5f, MaxScale = .7f, StartScale = .6f, MainShadow = 1024, ExtraShadow = 512, Cascades = 1,
                ExtraShadows = false, CullScale = .7f },
        };

        // Small props fade into the fog long before these distances (metres).
        private const float DetailCullDistance = 32f, InteractableCullDistance = 60f;
        private const float DetailMaxSize = .8f;

        private static MobileGraphics _instance;
        private UniversalRenderPipelineAsset _asset;
        private Tier _tier;
        private float _scale;
        private float _overBudgetSeconds, _underBudgetSeconds, _nextProbeUp;
        private int _probeFailures;
        private readonly FrameTiming[] _timings = new FrameTiming[1];
        private int _detailLayer = -1, _interactableLayer = -1;
        private float[] _cullDistances;
        private readonly HashSet<int> _configuredCameras = new HashSet<int>();
        private float _nextLightScan;
        private readonly HashSet<int> _configuredLights = new HashSet<int>();

        /// <summary>Current render scale (for a debug overlay).</summary>
        public static float RenderScale => _instance != null ? _instance._scale : 1f;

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
            _interactableLayer = LayerMask.NameToLayer("Interactable");
            ApplyTier();
            GameSettings.DisplayChanged += ApplyTier;
            SceneManager.sceneLoaded += OnSceneLoaded;
            RenderPipelineManager.beginCameraRendering += OnBeginCamera;
            Application.lowMemory += OnLowMemory;
            PrepareScene();
        }

        private void OnDestroy()
        {
            GameSettings.DisplayChanged -= ApplyTier;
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

        // ---- Tier ----------------------------------------------------------------------------------------------

        private void ApplyTier()
        {
            _tier = Tiers[Mathf.Clamp(GameSettings.GraphicsTier, 0, Tiers.Length - 1)];
            _scale = _tier.StartScale;
            _overBudgetSeconds = _underBudgetSeconds = 0f;
            _probeFailures = 0;
            _nextProbeUp = Time.unscaledTime + 4f;
            BuildCullDistances();
            _configuredCameras.Clear();
            if (_asset == null) return;
            _asset.mainLightShadowmapResolution = _tier.MainShadow;
            _asset.shadowCascadeCount = _tier.Cascades;
            // Extra-light (flashlight) shadow support is fixed in the asset; the tier only sizes its atlas.
            _asset.additionalLightsShadowmapResolution = _tier.ExtraShadows ? _tier.ExtraShadow : 256;
            _asset.upscalingFilter = UpscalingFilterSelection.FSR;
            _asset.renderScale = _scale;
        }

        // ---- Dynamic resolution --------------------------------------------------------------------------------

        private void Update()
        {
            if (Time.unscaledTime >= _nextLightScan) ConfigureLights();
            if (_asset == null) return;
            float target = 1f / Mathf.Max(15, Application.targetFrameRate > 0 ? Application.targetFrameRate : 60);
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

            if (_overBudgetSeconds > 1.2f && _scale > _tier.MinScale + .001f)
            {
                SetScale(_scale - .05f);
                _overBudgetSeconds = 0f;
                if (!haveGpu) { _probeFailures++; _nextProbeUp = Time.unscaledTime + 6f * (1 + _probeFailures); }
            }
            else if (_scale < _tier.MaxScale - .001f)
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
            _scale = Mathf.Clamp(Mathf.Round(scale * 20f) / 20f, _tier.MinScale, _tier.MaxScale);
            if (_asset != null) _asset.renderScale = _scale;
        }

        // ---- Culling -------------------------------------------------------------------------------------------

        private void BuildCullDistances()
        {
            _cullDistances = new float[32];
            if (_detailLayer >= 0) _cullDistances[_detailLayer] = DetailCullDistance * _tier.CullScale;
            if (_interactableLayer >= 0) _cullDistances[_interactableLayer] = InteractableCullDistance * _tier.CullScale;
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera.cameraType != CameraType.Game || (camera.cullingMask & 1) == 0) return;
            if (!_configuredCameras.Add(camera.GetInstanceID())) return;
            if (_detailLayer >= 0) camera.cullingMask |= 1 << _detailLayer;
            camera.layerCullSpherical = true;
            camera.layerCullDistances = _cullDistances;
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
                    Vector3 size = renderer.bounds.size;
                    if (size.x > DetailMaxSize || size.y > DetailMaxSize || size.z > DetailMaxSize) continue;
                    if (renderer.GetComponentInParent<CharacterController>(true) != null) continue;   // the player
                    go.layer = _detailLayer;
                    moved++;
                }
                Debug.Log($"[MobileGraphics] {moved} small props cull beyond {DetailCullDistance * _tier.CullScale:0} m.");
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
