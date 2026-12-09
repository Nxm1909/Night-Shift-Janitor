using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using System.Collections.Generic;

namespace NightShiftJanitor.UI
{
    internal sealed class DisplayCurvature : MonoBehaviour
    {
        internal const string PreferenceKey = "NSJ.Settings.CrtCurvature";
        internal const float Default = 35f;
        /// <summary>The curvature in effect (0 while a low graphics setting switches the CRT pass off).</summary>
        internal static float Current { get; private set; }
        /// <summary>The player's own setting (Settings &gt; Display), kept while the effect is forced off.</summary>
        internal static float UserValue { get; private set; }
        private static bool _forcedOff;

        /// <summary>
        /// Mobile low graphics: no CRT pass and no camera-space UI composition (one full-screen pass and a whole
        /// extra UI camera less per frame). The player's setting comes back when this is cleared.
        /// </summary>
        internal static bool ForcedOff
        {
            get => _forcedOff;
            set { _forcedOff = value; Apply(); }
        }
        private static Rect _displayViewport;

        private static readonly int ShaderProperty = Shader.PropertyToID("_JanitorCrtCurvature");
        private static readonly int CursorProperty = Shader.PropertyToID("_JanitorCrtCursor");
        private readonly Dictionary<Canvas, float> _canvases = new();
        private readonly List<Canvas> _removedCanvases = new();
        private readonly Dictionary<GameObject, int> _uiLayers = new();
        private readonly List<Graphic> _graphics = new();
        private readonly List<GameObject> _removedGraphics = new();
        private readonly Dictionary<InputAction, InputBinding[]> _pointerBindings = new();
        private Texture2D _transparentCursor;
        private Camera _uiCamera;
        private Camera _stackOwner;
        private int _stackOwnerMask;
        private bool _usingShaderCursor;
        private int _canvasFrame = -1;

        internal static float Strength => Current * .00110f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void RegisterPointerProcessor()
        {
            InputSystem.RegisterProcessor<CrtPointerProcessor>("janitorCrtPointer");
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize()
        {
            Set(PlayerPrefs.GetFloat(PreferenceKey, Default));
            var root = new GameObject("CRT Display", typeof(DisplayCurvature));
            DontDestroyOnLoad(root);
        }

        internal static void Set(float value)
        {
            UserValue = Mathf.Clamp(value, 0f, 100f);
            Apply();
        }

        private static void Apply()
        {
            Current = _forcedOff ? 0f : UserValue;
            Shader.SetGlobalFloat(ShaderProperty, Strength);
        }

        internal static Vector2 MapPointer(Vector2 position)
        {
            Vector2 size = _displayViewport.size;
            if (Current <= 0f || size.x <= 0f || size.y <= 0f || !_displayViewport.Contains(position)) return position;
            position -= _displayViewport.position;
            Vector2 point = new Vector2(position.x / size.x, position.y / size.y) * 2f - Vector2.one;
            // Match CrtGeometry.hlsl so the visible button and its click area stay aligned.
            float xSquared = point.x * point.x;
            float ySquared = point.y * point.y;
            point.x *= EdgeFillingScale(xSquared, ySquared);
            point.y *= EdgeFillingScale(ySquared, xSquared);
            return _displayViewport.position + Vector2.Scale((point + Vector2.one) * .5f, size);
        }

        private static float EdgeFillingScale(float squared, float crossSquared)
        {
            float crossBend = 1.38f * crossSquared;
            float bend = crossBend + .38f * squared;
            float perimeterBend = crossBend + .38f;
            return 1f + Strength * (bend - perimeterBend * squared * Mathf.Sqrt(squared));
        }

        private void OnEnable() => RenderPipelineManager.beginContextRendering += PrepareFrame;

        private void OnDisable()
        {
            RenderPipelineManager.beginContextRendering -= PrepareFrame;
            RestoreCanvases();
            SetShaderCursor(false);
            foreach (var entry in _pointerBindings)
                for (int i = 0; i < entry.Value.Length; i++) entry.Key.ApplyBindingOverride(i, entry.Value[i]);
            _pointerBindings.Clear();
            if (_transparentCursor != null) Destroy(_transparentCursor);
        }

        private void PrepareFrame(ScriptableRenderContext context, List<Camera> cameras)
        {
            Camera display = null;
            foreach (var camera in cameras)
            {
                if (camera.cameraType != CameraType.Game || camera.targetTexture != null || camera.targetDisplay != 0) continue;
                if (camera.TryGetComponent(out UniversalAdditionalCameraData data) && data.renderType == CameraRenderType.Overlay) continue;
                if (display == null || camera.depth > display.depth) display = camera;
            }
            if (display == null) return;

            _displayViewport = display.pixelRect;
            ConfigurePointer();
            if (Current > 0f && _canvasFrame != Time.frameCount)
            {
                _canvasFrame = Time.frameCount;
                ComposeUiWithCamera(PrepareUiCamera(display));
            }
            else if (Current <= 0f)
                RestoreCanvases();

            bool cursorVisible = Current > 0f && Cursor.visible && Cursor.lockState != CursorLockMode.Locked && Mouse.current != null;
            // Keep the OS arrow hidden during gameplay too: the Editor briefly frees a locked cursor on Escape.
            SetShaderCursor(cursorVisible || Cursor.lockState == CursorLockMode.Locked);
            Vector2 position = cursorVisible ? Mouse.current.position.ReadValue() : Vector2.zero;
            position -= _displayViewport.position;
            Shader.SetGlobalVector(CursorProperty, new Vector4(position.x / Mathf.Max(1f, _displayViewport.width),
                position.y / Mathf.Max(1f, _displayViewport.height), cursorVisible ? 1f : 0f, 0f));
        }

        private void ConfigurePointer()
        {
            if (EventSystem.current == null ||
                EventSystem.current.currentInputModule is not InputSystemUIInputModule module) return;
            InputAction action = module.point?.action;
            if (action == null || _pointerBindings.ContainsKey(action)) return;

            var bindings = new InputBinding[action.bindings.Count];
            for (int i = 0; i < bindings.Length; i++) bindings[i] = action.bindings[i];
            _pointerBindings.Add(action, bindings);
            for (int i = 0; i < bindings.Length; i++)
            {
                InputBinding binding = bindings[i];
                string current = binding.effectiveProcessors;
                binding.overrideProcessors = string.IsNullOrEmpty(current) ? "janitorCrtPointer" : current + ",janitorCrtPointer";
                action.ApplyBindingOverride(i, binding);
            }
        }

        private Camera PrepareUiCamera(Camera display)
        {
            int uiLayer = LayerMask.NameToLayer("CrtScreenUI");
            UniversalAdditionalCameraData baseData = display.GetUniversalAdditionalCameraData();
            if (uiLayer < 0 || baseData.cameraStack == null) return display;

            if (_uiCamera == null)
            {
                var root = new GameObject("CRT UI Camera", typeof(Camera), typeof(UniversalAdditionalCameraData));
                root.transform.SetParent(transform, false);
                _uiCamera = root.GetComponent<Camera>();
                _uiCamera.GetUniversalAdditionalCameraData().renderType = CameraRenderType.Overlay;
            }
            if (_stackOwner != display)
            {
                DetachUiCamera();
                _stackOwner = display;
                _stackOwnerMask = display.cullingMask;
                display.cullingMask &= ~(1 << uiLayer);
                baseData.cameraStack.Add(_uiCamera);
            }

            _uiCamera.cullingMask = 1 << uiLayer;
            _uiCamera.nearClipPlane = 0.05f;
            _uiCamera.farClipPlane = 10f;
            _uiCamera.rect = display.rect;
            _uiCamera.enabled = true;
            return _uiCamera;
        }

        private void ComposeUiWithCamera(Camera camera)
        {
            _removedCanvases.Clear();
            foreach (var entry in _canvases)
                if (entry.Key == null) _removedCanvases.Add(entry.Key);
            foreach (var removed in _removedCanvases) _canvases.Remove(removed);
            _removedGraphics.Clear();
            foreach (var entry in _uiLayers)
                if (entry.Key == null) _removedGraphics.Add(entry.Key);
            foreach (var removed in _removedGraphics) _uiLayers.Remove(removed);

            // Camera-space UI enters the same render target as the 3D picture before the CRT pass.
            foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            {
                if (!canvas.isRootCanvas || canvas.targetDisplay != 0 || canvas.TryGetComponent<UnwarpedScreenOverlay>(out _)) continue;
                if (canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                {
                    _canvases[canvas] = canvas.planeDistance;
                    canvas.worldCamera = camera;
                    canvas.planeDistance = camera == _uiCamera ? 1f : camera.nearClipPlane + .1f;
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                }
                else if (_canvases.ContainsKey(canvas) && canvas.worldCamera != camera)
                {
                    canvas.worldCamera = camera;
                    canvas.planeDistance = camera == _uiCamera ? 1f : camera.nearClipPlane + .1f;
                }
                if (camera == _uiCamera && _canvases.ContainsKey(canvas))
                {
                    int uiLayer = LayerMask.NameToLayer("CrtScreenUI");
                    if (_uiLayers.TryAdd(canvas.gameObject, canvas.gameObject.layer)) canvas.gameObject.layer = uiLayer;
                    canvas.GetComponentsInChildren(false, _graphics);
                    foreach (Graphic graphic in _graphics)
                    {
                        GameObject item = graphic.gameObject;
                        if (_uiLayers.TryAdd(item, item.layer)) item.layer = uiLayer;
                    }
                }
            }
        }

        private void DetachUiCamera()
        {
            if (_stackOwner != null)
            {
                _stackOwner.GetUniversalAdditionalCameraData().cameraStack?.Remove(_uiCamera);
                _stackOwner.cullingMask = _stackOwnerMask;
                _stackOwner = null;
            }
            if (_uiCamera != null) _uiCamera.enabled = false;
        }

        private void RestoreCanvases()
        {
            foreach (var entry in _canvases)
            {
                Canvas canvas = entry.Key;
                if (canvas == null) continue;
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.worldCamera = null;
                canvas.planeDistance = entry.Value;
            }
            _canvases.Clear();
            foreach (var entry in _uiLayers)
                if (entry.Key != null) entry.Key.layer = entry.Value;
            _uiLayers.Clear();
            DetachUiCamera();
        }

        private void SetShaderCursor(bool active)
        {
            if (_usingShaderCursor == active) return;
            _usingShaderCursor = active;
            if (!active)
            {
                Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
                return;
            }

            if (_transparentCursor == null)
            {
                _transparentCursor = new Texture2D(16, 16, TextureFormat.RGBA32, false);
                _transparentCursor.SetPixels32(new Color32[16 * 16]);
                _transparentCursor.Apply();
            }
            Cursor.SetCursor(_transparentCursor, Vector2.zero, CursorMode.Auto);
        }
    }

    internal sealed class CrtPointerProcessor : InputProcessor<Vector2>
    {
        public override Vector2 Process(Vector2 value, InputControl control) => DisplayCurvature.MapPointer(value);
    }
    internal sealed class UnwarpedScreenOverlay : MonoBehaviour { }

    internal static class DisplayVhs
    {
        internal const string PreferenceKey = "NSJ.Settings.VhsBoost";
        internal const float DefaultStrength = 60f;
        private static readonly int StrengthProperty = Shader.PropertyToID("_JanitorVhsStrength");
        private static float _strength = DefaultStrength;

        internal static float Strength
        {
            get => _strength;
            set
            {
                _strength = Mathf.Clamp(value, 0f, 100f);
                // Leave zero available for editor cameras rendered before the game initializes.
                Shader.SetGlobalFloat(StrengthProperty, 1f + _strength / 100f);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void LoadStrength() => Strength = PlayerPrefs.GetFloat(PreferenceKey, DefaultStrength);
    }
}
