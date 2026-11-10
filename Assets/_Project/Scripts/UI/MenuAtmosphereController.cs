using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace NightShiftJanitor.UI
{
    /// <summary>Creates menu-only flicker, light-only scares, and temporary visual character reveals in the live title-camera view.</summary>
    [DisallowMultipleComponent]
    public sealed class MenuAtmosphereController : MonoBehaviour
    {
        private enum ActorKind { Snatcher, Smilly, MarceNormal, MarceRage }
        private ActorKind? _lastActor;

        // Seconds after the music cut at which the dying screen toggles: off, on, off, on, then stays off.
        private static readonly float[] ScreenOffFlickerToggles = { 0.06f, 0.11f, 0.19f, 0.23f };

        [Header("Shared")]
        [SerializeField] private Camera menuCamera;
        [SerializeField, Range(0.1f, 1f)] private float darkenMultiplier = 0.62f;
        [SerializeField, Range(0f, 2f)] private float cameraSwayDegrees = 0.65f;
        [SerializeField, Range(0f, 1f)] private float flickerFadeAlpha = 0.85f;
        [SerializeField, Min(1f)] private float flickerIntervalSeconds = 10f;
        [SerializeField] private Vector2 actorHoldSeconds = new Vector2(2f, 3.5f);
        [SerializeField] private Vector2Int actorFlickerPulses = new Vector2Int(2, 4);
        [Tooltip("Chance that a periodic flicker reveals a character.")]
        [SerializeField, Range(0f, 1f)] private float actorRevealChance = 0.5f;
        [Tooltip("Minimum real seconds between two character reveals.")]
        [SerializeField, Min(0f)] private float minSecondsBetweenReveals = 8f;
        [Tooltip("Music time where the title track cuts to silence (measured at 116.00 s); the menu flickers off here until the loop restarts.")]
        [SerializeField, Min(0f)] private float screenOffStartSeconds = 116f;
        [SerializeField, Min(0f)] private float actorFillIntensity = 0.45f;
        [SerializeField, Min(0.1f)] private float actorFillRange = 3.5f;

        [Header("Snatcher")]
        [SerializeField] private GameObject snatcherVisual;
        [SerializeField] private RuntimeAnimatorController snatcherAnimator;
        [SerializeField] private Material snatcherMaterial;
        [SerializeField] private Vector3 snatcherDoorPosition = new Vector3(-574.98f, 5.9f, 3.75f);
        [SerializeField, Min(0.1f)] private float snatcherScale = 3.1f;
        [SerializeField] private string snatcherPose = "WA_Pose_01_Lurk";

        [Header("Smilly ceiling reveal")]
        [SerializeField] private GameObject smillyVisual;
        [SerializeField] private RuntimeAnimatorController smillyAnimator;
        [SerializeField] private string smillyState = "ArmatureAction";
        [SerializeField] private Vector3 smillyCeilingEuler = new Vector3(3.62f, 180f, 180f);
        [SerializeField] private Vector2 smillyCeilingViewport = new Vector2(0.75f, 0.86f);
        [SerializeField, Min(0.1f)] private float smillyCeilingDepth = 5.5f;
        [SerializeField, Min(0.1f)] private float smillyCeilingScale = 1.5f;

        [Header("Marce floor reveal")]
        [SerializeField] private GameObject marceNormalVisual;
        [SerializeField] private GameObject marceRageVisual;
        [SerializeField] private Vector2 marceViewportX = new Vector2(0.66f, 0.82f);
        [SerializeField] private Vector2 marceDepth = new Vector2(7.2f, 8f);
        [SerializeField, Min(0f)] private float marceFaceFillIntensity = 0.28f;
        [SerializeField, Min(0.1f)] private float marceFaceFillRange = 1.4f;

        private readonly List<LightState> _lights = new List<LightState>();
        private readonly List<Renderer> _actorRenderers = new List<Renderer>();
        private GameObject _actorRoot;
        private GameObject _actorInstance;
        private bool _smillyCeilingActive;
        private float _smillyCeilingY;
        private Coroutine _routine;
        private Coroutine _actorRoutine;
        private float _lastRevealTime = float.NegativeInfinity;
        private MenuMusicTimeline _musicTimeline;
        private bool _menuVisible;
        private bool _cameraPoseCached;
        private Vector3 _cameraStartLocalPosition;
        private Quaternion _cameraStartLocalRotation;
        private Image _fadeSurface;
        private Image _screenOffOverlay;
        private Color _fadeBaseColor;
        private bool _screenOff;

        private struct LightState
        {
            public Light Light;
            public float Intensity;
            public bool Enabled;
        }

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
            _lastRevealTime = float.NegativeInfinity;
            CacheAndDimVisibleLights();
            _routine = StartCoroutine(AtmosphereLoop());
        }

        private void Update()
        {
            if (!_menuVisible || menuCamera == null || cameraSwayDegrees <= 0f) return;

            float time = Time.unscaledTime;
            menuCamera.transform.localPosition = _cameraStartLocalPosition +
                new Vector3(Mathf.Sin(time * 0.19f) * 0.012f, Mathf.Sin(time * 0.13f) * 0.008f, 0f);
            menuCamera.transform.localRotation = _cameraStartLocalRotation * Quaternion.Euler(
                Mathf.Sin(time * 0.17f) * cameraSwayDegrees * 0.25f,
                Mathf.Sin(time * 0.11f) * cameraSwayDegrees,
                0f);
        }

        private void CacheAndDimVisibleLights()
        {
            _lights.Clear();
            foreach (Light lightSource in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (lightSource == null || !lightSource.isActiveAndEnabled || lightSource.type == LightType.Rectangle || lightSource.type == LightType.Directional) continue;
                Vector3 view = menuCamera.WorldToViewportPoint(lightSource.transform.position);
                if (view.z <= 0f || view.x < -0.15f || view.x > 1.15f || view.y < -0.2f || view.y > 1.2f) continue;
                if (Vector3.Distance(menuCamera.transform.position, lightSource.transform.position) > 35f) continue;

                _lights.Add(new LightState { Light = lightSource, Intensity = lightSource.intensity, Enabled = lightSource.enabled });
                lightSource.intensity *= darkenMultiplier;
            }
        }

        private IEnumerator AtmosphereLoop()
        {
            float nextFlicker = Time.unscaledTime + flickerIntervalSeconds;
            while (_menuVisible)
            {
                bool screenOff = _musicTimeline != null && _musicTimeline.IsRunning
                    && IsScreenOff(_musicTimeline.PlaybackSeconds);
                SetScreenOff(screenOff);
                if (screenOff)
                {
                    if (_actorRoutine != null) CancelActorReveal();
                }
                else if (_actorRoutine == null && Time.unscaledTime >= nextFlicker)
                {
                    nextFlicker = Time.unscaledTime + Mathf.Max(1f, flickerIntervalSeconds);
                    bool reveal = Time.unscaledTime - _lastRevealTime >= minSecondsBetweenReveals
                        && Random.value < actorRevealChance;
                    if (reveal) _lastRevealTime = Time.unscaledTime;
                    _actorRoutine = StartCoroutine(PlayFlicker(reveal ? ChooseActor() : (ActorKind?)null));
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

        private IEnumerator PlayFlicker(ActorKind? kind)
        {
            if (!_menuVisible)
            {
                _actorRoutine = null;
                yield return null;
                yield break;
            }

            if (kind.HasValue) SpawnActor(kind.Value);

            // Keep one selected actor visible through the flicker, then leave it visible for a few seconds.
            SetFlickerDark(false);
            RestoreDimmedLights();
            yield return new WaitForSecondsRealtime(Random.Range(0.12f, 0.2f));

            int minPulses = Mathf.Max(1, Mathf.Min(actorFlickerPulses.x, actorFlickerPulses.y));
            int maxPulses = Mathf.Max(minPulses, Mathf.Max(actorFlickerPulses.x, actorFlickerPulses.y));
            int pulses = Random.Range(minPulses, maxPulses + 1);
            for (int i = 0; i < pulses && _menuVisible; i++)
            {
                SetFlickerDark(true);
                PulseOneLight();
                yield return new WaitForSecondsRealtime(Random.Range(0.07f, 0.14f));
                SetFlickerDark(false);
                RestoreDimmedLights();
                yield return new WaitForSecondsRealtime(Random.Range(0.06f, 0.16f));
            }

            if (_menuVisible && _actorRoot != null)
            {
                SetFlickerDark(false);
                RestoreDimmedLights();
                float holdMin = Mathf.Max(0f, Mathf.Min(actorHoldSeconds.x, actorHoldSeconds.y));
                float holdMax = Mathf.Max(holdMin, Mathf.Max(actorHoldSeconds.x, actorHoldSeconds.y));
                yield return new WaitForSecondsRealtime(Random.Range(holdMin, holdMax));
            }

            ClearActor();
            _actorRoutine = null;
        }

        private void SpawnActor(ActorKind kind)
        {
            ClearActor();
            switch (kind)
            {
                case ActorKind.Snatcher: SpawnSnatcher(); break;
                case ActorKind.Smilly: SpawnSmilly(); break;
                case ActorKind.MarceNormal: SpawnMarce(marceNormalVisual); break;
                case ActorKind.MarceRage: SpawnMarce(marceRageVisual); break;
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

            _actorRoot.transform.position = snatcherDoorPosition;
            _actorRoot.transform.localScale = Vector3.one * snatcherScale;
            ConfigureAnimator(actor, snatcherAnimator, snatcherPose, false, 0f, 0f);
            FaceActorTowardCamera(Quaternion.identity);
            Transform head = null;
            foreach (Transform bone in actor.GetComponentsInChildren<Transform>())
            {
                if (bone.name != "mixamorig:Head") continue;
                head = bone;
                Vector3 forward = Vector3.ProjectOnPlane(bone.forward, Vector3.up);
                Vector3 target = Vector3.ProjectOnPlane(menuCamera.transform.position - bone.position, Vector3.up);
                if (forward.sqrMagnitude > 0.0001f && target.sqrMagnitude > 0.0001f)
                    _actorRoot.transform.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(forward, target, Vector3.up), Vector3.up)
                        * _actorRoot.transform.rotation;
                break;
            }
            if (head != null)
                _actorRoot.transform.position += Vector3.ProjectOnPlane(snatcherDoorPosition - head.position, Vector3.up);
            if (!GroundActor()) { ClearActor(); return; }
            if (head != null) AddFaceFill(head.position, 1.2f, 0.3f);
            SetActorVisible(true);
        }

        private void SpawnSmilly()
        {
            if (smillyVisual == null) return;
            GameObject actor = CreateActorVisual(smillyVisual);
            if (actor == null) return;

            Vector3 euler = new Vector3(smillyCeilingEuler.x, smillyCeilingEuler.y + Random.Range(-8f, 8f), smillyCeilingEuler.z);
            PlaceActorEuler(smillyCeilingViewport, smillyCeilingDepth, smillyCeilingScale, euler);
            ConfigureAnimator(actor, smillyAnimator, smillyState, true, Random.Range(0.55f, 0.9f), Random.value);
            FaceActorTowardCamera(Quaternion.Euler(smillyCeilingEuler));
            FaceSmillyHeadTowardCamera();
            Vector3 ceilingOrigin = _actorRoot.transform.position;
            ceilingOrigin.y = menuCamera.transform.position.y;
            if (Physics.Raycast(ceilingOrigin, Vector3.up, out RaycastHit ceiling, 15f, ~0, QueryTriggerInteraction.Ignore)
                || Physics.Raycast(menuCamera.transform.position, Vector3.up, out ceiling, 15f, ~0, QueryTriggerInteraction.Ignore))
            {
                _smillyCeilingY = ceiling.point.y - 0.08f;
                _smillyCeilingActive = true;
                KeepSmillyBelowCeiling();
            }
            SetActorVisible(true);
        }

        private void FaceActorTowardCamera(Quaternion poseRotation)
        {
            if (_actorRoot == null || menuCamera == null) return;
            Vector3 direction = menuCamera.transform.position - _actorRoot.transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude > 0.0001f)
                _actorRoot.transform.rotation = Quaternion.LookRotation(direction, Vector3.up) * poseRotation;
        }

        private void LateUpdate()
        {
            if (_smillyCeilingActive) FaceSmillyHeadTowardCamera();
            KeepSmillyBelowCeiling();
        }

        private void FaceSmillyHeadTowardCamera()
        {
            if (_actorInstance == null || _actorRoot == null || menuCamera == null) return;
            Transform head = null, body = null;
            foreach (Transform bone in _actorInstance.GetComponentsInChildren<Transform>())
            {
                if (bone.name == "head") head = bone;
                else if (bone.name == "spinebase") body = bone;
            }
            if (head == null || body == null) return;
            Vector3 forward = Vector3.ProjectOnPlane(head.position - body.position, Vector3.up);
            Vector3 target = Vector3.ProjectOnPlane(menuCamera.transform.position - _actorRoot.transform.position, Vector3.up);
            if (forward.sqrMagnitude < 0.0001f || target.sqrMagnitude < 0.0001f) return;
            _actorRoot.transform.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(forward, target, Vector3.up), Vector3.up)
                * _actorRoot.transform.rotation;
        }

        private void KeepSmillyBelowCeiling()
        {
            if (!_smillyCeilingActive || _actorRoot == null) return;
            float highest = float.NegativeInfinity;
            foreach (Renderer renderer in _actorRenderers)
            {
                if (renderer != null) highest = Mathf.Max(highest, renderer.bounds.max.y);
            }
            if (highest > _smillyCeilingY)
                _actorRoot.transform.position += Vector3.down * (highest - _smillyCeilingY);
        }

        private void SpawnMarce(GameObject source)
        {
            if (source == null) return;
            GameObject actor = CreateActorVisual(source);
            Animator animator = actor.GetComponentInChildren<Animator>();
            if (animator != null)
                ConfigureAnimator(animator.gameObject, animator.runtimeAnimatorController, "Pose", false, 0f, 0f);

            var viewport = new Vector2(Random.Range(marceViewportX.x, marceViewportX.y), 0.5f);
            PlaceActorEuler(viewport, Random.Range(marceDepth.x, marceDepth.y), 1.5f, Vector3.zero);
            FaceActorTowardCamera(Quaternion.identity);
            if (!GroundActor()) { ClearActor(); return; }
            _actorRoot.GetComponent<Light>().enabled = false;
            AddMarceFaceFill(actor, marceFaceFillRange, marceFaceFillIntensity);
            SetActorVisible(true);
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

        private void AddMarceFaceFill(GameObject actor, float fillRange, float fillIntensity)
        {
            if (_actorRoot == null || fillIntensity <= 0f) return;
            Renderer head = null;
            foreach (Renderer renderer in actor.GetComponentsInChildren<Renderer>(true))
            {
                if (string.Equals(renderer.name, "Ymr-Head", System.StringComparison.OrdinalIgnoreCase)) { head = renderer; break; }
            }
            if (head == null) return;

            AddFaceFill(head.bounds.center, fillRange, fillIntensity);
        }

        private void AddFaceFill(Vector3 facePosition, float fillRange, float fillIntensity)
        {
            GameObject fillObject = new GameObject("MenuActorFaceFill");
            fillObject.transform.SetParent(_actorRoot.transform, true);
            fillObject.transform.position = facePosition + (menuCamera.transform.position - facePosition).normalized * 0.35f;
            Light fill = fillObject.AddComponent<Light>();
            fill.type = LightType.Point;
            fill.color = new Color(1f, 0.9f, 0.78f);
            fill.intensity = Mathf.Max(0f, fillIntensity);
            fill.range = Mathf.Max(0.1f, fillRange);
            fill.shadows = LightShadows.None;
        }

        private GameObject CreateActorVisual(GameObject source)
        {
            GameObject root = new GameObject("MenuActor_" + source.name);
            root.hideFlags = HideFlags.DontSave;
            _actorRoot = root;
            root.transform.SetParent(menuCamera.transform, false);
            Light fill = root.AddComponent<Light>();
            fill.type = LightType.Point;
            fill.color = new Color(0.62f, 0.72f, 0.9f);
            fill.intensity = Mathf.Max(0f, actorFillIntensity);
            fill.range = Mathf.Max(0.1f, actorFillRange);
            fill.shadows = LightShadows.None;
            GameObject actor = Instantiate(source);
            actor.name = source.name;
            actor.transform.SetParent(root.transform, false);
            DisableGameplayComponents(actor);
            _actorInstance = actor;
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
            _smillyCeilingActive = false;
            if (_actorRoot != null)
            {
                _actorRoot.SetActive(false);
                Destroy(_actorRoot);
            }
            _actorRoot = null;
            _actorInstance = null;
            _actorRenderers.Clear();
        }

        private void SetFlickerDark(bool dark)
        {
            if (_fadeSurface == null) return;
            Color color = _fadeBaseColor;
            color.a = dark ? Mathf.Max(_fadeBaseColor.a, flickerFadeAlpha) : _fadeBaseColor.a;
            _fadeSurface.color = color;
        }

        private void PulseOneLight()
        {
            if (_lights.Count == 0) return;
            LightState state = _lights[Random.Range(0, _lights.Count)];
            if (state.Light == null) return;
            state.Light.intensity = Random.value < 0.7f ? 0f : state.Intensity * Random.Range(1.15f, 1.45f);
        }

        private void RestoreDimmedLights()
        {
            foreach (LightState state in _lights)
                if (state.Light != null) state.Light.intensity = state.Intensity * darkenMultiplier;
        }

        private void EndAtmosphere()
        {
            if (_routine != null) StopCoroutine(_routine);
            _routine = null;
            if (_actorRoutine != null) StopCoroutine(_actorRoutine);
            _actorRoutine = null;
            SetScreenOff(false);
            foreach (LightState state in _lights)
            {
                if (state.Light == null) continue;
                state.Light.intensity = state.Intensity;
                state.Light.enabled = state.Enabled;
            }
            _lights.Clear();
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
            RestoreDimmedLights();
            ClearActor();
        }

        private void OnDisable()
        {
            _menuVisible = false;
            EndAtmosphere();
        }

        private void OnDestroy() => EndAtmosphere();
    }
}
