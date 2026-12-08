using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace NightShiftJanitor.Rendering
{
    /// <summary>
    /// Indoor darkness fog (Hidden/NightShiftJanitor/DarknessFog): distance sinks into near-black in a few dithered
    /// bands. Darkness follows each visible surface's lighting zone, so a switched-off corridor still fades into
    /// black when viewed from a lit room. Bright surfaces retain the flashlight and the glow of active lights.
    /// </summary>
    public sealed class DarknessFogRendererFeature : FullScreenPassRendererFeature
    {
        [Header("Dark (lamps off, breaker down)")]
        [SerializeField, Min(0f)] private float darkClearDistance = 1.5f;
        [SerializeField, Min(0.1f)] private float darkFullDistance = 14f;
        [Header("Lit corridor")]
        [SerializeField, Range(0f, 1f)] private float litStrength = 0.5f;
        [SerializeField, Min(0f)] private float litClearDistance = 14f;
        [SerializeField, Min(0.1f)] private float litFullDistance = 60f;
        [Header("Campus outdoors at night")]
        [SerializeField] private bool outdoorFog = true;
        [SerializeField, Min(0f)] private float outdoorClearDistance = 6f;
        [SerializeField, Min(0.1f)] private float outdoorFullDistance = 45f;
        [SerializeField, Range(0f, 1f)] private float outdoorStrength = 0.85f;
        [Header("Look")]
        [SerializeField] private Color darknessColor = new Color(0.004f, 0.005f, 0.008f, 1f);
        [SerializeField, Range(0.3f, 3f)] private float falloffCurve = 1.3f;
        [Tooltip("0 = smooth gradient (the darkness has no visible steps); 1-8 = stepped PSX bands.")]
        [SerializeField, Range(0, 8)] private int bands = 0;
        [Tooltip("Height of the dither grid; matches the game's low-resolution look.")]
        [SerializeField, Min(0f)] private float ditherGridHeight = 360f;
        [Tooltip("Scene luminance from which a lit surface starts to stay out of the darkness, and where it fully does.")]
        [SerializeField, Min(0f)] private float litProtectionFrom = 0.12f;
        [SerializeField, Min(0f)] private float litProtectionFull = 0.45f;
        [SerializeField, Range(0f, 1f)] private float litProtection = 0.85f;

        private static readonly int ColorId = Shader.PropertyToID("_FogColor");
        private static readonly int StartId = Shader.PropertyToID("_FogStart");
        private static readonly int EndId = Shader.PropertyToID("_FogEnd");
        private static readonly int CurveId = Shader.PropertyToID("_FogCurve");
        private static readonly int StrengthId = Shader.PropertyToID("_FogStrength");
        private static readonly int BandsId = Shader.PropertyToID("_FogBands");
        private static readonly int DitherHeightId = Shader.PropertyToID("_DitherHeight");
        private static readonly int LitLowId = Shader.PropertyToID("_LitLow");
        private static readonly int LitHighId = Shader.PropertyToID("_LitHigh");
        private static readonly int LitKeepId = Shader.PropertyToID("_LitKeep");
        private const int MaxZones = 24; // Matches MAX_FOG_ZONES in DarknessFog.shader.
        private readonly Vector4[] zoneCenters = new Vector4[MaxZones];
        private readonly Vector4[] zoneExtents = new Vector4[MaxZones];
        private static readonly int ZoneCountId = Shader.PropertyToID("_ZoneCount");
        private static readonly int ZoneCentersId = Shader.PropertyToID("_ZoneCenters");
        private static readonly int ZoneExtentsId = Shader.PropertyToID("_ZoneExtents");
        private static readonly int InteriorMinId = Shader.PropertyToID("_InteriorMin");
        private static readonly int InteriorMaxId = Shader.PropertyToID("_InteriorMax");
        private static readonly int DarknessId = Shader.PropertyToID("_CameraDarkness");
        private static readonly int BreakerId = Shader.PropertyToID("_BreakerCut");
        private static readonly int DarkDistancesId = Shader.PropertyToID("_DarkDistances");
        private static readonly int OutdoorFogId = Shader.PropertyToID("_OutdoorFog");

        public override void Create()
        {
            // After transparents (floor stains and decals fade too), before post-processing (bloom sees the result).
            // The guidance and dark-item outlines draw after post-processing, so they stay visible in the dark.
            injectionPoint = InjectionPoint.BeforeRenderingPostProcessing;
            requirements = ScriptableRenderPassInput.Depth;
            fetchColorBuffer = true;
            passIndex = 0;
            base.Create();
        }

        public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
        {
            Camera camera = renderingData.cameraData.camera;
            if (passMaterial == null || renderingData.cameraData.renderType == CameraRenderType.Overlay || camera == null)
                return;
            // Indoors (or close enough to see in): the interior fog. Out on the campus at night: the outdoor fog.
            bool interior = camera == LightingModeController.FogCamera;
            bool campus = outdoorFog && camera == LightingModeController.GameplayCamera && LightingModeController.IsNight;
            if (!interior && !campus) return;
            passMaterial.SetVector(OutdoorFogId, new Vector4(campus ? 1f : 0f, outdoorClearDistance,
                Mathf.Max(outdoorClearDistance + .1f, outdoorFullDistance), outdoorStrength));
            Bounds bounds = interior ? LightingModeController.FogWorldBounds : new Bounds(Vector3.one * -99999f, Vector3.zero);
            passMaterial.SetVector(InteriorMinId, bounds.min);
            passMaterial.SetVector(InteriorMaxId, bounds.max);
            passMaterial.SetFloat(DarknessId, Mathf.Clamp01(LightingModeController.IndoorDarkness));
            passMaterial.SetFloat(BreakerId, LightSwitchInteract.AnyBreakerCut ? 1f : 0f);
            passMaterial.SetVector(DarkDistancesId, new Vector4(darkClearDistance, Mathf.Max(darkClearDistance + .1f, darkFullDistance), 0f, 0f));
            passMaterial.SetInt(ZoneCountId, LightingModeController.CopyFogZones(zoneCenters, zoneExtents));
            passMaterial.SetVectorArray(ZoneCentersId, zoneCenters);
            passMaterial.SetVectorArray(ZoneExtentsId, zoneExtents);
            passMaterial.SetColor(ColorId, darknessColor);
            passMaterial.SetFloat(StartId, litClearDistance);
            passMaterial.SetFloat(EndId, Mathf.Max(litClearDistance + .1f, litFullDistance));
            passMaterial.SetFloat(CurveId, falloffCurve);
            passMaterial.SetFloat(StrengthId, litStrength);
            passMaterial.SetFloat(BandsId, bands);
            passMaterial.SetFloat(DitherHeightId, ditherGridHeight);
            passMaterial.SetFloat(LitLowId, litProtectionFrom);
            passMaterial.SetFloat(LitHighId, Mathf.Max(litProtectionFrom + 0.001f, litProtectionFull));
            passMaterial.SetFloat(LitKeepId, litProtection);
            base.AddRenderPasses(renderer, ref renderingData);
        }
    }
}
