using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>
    /// Creates menu-only flicker, light-only scares, and glimpses of the game's monsters in the live title-camera view.
    /// A monster is never shown whole or for long: it peeks in from a frame edge or from behind the door, and is only
    /// there in the bright frames of a light stutter, under a second in total, so the player never gets a clear look.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MenuAtmosphereController : MonoBehaviour
    {
        private enum ActorKind { Snatcher, Smilly, MarceNormal, MarceRage }
        private ActorKind? _lastActor;

        // Seconds after the music cut at which the dying screen toggles: off, on, off, on, then stays off.
        private static readonly float[] ScreenOffFlickerToggles = { 0.06f, 0.11f, 0.19f, 0.23f };

        [Header("Shared")]
        [SerializeField] private Camera menuCamera;
        [SerializeField] private Light[] menuRoomLights;
        [SerializeField, Range(0f, 2f)] private float cameraSwayDegrees = 0.65f;
        [SerializeField, Range(0f, 1f)] private float flickerFadeAlpha = 0.85f;
        [Tooltip("Glitch windows in the Bài Ca Xe Rác menu track, in playback seconds.")]
        [SerializeField] private Vector2[] musicGlitchWindows =
        {
            new(31f, 32f), new(37f, 38f), new(42f, 44f), new(92f, 94f), new(111f, 112f)
        };
        [Tooltip("Total seconds a monster is on screen during one glimpse (split over the bright flicker frames). Capped at 1 s.")]
        [SerializeField] private Vector2 actorVisibleSeconds = new Vector2(0.35f, 0.8f);
        [SerializeField] private Vector2Int actorFlickerPulses = new Vector2Int(2, 4);
        private const float MaxActorVisibleSeconds = 1f;
        [Tooltip("Music time where the title track cuts to silence (measured at 116.00 s); the menu flickers off here until the loop restarts.")]
        [SerializeField, Min(0f)] private float screenOffStartSeconds = 116f;

        [Header("Low-key lighting")]
        [Tooltip("The one room light left on (index in Menu Room Lights; -1 keeps them all). One light and deep shadows, " +
                 "as horror games light a scene, instead of darkening the picture with an overlay.")]
        [SerializeField] private int litRoomLightIndex = 1;
        [Tooltip("Intensity of the lit room light, as a share of the scene's.")]
        [SerializeField, Range(0.1f, 1f)] private float litRoomLightScale = 0.7f;
        [Tooltip("Slow, uneven wavering of the lit room light, as a share of its intensity: a failing tube.")]
        [SerializeField, Range(0f, 0.3f)] private float roomLightWaver = 0.12f;
        [Tooltip("Flat ambient light on the title screen: low, so what the lamp misses falls into darkness.")]
        [SerializeField] private Color menuAmbientColor = new Color(0.047f, 0.053f, 0.062f);
        [Tooltip("Cold, washed-out grade for the title screen.")]
        [SerializeField, Range(-100f, 0f)] private float menuSaturation = -40f;
        [SerializeField, Range(-50f, 50f)] private float menuContrast = 12f;
        [SerializeField] private Color menuColorFilter = new Color(0.86f, 0.93f, 1f);

        [Header("Snatcher")]
        [SerializeField] private GameObject snatcherVisual;
        [SerializeField] private RuntimeAnimatorController snatcherAnimator;
        [SerializeField] private Material snatcherMaterial;
        [Tooltip("World position of the Snatcher actor root.")]
        [SerializeField] private Vector3 snatcherDoorPosition = new Vector3(-574.9f, 3.24f, 5.05f);
        [SerializeField, Min(0.1f)] private float snatcherScale = 4.5f;
        [Tooltip("World rotation around the Y axis, in degrees.")]
        [SerializeField] private float snatcherDoorYaw = 45.249f;
        [SerializeField] private string snatcherPose = "WA_Pose_01_Lurk";
        [Tooltip("World offset from the door position that tucks the Snatcher behind the door frame, so only part of it shows.")]
        [SerializeField] private Vector3 snatcherPeekOffset = new Vector3(-0.4f, 0f, 0.043f);

        [Header("Smilly ceiling reveal")]
        [SerializeField] private GameObject smillyVisual;
        [SerializeField] private RuntimeAnimatorController smillyAnimator;
        [SerializeField] private string smillyState = "ArmatureAction";
        [SerializeField] private Vector3 smillyCeilingEuler = new Vector3(3.62f, 180f, 180f);
        [SerializeField] private Vector3 smillyCameraPosition = new Vector3(-0.658f, 2.402f, 3.189f);
        [SerializeField, Min(0.1f)] private float smillyCeilingScale = 1.5f;
        [Tooltip("Lift (camera up, metres) that tucks Smilly into the ceiling so only part of its face hangs into view.")]
        [SerializeField] private Vector2 smillyPeekLift = new Vector2(0.4f, 0.55f);

        [Header("Marce floor reveal")]
        [SerializeField] private GameObject marceNormalVisual;
        [SerializeField] private GameObject marceRageVisual;
        [Tooltip("Distance from the camera at which Marce peeks in from the right edge of the frame.")]
        [SerializeField] private Vector2 marcePeekDepth = new Vector2(3.5f, 4.5f);
        [Tooltip("Share of Marce's head left in view when she peeks in from the right edge.")]
        [SerializeField] private Vector2 marcePeekFraction = new Vector2(0.5f, 0.65f);
        [Tooltip("Share of Marce's (enraged) head that rises over the bottom edge: the top of it, down to the eyes.")]
        [SerializeField] private Vector2 marceRagePeekFraction = new Vector2(0.3f, 0.38f);
        [SerializeField] private Vector2 marceRageFaceViewport = new Vector2(0.185f, 0.15f);
        [SerializeField, Min(0.5f)] private float marceRageDepth = 1.85f;

        private readonly List<Renderer> _actorRenderers = new List<Renderer>();
        private GameObject _actorRoot;
        private Coroutine _routine;
        private Coroutine _actorRoutine;
        private MenuMusicTimeline _musicTimeline;
        private bool _menuVisible;
        private bool _cameraPoseCached;
        private Vector3 _cameraStartLocalPosition;
        private Quaternion _cameraStartLocalRotation;
        private Image _fadeSurface;
        private Image _screenOffOverlay;
        private Color _fadeBaseColor;
        private bool _screenOff;
        private bool[] _roomLightStates;
        private float[] _roomLightIntensities;
        private LightShadows[] _roomLightShadows;
        private bool _ambientSaved;
        private AmbientMode _savedAmbientMode;
        private Color _savedAmbientLight;
        private float _savedAmbientIntensity;
        private SphericalHarmonicsL2 _savedAmbientProbe;
        private Volume _gradeVolume;
        private VolumeProfile _gradeProfile;

        public void SetMenuVisible(bool visible, Image fadeSurface = null)
        {
            if (fadeSurface != null && _fadeSurface != fadeSurface)
            {
                _fadeSurface = fadeSurface;
                _fadeBaseColor = fadeSurface.color;
            }
            if (_menuVisible == visible) return;
            _menuVisible = visible;
            if (visible) BeginAtmosphere();
            else EndAtmosphere();
        }

        public void SetMusicTimeline(MenuMusicTimeline timeline) => _musicTimeline = timeline;

        private void BeginAtmosphere()
        {
            if (menuCamera == null) menuCamera = GetComponent<Camera>();
            if (menuCamera == null)
            {
                Debug.LogWarning("[MenuAtmosphereController] Assign the menu camera to enable the menu atmosphere.", this);
                return;
            }

            if (_fadeSurface != null) _fadeBaseColor = _fadeSurface.color;
            EnsureScreenOffOverlay();
            _cameraStartLocalPosition = menuCamera.transform.localPosition;
            _cameraStartLocalRotation = menuCamera.transform.localRotation;
            _cameraPoseCached = true;
            if (menuRoomLights != null)
            {
                _roomLightStates = new bool[menuRoomLights.Length];
                _roomLightIntensities = new float[menuRoomLights.Length];
                _roomLightShadows = new LightShadows[menuRoomLights.Length];
                for (int i = 0; i < menuRoomLights.Length; i++)
                {
                    _roomLightStates[i] = menuRoomLights[i] != null && menuRoomLights[i].enabled;
                    _roomLightIntensities[i] = menuRoomLights[i] != null ? menuRoomLights[i].intensity : 0f;
                    _roomLightShadows[i] = menuRoomLights[i] != null ? menuRoomLights[i].shadows : LightShadows.None;
                    // The lamp casts shadows, so the furniture and the door frame throw darkness of their own.
                    if (menuRoomLights[i] != null && IsLitRoomLight(i)) menuRoomLights[i].shadows = LightShadows.Soft;
                }
            }
            BeginLowKeyLighting();
            SetRoomLights(true);
            _routine = StartCoroutine(AtmosphereLoop());
        }

        private void Update()
        {
            if (!_menuVisible) return;
            UpdateRoomLightLevel();
            if (menuCamera == null || cameraSwayDegrees <= 0f) return;

            float time = Time.unscaledTime;
            menuCamera.transform.localPosition = _cameraStartLocalPosition +
                new Vector3(Mathf.Sin(time * 0.19f) * 0.012f, Mathf.Sin(time * 0.13f) * 0.008f, 0f);
            menuCamera.transform.localRotation = _cameraStartLocalRotation * Quaternion.Euler(
                Mathf.Sin(time * 0.17f) * cameraSwayDegrees * 0.25f,
                Mathf.Sin(time * 0.11f) * cameraSwayDegrees,
                0f);
        }

        /// <summary>Dims the room lights and lets them waver slowly and unevenly, like tubes about to fail.</summary>
        private void UpdateRoomLightLevel()
        {
            if (menuRoomLights == null || _roomLightIntensities == null) return;
            float time = Time.unscaledTime;
            for (int i = 0; i < menuRoomLights.Length && i < _roomLightIntensities.Length; i++)
            {
                Light lightSource = menuRoomLights[i];
                if (lightSource == null || !IsLitRoomLight(i)) continue;
                float slow = Mathf.PerlinNoise(time * 0.35f, i * 7.3f) - 0.5f;
                float shiver = Mathf.PerlinNoise(time * 3.1f, i * 3.7f + 11f) - 0.5f;
                float waver = 1f + roomLightWaver * (slow * 1.6f + shiver * 0.4f);
                lightSource.intensity = _roomLightIntensities[i] * litRoomLightScale * Mathf.Max(0f, waver);
            }
        }

        private bool IsLitRoomLight(int index) => litRoomLightIndex < 0 || index == litRoomLightIndex ||
            menuRoomLights == null || litRoomLightIndex >= menuRoomLights.Length;

        /// <summary>Low ambient light and a cold, washed-out grade while the title screen shows (both undone on leaving).</summary>
        private void BeginLowKeyLighting()
        {
            ApplyMenuAmbient();

            if (_gradeVolume == null)
            {
                _gradeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
                _gradeProfile.hideFlags = HideFlags.DontSave;
                // Only these settings: the player's brightness (post exposure, DisplayBrightness) stays as set.
                ColorAdjustments grade = _gradeProfile.Add<ColorAdjustments>(false);
                grade.saturation.Override(menuSaturation);
                grade.contrast.Override(menuContrast);
                grade.colorFilter.Override(menuColorFilter);
                var volumeObject = new GameObject("MenuAtmosphereGrade") { hideFlags = HideFlags.DontSave };
                _gradeVolume = volumeObject.AddComponent<Volume>();
                _gradeVolume.isGlobal = true;
                // Above DisplayBrightness (100), whose colour adjustments would otherwise reset these.
                _gradeVolume.priority = 110f;
                _gradeVolume.sharedProfile = _gradeProfile;
            }
        }

        /// <summary>
        /// Flat, dim ambient written straight into the probe, every frame the menu shows: the sky renderer sets its own
        /// ambient when the day is injected, and a scaled skybox probe would be rebuilt asynchronously (a wrong colour
        /// for a moment). Whatever another system last wrote is kept and put back when the menu closes.
        /// </summary>
        private void ApplyMenuAmbient()
        {
            if (_ambientSaved && RenderSettings.ambientMode == AmbientMode.Flat && RenderSettings.ambientLight == menuAmbientColor &&
                Mathf.Approximately(RenderSettings.ambientIntensity, 1f)) return;
            _savedAmbientMode = RenderSettings.ambientMode;
            _savedAmbientLight = RenderSettings.ambientLight;
            _savedAmbientIntensity = RenderSettings.ambientIntensity;
            _savedAmbientProbe = RenderSettings.ambientProbe;
            _ambientSaved = true;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = menuAmbientColor;
            RenderSettings.ambientIntensity = 1f;
            var probe = new SphericalHarmonicsL2();
            probe.AddAmbientLight(menuAmbientColor.linear);
            RenderSettings.ambientProbe = probe;
        }

        private void LateUpdate()
        {
            if (_menuVisible && _ambientSaved) ApplyMenuAmbient();   // only after BeginLowKeyLighting
        }

        private void EndLowKeyLighting()
        {
            if (_ambientSaved)
            {
                RenderSettings.ambientMode = _savedAmbientMode;
                RenderSettings.ambientLight = _savedAmbientLight;
                RenderSettings.ambientIntensity = _savedAmbientIntensity;
                RenderSettings.ambientProbe = _savedAmbientProbe;
                _ambientSaved = false;
            }
            if (_gradeVolume != null) Destroy(_gradeVolume.gameObject);
            _gradeVolume = null;
            if (_gradeProfile != null) Destroy(_gradeProfile);
            _gradeProfile = null;
        }

        private void SetRoomLights(bool on)
        {
            if (menuRoomLights == null) return;
            for (int i = 0; i < menuRoomLights.Length; i++)
                if (menuRoomLights[i] != null) menuRoomLights[i].enabled = on && IsLitRoomLight(i);
        }

        private IEnumerator AtmosphereLoop()
        {
            int session = -1;
            int loop = -1;
            int nextCue = 0;
            while (_menuVisible)
            {
                bool playing = _musicTimeline != null && _musicTimeline.IsRunning;
                float playback = playing ? _musicTimeline.PlaybackSeconds : -1f;
                if (playing && (session != _musicTimeline.SessionId || loop != _musicTimeline.LoopIndex))
                {
                    session = _musicTimeline.SessionId;
                    loop = _musicTimeline.LoopIndex;
                    nextCue = 0;
                }

                bool screenOff = playing && IsScreenOff(playback);
                SetScreenOff(screenOff);
                if (!playing || screenOff)
                {
                    if (_actorRoutine != null) CancelActorReveal();
                }
                else if (musicGlitchWindows != null)
                {
                    while (nextCue < musicGlitchWindows.Length && playback >= musicGlitchWindows[nextCue].x)
                    {
                        Vector2 cue = musicGlitchWindows[nextCue++];
                        // Drop stale cues after opening the menu during an existing music session.
                        if (playback >= cue.y) continue;
                        if (_actorRoutine != null) CancelActorReveal();
                        _actorRoutine = StartCoroutine(PlayFlicker(ChooseActor()));
                    }
                }
                yield return null;
            }
        }

        private ActorKind ChooseActor()
        {
            const int actorCount = (int)ActorKind.MarceRage + 1;
            int index = Random.Range(0, _lastActor.HasValue ? actorCount - 1 : actorCount);
            if (_lastActor.HasValue && index >= (int)_lastActor.Value) index++;
            _lastActor = (ActorKind)index;
            return _lastActor.Value;
        }

        private IEnumerator PlayFlicker(ActorKind kind)
        {
            if (!_menuVisible)
            {
                _actorRoutine = null;
                yield break;
            }

            SpawnActor(kind);
            if (_actorRoot == null)
            {
                _actorRoutine = null;
                yield break;
            }

            // The lights stutter; the monster is only there in the bright frames, under a second in total.
            SetActorVisible(false);
            SetFlickerDark(true);
            yield return new WaitForSecondsRealtime(Random.Range(0.06f, 0.12f));

            float visibleMin = Mathf.Clamp(Mathf.Min(actorVisibleSeconds.x, actorVisibleSeconds.y), 0.05f, MaxActorVisibleSeconds);
            float visibleMax = Mathf.Clamp(Mathf.Max(actorVisibleSeconds.x, actorVisibleSeconds.y), visibleMin, MaxActorVisibleSeconds);
            float budget = Random.Range(visibleMin, visibleMax);
            int minPulses = Mathf.Max(1, Mathf.Min(actorFlickerPulses.x, actorFlickerPulses.y));
            int maxPulses = Mathf.Max(minPulses, Mathf.Max(actorFlickerPulses.x, actorFlickerPulses.y));
            int pulses = Random.Range(minPulses, maxPulses + 1);
            for (int i = 0; i < pulses && budget > 0.02f && _menuVisible && _actorRoot != null; i++)
            {
                float on = i == pulses - 1 ? budget : Mathf.Min(budget, Random.Range(0.05f, 0.14f));
                budget -= on;
                SetActorVisible(true);
                SetFlickerDark(false);
                yield return new WaitForSecondsRealtime(on);
                SetActorVisible(false);
                SetFlickerDark(true);
                yield return new WaitForSecondsRealtime(Random.Range(0.08f, 0.18f));
            }

            ClearActor();
            SetFlickerDark(false);
            _actorRoutine = null;
        }

        /// <summary>
        /// Slides the monster toward a frame edge until only a share (<paramref name="visibleFraction"/>) of
        /// <paramref name="bounds"/> (usually its head) stays in view. <paramref name="edge"/>: (1,0) right, (-1,0) left,
        /// (0,1) top, (0,-1) bottom.
        /// </summary>
        private void PeekFromEdge(Vector2 edge, Bounds bounds, Vector2 visibleFraction)
        {
            if (_actorRoot == null || menuCamera == null) return;
            float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = bounds.center + Vector3.Scale(bounds.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 view = menuCamera.WorldToViewportPoint(corner);
                if (view.z <= 0.01f) continue;
                minX = Mathf.Min(minX, view.x); maxX = Mathf.Max(maxX, view.x);
                minY = Mathf.Min(minY, view.y); maxY = Mathf.Max(maxY, view.y);
            }
            float depth = menuCamera.WorldToViewportPoint(bounds.center).z;
            if (float.IsInfinity(minX) || depth <= 0.01f) return;

            float fraction = Mathf.Clamp01(Random.Range(Mathf.Min(visibleFraction.x, visibleFraction.y),
                Mathf.Max(visibleFraction.x, visibleFraction.y)));
            float width = maxX - minX, height = maxY - minY;
            Vector2 shift = Vector2.zero;
            if (edge.x > 0f) shift.x = 1f - fraction * width - minX;
            else if (edge.x < 0f) shift.x = fraction * width - maxX;
            if (edge.y > 0f) shift.y = 1f - fraction * height - minY;
            else if (edge.y < 0f) shift.y = fraction * height - maxY;

            Vector3 from = menuCamera.ViewportToWorldPoint(new Vector3(0.5f, 0.5f, depth));
            Vector3 to = menuCamera.ViewportToWorldPoint(new Vector3(0.5f + shift.x, 0.5f + shift.y, depth));
            _actorRoot.transform.position += to - from;
        }

        private void SpawnActor(ActorKind kind)
        {
            ClearActor();
            switch (kind)
            {
                case ActorKind.Snatcher: SpawnSnatcher(); break;
                case ActorKind.Smilly: SpawnSmilly(); break;
                case ActorKind.MarceNormal: SpawnMarce(marceNormalVisual, false); break;
                case ActorKind.MarceRage: SpawnMarce(marceRageVisual, true); break;
            }
        }

        private void SpawnSnatcher()
        {
            if (snatcherVisual == null) return;
            GameObject actor = CreateActorVisual(snatcherVisual);
            if (actor == null) return;
            // The raw FBX only carries its imported placeholder material; the textured one is assigned per scene instance.
            if (snatcherMaterial != null)
                foreach (Renderer renderer in actor.GetComponentsInChildren<Renderer>(true))
                    renderer.sharedMaterial = snatcherMaterial;

            Transform root = _actorRoot.transform;
            root.SetParent(null, false);
            root.SetPositionAndRotation(snatcherDoorPosition + snatcherPeekOffset, Quaternion.Euler(0f, snatcherDoorYaw, 0f));
            root.localScale = Vector3.one * snatcherScale;
            ConfigureAnimator(actor, snatcherAnimator, snatcherPose, false, 0f, 0f);
        }

        private void SpawnSmilly()
        {
            if (smillyVisual == null) return;
            GameObject actor = CreateActorVisual(smillyVisual);
            if (actor == null) return;

            _actorRoot.transform.localPosition = smillyCameraPosition;
            _actorRoot.transform.localRotation = Quaternion.Euler(smillyCeilingEuler);
            _actorRoot.transform.localScale = Vector3.one * smillyCeilingScale;
            ConfigureAnimator(actor, smillyAnimator, smillyState, true, Random.Range(0.55f, 0.9f), Random.value);
            // Its skinned bounds are unreliable (a huge helper plane), so the peek is a plain lift into the ceiling.
            _actorRoot.transform.localPosition += Vector3.up * Random.Range(smillyPeekLift.x, smillyPeekLift.y);
        }

        private void FaceActorTowardCamera(Quaternion poseRotation)
        {
            if (_actorRoot == null || menuCamera == null) return;
            Vector3 direction = menuCamera.transform.position - _actorRoot.transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude > 0.0001f)
                _actorRoot.transform.rotation = Quaternion.LookRotation(direction, Vector3.up) * poseRotation;
        }

        private void SpawnMarce(GameObject source, bool rage)
        {
            if (source == null) return;
            GameObject actor = CreateActorVisual(source);
            Animator animator = actor.GetComponentInChildren<Animator>();
            if (animator != null)
                ConfigureAnimator(animator.gameObject, animator.runtimeAnimatorController, "Pose", false, 0f, 0f);

            if (rage)
            {
                PlaceActorEuler(marceRageFaceViewport, marceRageDepth, 1.5f, Vector3.zero);
                FaceActorTowardCamera(Quaternion.identity);
                Transform root = _actorRoot.transform;
                Vector3 facePosition = root.position;
                foreach (Renderer renderer in _actorRenderers)
                {
                    if (renderer.name != "Ymr-Head") continue;
                    root.position += facePosition - renderer.bounds.center;
                    PeekFromEdge(Vector2.down, renderer.bounds, marceRagePeekFraction);
                    break;
                }
            }
            else
            {
                PlaceActorEuler(new Vector2(0.85f, 0.5f), Random.Range(marcePeekDepth.x, marcePeekDepth.y), 1.5f, Vector3.zero);
                FaceActorTowardCamera(Quaternion.identity);
                if (!GroundActor()) { ClearActor(); return; }
                foreach (Renderer renderer in _actorRenderers)
                {
                    if (renderer == null || renderer.name != "Ymr-Head") continue;
                    PeekFromEdge(Vector2.right, renderer.bounds, marcePeekFraction);
                    break;
                }
            }
        }

        private bool TryActorBounds(out Bounds bounds)
        {
            bounds = default;
            bool found = false;
            Mesh baked = null;
            foreach (Renderer renderer in _actorRenderers)
            {
                if (renderer == null) continue;
                if (renderer is SkinnedMeshRenderer skinned && skinned.sharedMesh != null)
                {
                    if (baked == null) baked = new Mesh();
                    skinned.BakeMesh(baked);
                    foreach (Vector3 vertex in baked.vertices)
                    {
                        Vector3 point = skinned.transform.TransformPoint(vertex);
                        if (!found) { bounds = new Bounds(point, Vector3.zero); found = true; }
                        else bounds.Encapsulate(point);
                    }
                }
                else
                {
                    if (!found) { bounds = renderer.bounds; found = true; }
                    else bounds.Encapsulate(renderer.bounds);
                }
            }
            if (baked != null) Destroy(baked);
            return found;
        }

        private bool TryFloorHeight(out float height)
        {
            height = 0f;
            if (_actorRoot == null || menuCamera == null) return false;
            Vector3 origin = _actorRoot.transform.position;
            origin.y = menuCamera.transform.position.y + 0.5f;
            float distance = float.PositiveInfinity;
            bool found = false;
            foreach (RaycastHit hit in Physics.RaycastAll(origin, Vector3.down, 20f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.normal.y < 0.7f || hit.collider.transform.IsChildOf(_actorRoot.transform) || hit.distance >= distance) continue;
                distance = hit.distance;
                height = hit.point.y;
                found = true;
            }
            return found;
        }

        private bool GroundActor()
        {
            if (!TryFloorHeight(out float floor) || !TryActorBounds(out Bounds bounds)) return false;
            _actorRoot.transform.position += Vector3.up * (floor - bounds.min.y + 0.005f);
            // A world-space grounded actor must not bob with the menu camera's sway.
            _actorRoot.transform.SetParent(null, true);
            return true;
        }

        private GameObject CreateActorVisual(GameObject source)
        {
            GameObject root = new GameObject("MenuActor_" + source.name);
            root.hideFlags = HideFlags.DontSave;
            _actorRoot = root;
            root.transform.SetParent(menuCamera.transform, false);
            GameObject actor = Instantiate(source);
            actor.name = source.name;
            actor.transform.SetParent(root.transform, false);
            DisableGameplayComponents(actor);
            _actorRenderers.Clear();
            _actorRenderers.AddRange(actor.GetComponentsInChildren<Renderer>(true));
            return actor;
        }

        private static void DisableGameplayComponents(GameObject actor)
        {
            foreach (Component component in actor.GetComponentsInChildren<Component>(true))
            {
                if (component == null || component is Transform || component is Renderer || component is Animator) continue;
                if (component is Collider || component is Rigidbody || component is AudioSource ||
                    component is Camera || component is Light)
                {
                    if (component is Light lightSource) lightSource.enabled = false;
                    Destroy(component);
                }
                else if (component is Behaviour behaviour)
                {
                    behaviour.enabled = false;
                }
            }
        }

        private void PlaceActorEuler(Vector2 viewport, float depth, float scale, Vector3 euler)
        {
            if (_actorRoot == null) return;
            Vector3 world = menuCamera.ViewportToWorldPoint(new Vector3(viewport.x, viewport.y, depth));
            _actorRoot.transform.localPosition = menuCamera.transform.InverseTransformPoint(world);
            _actorRoot.transform.localRotation = Quaternion.Euler(euler);
            _actorRoot.transform.localScale = Vector3.one * scale;
        }

        private static void ConfigureAnimator(GameObject actor, RuntimeAnimatorController controller, string state, bool loop, float speed, float normalizedStart)
        {
            if (actor == null || controller == null) return;
            Animator animator = actor.GetComponent<Animator>();
            if (animator == null) animator = actor.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.speed = loop ? speed : 0f;
            if (string.IsNullOrEmpty(state)) return;

            animator.Play(state, 0, normalizedStart);
            animator.Update(0f);
            animator.speed = loop ? speed : 0f;
        }

        private void SetActorVisible(bool visible)
        {
            foreach (Renderer renderer in _actorRenderers)
                if (renderer != null) renderer.enabled = visible;
        }

        private void ClearActor()
        {
            if (_actorRoot != null)
            {
                _actorRoot.SetActive(false);
                Destroy(_actorRoot);
            }
            _actorRoot = null;
            _actorRenderers.Clear();
        }

        private void SetFlickerDark(bool dark)
        {
            SetRoomLights(_menuVisible && !_screenOff && !dark);
            if (_fadeSurface == null || (_screenOff && _screenOffOverlay == null)) return;
            Color color = _fadeBaseColor;
            color.a = dark ? Mathf.Max(_fadeBaseColor.a, flickerFadeAlpha) : _fadeBaseColor.a;
            _fadeSurface.color = color;
        }

        private void EndAtmosphere()
        {
            if (_routine != null) StopCoroutine(_routine);
            _routine = null;
            if (_actorRoutine != null) StopCoroutine(_actorRoutine);
            _actorRoutine = null;
            SetScreenOff(false);
            if (_roomLightStates != null)
            {
                for (int i = 0; i < menuRoomLights.Length; i++)
                    if (menuRoomLights[i] != null) menuRoomLights[i].enabled = _roomLightStates[i];
                _roomLightStates = null;
            }
            if (_roomLightIntensities != null)
            {
                for (int i = 0; i < menuRoomLights.Length && i < _roomLightIntensities.Length; i++)
                    if (menuRoomLights[i] != null) menuRoomLights[i].intensity = _roomLightIntensities[i];
                _roomLightIntensities = null;
            }
            if (_roomLightShadows != null)
            {
                for (int i = 0; i < menuRoomLights.Length && i < _roomLightShadows.Length; i++)
                    if (menuRoomLights[i] != null) menuRoomLights[i].shadows = _roomLightShadows[i];
                _roomLightShadows = null;
            }
            EndLowKeyLighting();
            if (menuCamera != null && _cameraPoseCached)
            {
                menuCamera.transform.localPosition = _cameraStartLocalPosition;
                menuCamera.transform.localRotation = _cameraStartLocalRotation;
                _cameraPoseCached = false;
            }
            if (_fadeSurface != null)
            {
                _fadeSurface.color = _fadeBaseColor;
                _fadeSurface = null;
            }
            ClearActor();
            if (_screenOffOverlay != null)
            {
                Destroy(_screenOffOverlay.gameObject);
                _screenOffOverlay = null;
            }
            _fadeBaseColor = default;
        }

        private void EnsureScreenOffOverlay()
        {
            if (_screenOffOverlay != null || _fadeSurface == null || _fadeSurface.canvas == null) return;

            Canvas rootCanvas = _fadeSurface.canvas.rootCanvas;
            GameObject overlayObject = new GameObject("MenuAtmosphereScreenOff",
                typeof(RectTransform), typeof(Canvas), typeof(CanvasRenderer), typeof(Image));
            RectTransform rect = overlayObject.GetComponent<RectTransform>();
            rect.SetParent(rootCanvas.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            Canvas overlayCanvas = overlayObject.GetComponent<Canvas>();
            overlayCanvas.overrideSorting = true;
            overlayCanvas.sortingOrder = short.MaxValue;
            Image overlay = overlayObject.GetComponent<Image>();
            overlay.color = Color.black;
            overlay.raycastTarget = false;
            overlay.enabled = false;
            _screenOffOverlay = overlay;
        }

        private bool IsScreenOff(float musicTime)
        {
            float sinceCut = musicTime - screenOffStartSeconds;
            if (sinceCut < 0f) return false;
            int toggles = 0;
            while (toggles < ScreenOffFlickerToggles.Length && sinceCut >= ScreenOffFlickerToggles[toggles]) toggles++;
            return toggles % 2 == 0;
        }

        private void SetScreenOff(bool screenOff)
        {
            if (_screenOff == screenOff) return;
            _screenOff = screenOff;
            SetRoomLights(_menuVisible && !screenOff);

            if (_screenOffOverlay != null)
            {
                _screenOffOverlay.enabled = screenOff;
                return;
            }

            if (_fadeSurface != null)
            {
                Color color = screenOff ? Color.black : _fadeBaseColor;
                color.a = screenOff ? 1f : _fadeBaseColor.a;
                _fadeSurface.color = color;
            }
        }

        private void CancelActorReveal()
        {
            if (_actorRoutine != null) StopCoroutine(_actorRoutine);
            _actorRoutine = null;
            SetFlickerDark(false);
            ClearActor();
        }

        private void OnDisable()
        {
            _menuVisible = false;
            EndAtmosphere();
        }

        private void OnDestroy()
        {
            EndAtmosphere();
        }
    }
}
