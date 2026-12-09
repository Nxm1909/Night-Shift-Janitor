using UnityEngine;
using UnityEngine.Rendering;
using NightShiftJanitor.Gameplay;

namespace NightShiftJanitor.Core
{
    /// <summary>Applies the destination's lighting before a teleported player is rendered.</summary>
    [DefaultExecutionOrder(-9000)]
    public sealed class LightingModeController : MonoBehaviour
    {
        [SerializeField] private Transform player;
        [SerializeField] private Camera gameplayCamera;
        [SerializeField] private SkyRenderer skyRenderer;
        [SerializeField] private Light sun;
        [SerializeField] private Transform indoorRoot;
        [SerializeField] private Transform[] outdoorRoots = System.Array.Empty<Transform>();
        [SerializeField] private Bounds indoorBounds = new Bounds(new Vector3(-580f, 9f, -210f), new Vector3(120f, 30f, 112f));
        [Header("Indoor visibility")]
        [Tooltip("Background illumination with nearby lights on. Keeps unlit parts of the room readable.")]
        [SerializeField] private Color indoorAmbient = new Color(0.15f, 0.15f, 0.17f, 1f);
        [Tooltip("Dark-room background illumination. Low enough to keep the room dark, without hiding the path and furniture.")]
        [SerializeField] private Color indoorAmbientOff = new Color(0.14f, 0.14f, 0.16f, 1f);
        [SerializeField, Min(0f)] private float ambientTransitionSeconds = 0.4f;
        [SerializeField, Range(0f, 1f)] private float indoorReflectionIntensity = 0.03f;
        [SerializeField, Min(20f)] private float indoorFarClip = 120f;

        private static LightingModeController instance;
        private bool initialized;
        private bool indoors;
        private bool indoorMapVisible;
        private float outdoorFarClip;
        private Cubemap neutralReflection;
        private Renderer[] playerRenderers;
        private Renderer[] indoorRenderers;
        private Light[] indoorLights;
        private LightSwitchInteract[] fogSwitches;
        private Bounds[] fogBounds;
        private readonly Light[] ambientCandidates = new Light[4];
        private readonly float[] candidateDistances = new float[4];
        private float ambientBlend = 1f, targetAmbientBlend = 1f, nextAmbientCheck;
        private bool ambientDirty = true;
        private Color CurrentIndoorAmbient => ambientBlend >= 1f ? indoorAmbient : ambientBlend <= 0f ? indoorAmbientOff : Color.Lerp(indoorAmbientOff, indoorAmbient, ambientBlend);
        public bool IsIndoors => initialized && indoors;

        /// <summary>
        /// For the darkness fog: 0 outdoors or next to a lit lamp, 1 with the nearby lamps off (switched off, the
        /// breaker down). Eases with the indoor ambient so the fog closes in as the room goes dark.
        /// </summary>
        public static float IndoorDarkness => instance && instance.IsIndoors ? 1f - instance.ambientBlend : 0f;
        /// <summary>The player stands inside the building (footstep surface, indoor sounds).</summary>
        public static bool PlayerIndoors => instance && instance.IsIndoors;
        /// <summary>The player's camera, indoors or out (the campus night fog draws on it).</summary>
        public static Camera GameplayCamera => instance ? instance.gameplayCamera : null;
        /// <summary>Night on the campus: from nightFromHour of the shift clock (the afternoon arrival stays clear).</summary>
        public static bool IsNight
        {
            get
            {
                if (!instance) return false;
                if (!instance.shiftClock) instance.shiftClock = NightShiftJanitor.Core.SceneLookup.Find<NightShiftJanitor.Gameplay.TimeShift.ShiftTimeManager>();
                var clock = instance.shiftClock;
                return clock && (clock.CurrentPhase == NightShiftJanitor.Gameplay.TimeShift.ShiftPhase.ENDED ||
                                 clock.CurrentGameHour >= instance.nightFromHour);
            }
        }
        [Tooltip("Shift hour from which the campus counts as night (outdoor darkness fog).")]
        [SerializeField, Range(17f, 21f)] private float nightFromHour = 18.75f;
        private NightShiftJanitor.Gameplay.TimeShift.ShiftTimeManager shiftClock;        /// <summary>The gameplay camera when it can see the interior, including from just outside.</summary>
        public static Camera FogCamera => instance && instance.indoorMapVisible ? instance.gameplayCamera : null;
        internal static Bounds FogWorldBounds => instance ? instance.indoorBounds : default;

        internal static int CopyFogZones(Vector4[] centers, Vector4[] extents)
        {
            if (!instance || instance.fogSwitches == null) return 0;
            int count = 0;
            for (int i = 0; i < instance.fogSwitches.Length && count < centers.Length; i++)
            {
                LightSwitchInteract lightSwitch = instance.fogSwitches[i];
                Bounds zone = instance.fogBounds[i];
                if (!lightSwitch || !lightSwitch.isActiveAndEnabled || zone.size == Vector3.zero) continue;
                Vector3 center = zone.center;
                Vector3 size = zone.extents;
                centers[count] = new Vector4(center.x, center.y, center.z, lightSwitch.LightsOn ? 0f : 1f);
                extents[count++] = new Vector4(size.x, size.y, size.z, 0f);
            }
            return count;
        }

        private void OnEnable()
        {
            instance = this;
            RenderPipelineManager.beginCameraRendering += BeforeCameraRendering;
        }
        private void Start() => Refresh();
        private void LateUpdate()
        {
            Refresh(); // Also covers save restoration and non-elevator teleports.
            UpdateIndoorAmbient(Time.unscaledDeltaTime);
        }
        internal void UpdateIndoorAmbient(float deltaTime)
        {
            if (!IsIndoors) return;
            if (ambientDirty || Time.unscaledTime >= nextAmbientCheck)
            {
                targetAmbientBlend = LocalLightsAreOn() ? 1f : 0f;
                nextAmbientCheck = Time.unscaledTime + 0.1f;
                ambientDirty = false;
            }
            ambientBlend = Mathf.MoveTowards(ambientBlend, targetAmbientBlend,
                ambientTransitionSeconds > 0f ? Mathf.Max(0f, deltaTime) / ambientTransitionSeconds : 1f);
        }
        public static void NotifyIndoorLightsChanged()
        {
            if (instance) instance.ambientDirty = true;
        }
        private bool LocalLightsAreOn()
        {
            if (indoorLights == null || indoorLights.Length == 0) return true;
            for (int i = 0; i < ambientCandidates.Length; i++) { ambientCandidates[i] = null; candidateDistances[i] = float.PositiveInfinity; }
            Vector3 origin = gameplayCamera ? gameplayCamera.transform.position : player.position + Vector3.up * 1.5f;
            foreach (var light in indoorLights)
            {
                if (!light) continue;
                float distance = (light.transform.position - origin).sqrMagnitude;
                for (int i = 0; i < ambientCandidates.Length; i++)
                {
                    if (distance >= candidateDistances[i]) continue;
                    for (int j = ambientCandidates.Length - 1; j > i; j--) { ambientCandidates[j] = ambientCandidates[j - 1]; candidateDistances[j] = candidateDistances[j - 1]; }
                    ambientCandidates[i] = light; candidateDistances[i] = distance;
                    break;
                }
            }
            Light nearest = ambientCandidates[0];
            foreach (var candidate in ambientCandidates)
            {
                if (!candidate) continue;
                if (!Physics.Linecast(origin, candidate.transform.position, out var hit, ~0, QueryTriggerInteraction.Ignore)
                    || hit.transform.IsChildOf(candidate.transform)) { nearest = candidate; break; }
            }
            return nearest && nearest.isActiveAndEnabled && nearest.intensity > 0.001f;
        }
        private void BeforeCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            // An outdoor async GI readback can finish after a teleport. Reassert the indoor environment before rendering.
            if (!IsIndoors || camera != gameplayCamera) return;
            if (sun) sun.intensity = 0f;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = CurrentIndoorAmbient;
            RenderSettings.ambientIntensity = 1f;
            var probe = new SphericalHarmonicsL2();
            probe.AddAmbientLight(CurrentIndoorAmbient.linear);
            RenderSettings.ambientProbe = probe;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = neutralReflection;
            RenderSettings.reflectionIntensity = indoorReflectionIntensity;
            RenderSettings.fogColor = CurrentIndoorAmbient;
            RenderSettings.fogDensity = 0f;
        }
        public static void NotifyTeleported(Transform passenger)
        {
            if (instance && instance.player && (passenger == instance.player || passenger.IsChildOf(instance.player) || instance.player.IsChildOf(passenger))) instance.Refresh();
        }
        public void Refresh()
        {
            if (!player || !skyRenderer) return;
            if (!initialized)
            {
                outdoorFarClip = gameplayCamera ? gameplayCamera.farClipPlane : 1000f;
                playerRenderers = player.GetComponentsInChildren<Renderer>(true);
                indoorRenderers = indoorRoot ? indoorRoot.GetComponentsInChildren<Renderer>(true) : System.Array.Empty<Renderer>();
                indoorLights = indoorRoot ? indoorRoot.GetComponentsInChildren<Light>(true) : System.Array.Empty<Light>();
                fogSwitches = FindObjectsByType<LightSwitchInteract>(FindObjectsSortMode.None);
                fogBounds = new Bounds[fogSwitches.Length];
                var rooms = FindObjectsByType<NightShiftJanitor.Gameplay.Stress.ClassroomHidingDoor>(FindObjectsSortMode.None);
                for (int i = 0; i < fogSwitches.Length; i++)
                {
                    if (!fogSwitches[i].TryGetFogBounds(out fogBounds[i]) || !indoorBounds.Contains(fogBounds[i].center))
                    { fogBounds[i] = default; continue; }
                    // A classroom's lamps sit in the middle of the room: the dark zone is the whole room, walls and
                    // corners included, so it also sinks into black when looked at from the corridor.
                    foreach (var door in rooms)
                    {
                        Bounds roof = door ? door.Shelter : default;
                        Vector3 c = fogBounds[i].center;
                        if (roof.size == Vector3.zero || c.x < roof.min.x || c.x > roof.max.x || c.z < roof.min.z || c.z > roof.max.z) continue;
                        Bounds lamps = fogBounds[i];
                        fogBounds[i] = new Bounds(new Vector3(roof.center.x, lamps.center.y, roof.center.z),
                            new Vector3(roof.size.x + 0.4f, lamps.size.y, roof.size.z + 0.4f));
                        break;
                    }
                }
                // A single indoor probe group otherwise extrapolates its warm light onto distant outdoor objects.
                foreach (var root in outdoorRoots)
                    if (root)
                        foreach (var r in root.GetComponentsInChildren<Renderer>(true)) r.lightProbeUsage = LightProbeUsage.Off;
            }
            bool destinationIndoors = indoorBounds.Contains(player.position);
            bool mapVisible = indoorBounds.SqrDistance(player.position) <= 35f * 35f;
            if (!initialized || mapVisible != indoorMapVisible)
            {
                indoorMapVisible = mapVisible;
                foreach (var r in indoorRenderers) if (r) r.forceRenderingOff = !mapVisible;
            }
            if (initialized && destinationIndoors == indoors) return;
            initialized = true;
            indoors = destinationIndoors;
            skyRenderer.SetEnvironmentLightingEnabled(!indoors);
            if (indoors)
            {
                ambientBlend = targetAmbientBlend = LocalLightsAreOn() ? 1f : 0f;
                if (sun) sun.intensity = 0f;
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = CurrentIndoorAmbient;
                RenderSettings.ambientIntensity = 1f;
                var ambientProbe = new SphericalHarmonicsL2();
                ambientProbe.AddAmbientLight(CurrentIndoorAmbient.linear);
                RenderSettings.ambientProbe = ambientProbe;
                if (!neutralReflection)
                {
                    neutralReflection = new Cubemap(1, TextureFormat.RGBA32, false) { name = "Indoor neutral environment", hideFlags = HideFlags.DontSave };
                    for (int face = 0; face < 6; face++) neutralReflection.SetPixel((CubemapFace)face, 0, 0, Color.black);
                    neutralReflection.Apply();
                }
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = neutralReflection;
                RenderSettings.reflectionIntensity = indoorReflectionIntensity;
                RenderSettings.fogColor = CurrentIndoorAmbient;
                RenderSettings.fogDensity = 0f;
            }
            if (gameplayCamera) gameplayCamera.farClipPlane = indoors ? indoorFarClip : outdoorFarClip;
            if (playerRenderers != null)
                foreach (var r in playerRenderers) if (r) r.lightProbeUsage = indoors ? LightProbeUsage.BlendProbes : LightProbeUsage.Off;
        }
        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= BeforeCameraRendering;
            if (instance == this) instance = null;
        }
        private void OnDestroy()
        {
            if (neutralReflection)
            {
                if (Application.isPlaying) Destroy(neutralReflection);
                else DestroyImmediate(neutralReflection);
            }
        }
    }
}
