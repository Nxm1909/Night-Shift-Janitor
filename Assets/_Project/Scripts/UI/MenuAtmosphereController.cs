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
        private enum ActorKind { None, Snatcher, Smilly, Marce }

        [Header("Shared")]
        [SerializeField] private Camera menuCamera;
        [SerializeField, Min(1f)] private float minRevealInterval = 8f;
        [SerializeField, Min(1f)] private float maxRevealInterval = 16f;
        [SerializeField, Range(0.1f, 1f)] private float darkenMultiplier = 0.62f;
        [SerializeField, Range(0f, 2f)] private float cameraSwayDegrees = 0.65f;
        [SerializeField, Range(0f, 1f)] private float flickerFadeAlpha = 0.85f;
        [SerializeField] private Vector2 actorHoldSeconds = new Vector2(1f, 2.2f);
        [SerializeField, Min(0f)] private float actorFillIntensity = 0.45f;
        [SerializeField, Min(0.1f)] private float actorFillRange = 3.5f;

        [Header("Event mix")]
        [SerializeField, Range(0f, 1f)] private float emptyFlickerChance = 0.42f;
        [SerializeField, Range(0f, 1f)] private float smillyChance = 0.18f;
        [SerializeField, Range(0f, 1f)] private float marceChance = 0.14f;

        [Header("Snatcher")]
        [SerializeField] private GameObject snatcherVisual;
        [SerializeField] private RuntimeAnimatorController snatcherAnimator;
        [SerializeField] private Rect[] snatcherViewportRegions =
        {
            new Rect(0.4795f, 0.3973f, 0.0322f, 0.0842f),
            new Rect(0.5423f, 0.0886f, 0.1144f, 0.4948f)
        };
        [SerializeField] private Vector2 snatcherFarDepth = new Vector2(11f, 15f);
        [SerializeField] private Vector2 snatcherNearDepth = new Vector2(4.5f, 7f);
        [SerializeField, Min(0.1f)] private float snatcherScale = 1.5f;
        [SerializeField] private string[] snatcherFarPoses =
        {
            "WA_Pose_00_Weep", "WA_Pose_01_Lurk", "WA_Pose_02_Crawl", "WA_Pose_03_Stalk"
        };
        [SerializeField] private string[] snatcherNearPoses =
        {
            "WA_Pose_04_Charge", "WA_Pose_05_Lunge", "WA_Pose_06_Snatch"
        };

        [Header("Smilly (first-entry ceiling reveal)")]
        [SerializeField] private GameObject smillyVisual;
        [SerializeField] private RuntimeAnimatorController smillyAnimator;
        [SerializeField] private string smillyState = "ArmatureAction";
        [SerializeField] private Vector3 smillyCeilingEuler = new Vector3(3.62f, 180f, 180f);
        [SerializeField] private Vector2 smillyCeilingViewport = new Vector2(0.75f, 0.86f);
        [SerializeField, Min(0.1f)] private float smillyCeilingDepth = 5.5f;
        [SerializeField, Min(0.1f)] private float smillyCeilingScale = 1.5f;

        [Header("Marce peeking")]
        [SerializeField] private GameObject marceVisual;
        [SerializeField] private RuntimeAnimatorController marceAnimator;
        [SerializeField] private Material marceBearMaterial;
        [SerializeField] private Material marceBodyMaterial;
        [SerializeField] private Material marceHeadMaterial;
        [SerializeField, Min(0f)] private float marceBearFillIntensity = 0.5f;
        [SerializeField, Min(0.1f)] private float marceBearFillRange = 1.2f;
        [SerializeField] private Rect[] marcePeekRegions =
        {
            new Rect(0.4795f, 0.3973f, 0.0322f, 0.0842f),
            new Rect(0.5423f, 0.0886f, 0.1144f, 0.4948f)
        };
        [SerializeField] private Vector2 marceLeftAnchor = new Vector2(0.42f, 0.36f);
        [SerializeField] private float marceLeftDepth = 7.2f;
        [SerializeField] private float marceLeftRoll = 55f;
        [SerializeField] private Vector2 marceRightAnchor = new Vector2(0.665f, 0.30f);
        [SerializeField] private float marceRightDepth = 6f;
        [SerializeField] private float marceRightRoll = -18f;
        [SerializeField] private Vector2 marceRightPeekPoint = new Vector2(0.605f, 0.40f);
        [SerializeField] private Vector2 marcePeekYaw = new Vector2(0f, 6f);
        [SerializeField] private float marceFacingYawOffset = 0f;
        [SerializeField] private Vector2 marceLeftRevealPoint = new Vector2(0.46f, 0.4394f);
        [SerializeField] private Vector2 marceRightRevealPoint = new Vector2(0.905f, 0.3387f);
        [SerializeField, Min(0f)] private float marceFaceFillIntensity = 0.9f;
        [SerializeField, Min(0.1f)] private float marceFaceFillRange = 1.4f;

        private readonly List<LightState> _lights = new List<LightState>();
        private readonly List<Renderer> _actorRenderers = new List<Renderer>();
        private GameObject _actorRoot;
        private GameObject _actorInstance;
        private bool _smillyCeilingActive;
        private float _smillyCeilingY;
        private Coroutine _routine;
        private bool _menuVisible;
        private bool _cameraPoseCached;
        private Vector3 _cameraStartLocalPosition;
        private Quaternion _cameraStartLocalRotation;
        private Image _fadeSurface;
        private Color _fadeBaseColor;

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

        private void BeginAtmosphere()
        {
            if (menuCamera == null) menuCamera = GetComponent<Camera>();
            if (menuCamera == null)
            {
                Debug.LogWarning("[MenuAtmosphereController] Assign the menu camera to enable the menu atmosphere.", this);
                return;
            }

            if (_fadeSurface != null) _fadeBaseColor = _fadeSurface.color;
            _cameraStartLocalPosition = menuCamera.transform.localPosition;
            _cameraStartLocalRotation = menuCamera.transform.localRotation;
            _cameraPoseCached = true;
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
                if (lightSource == null || lightSource.type == LightType.Rectangle || lightSource.type == LightType.Directional) continue;
                Vector3 view = menuCamera.WorldToViewportPoint(lightSource.transform.position);
                if (view.z <= 0f || view.x < -0.15f || view.x > 1.15f || view.y < -0.2f || view.y > 1.2f) continue;
                if (Vector3.Distance(menuCamera.transform.position, lightSource.transform.position) > 35f) continue;

                _lights.Add(new LightState { Light = lightSource, Intensity = lightSource.intensity, Enabled = lightSource.enabled });
                lightSource.intensity *= darkenMultiplier;
            }
        }

        private IEnumerator AtmosphereLoop()
        {
            while (_menuVisible)
            {
                yield return new WaitForSecondsRealtime(Random.Range(minRevealInterval, Mathf.Max(minRevealInterval, maxRevealInterval)));
                if (!_menuVisible) yield break;

                ActorKind kind = ChooseActorKind();
                SpawnActor(kind);

                if (kind != ActorKind.None)
                {
                    // Reveal the actor once before the flicker chain so it is not hidden behind the first dark pulse.
                    SetFlickerDark(false);
                    RestoreDimmedLights();
                    yield return new WaitForSecondsRealtime(Random.Range(0.18f, 0.35f));
                }

                int pulses = kind == ActorKind.None ? Random.Range(2, 5) : Random.Range(4, 8);
                for (int i = 0; i < pulses && _menuVisible; i++)
                {
                    SetFlickerDark(true);
                    PulseOneLight();
                    yield return new WaitForSecondsRealtime(Random.Range(0.07f, 0.14f));
                    SetFlickerDark(false);
                    RestoreDimmedLights();
                    yield return new WaitForSecondsRealtime(Random.Range(0.06f, 0.16f));
                }

                if (!_menuVisible) yield break;
                if (kind != ActorKind.None)
                {
                    // Keep the actor visible through the final illuminated beat before removing it.
                    SetFlickerDark(false);
                    RestoreDimmedLights();
                    yield return new WaitForSecondsRealtime(Random.Range(actorHoldSeconds.x, actorHoldSeconds.y));
                }
                ClearActor();
            }
        }

        private ActorKind ChooseActorKind()
        {
            if (Random.value < emptyFlickerChance) return ActorKind.None;

            float remaining = Mathf.Max(0.0001f, 1f - emptyFlickerChance);
            float snatcherWeight = Mathf.Max(0f, remaining - smillyChance - marceChance);
            float total = snatcherWeight + smillyChance + marceChance;
            if (total <= 0f) return ActorKind.None;

            float roll = Random.value * total;
            if (roll < snatcherWeight) return ActorKind.Snatcher;
            roll -= snatcherWeight;
            if (roll < smillyChance) return ActorKind.Smilly;
            return ActorKind.Marce;
        }

        private void SpawnActor(ActorKind kind)
        {
            ClearActor();
            switch (kind)
            {
                case ActorKind.Snatcher: SpawnSnatcher(); break;
                case ActorKind.Smilly: SpawnSmilly(); break;
                case ActorKind.Marce: SpawnMarce(); break;
            }
        }

        private void SpawnSnatcher()
        {
            if (snatcherVisual == null) return;
            GameObject actor = CreateActorVisual(snatcherVisual);
            if (actor == null) return;

            bool near = Random.value >= 0.5f;
            Rect region = GetSnatcherRegion(near ? 1 : 0);
            Vector2 viewport = RegionPoint(region);
            float depth = Random.Range(near ? snatcherNearDepth.x : snatcherFarDepth.x,
                near ? snatcherNearDepth.y : snatcherFarDepth.y);
            string pose = Pick(near ? snatcherNearPoses : snatcherFarPoses);

            PlaceActor(viewport, depth, snatcherScale, Random.Range(-18f, 18f));
            ConfigureAnimator(actor, snatcherAnimator, pose, false, 0f, 0f);
            FaceActorTowardCamera(Quaternion.identity);
            foreach (Transform bone in actor.GetComponentsInChildren<Transform>())
            {
                if (bone.name != "mixamorig:Head") continue;
                Vector3 forward = Vector3.ProjectOnPlane(bone.forward, Vector3.up);
                Vector3 target = Vector3.ProjectOnPlane(menuCamera.transform.position - bone.position, Vector3.up);
                if (forward.sqrMagnitude > 0.0001f && target.sqrMagnitude > 0.0001f)
                    _actorRoot.transform.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(forward, target, Vector3.up), Vector3.up)
                        * _actorRoot.transform.rotation;
                break;
            }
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
            FaceActorTowardCamera(Quaternion.Euler(smillyCeilingEuler.x, 0f, smillyCeilingEuler.z));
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

        private void LateUpdate() => KeepSmillyBelowCeiling();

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

        private void SpawnMarce()
        {
            if (marceVisual == null) return;
            GameObject actor = CreateActorVisual(marceVisual);
            if (actor == null) return;

            ApplyMarceMaterials(actor);
            int regionIndex = marcePeekRegions != null && marcePeekRegions.Length > 0
                ? Random.Range(0, Mathf.Min(2, marcePeekRegions.Length))
                : 0;
            Rect region = marcePeekRegions != null && marcePeekRegions.Length > 0
                ? marcePeekRegions[regionIndex]
                : new Rect(0.4795f, 0.3973f, 0.0322f, 0.0842f);
            float depth = regionIndex == 0 ? marceLeftDepth : marceRightDepth;
            float yaw = Random.Range(marcePeekYaw.x, marcePeekYaw.y);

            // Upright full-body reveal: unit gameplay scale, fitted inside the chosen region.
            PlaceActorEuler(region.center, depth, 1f, new Vector3(0f, yaw, 0f));
            FaceMarceTowardCamera();
            ConfigureAnimator(actor, marceAnimator, "Holding Bear", false, 0f, 0f);
            ApplyMarceBearRig(actor);
            AddMarceBearFill(actor);
            AddMarceFaceFill(actor, marceFaceFillRange, marceFaceFillIntensity * 0.5f);
            SetActorVisible(true);
            Vector2 reveal = regionIndex == 0 ? marceLeftRevealPoint : marceRightRevealPoint;
            FitMarceUprightInRegion(actor, region, depth, yaw, reveal);
            FaceMarceTowardCamera();
        }

        private void FaceMarceTowardCamera()
        {
            if (_actorRoot == null) return;
            Vector3 direction = menuCamera.transform.position - _actorRoot.transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f) return;
            _actorRoot.transform.rotation = Quaternion.LookRotation(direction.normalized, Vector3.up)
                * Quaternion.Euler(0f, marceFacingYawOffset, 0f);
        }
        private void FitMarceUprightInRegion(GameObject actor, Rect region, float depth, float yaw, Vector2 reveal)
        {
            if (_actorRoot == null || actor == null) return;

            Rect view = MarceViewportBounds(actor);
            float overflow = Mathf.Max(view.height / Mathf.Max(0.0001f, region.height),
                                       view.width / Mathf.Max(0.0001f, region.width));
            if (overflow > 0.97f)
            {
                depth *= overflow / 0.95f;
                PlaceActorEuler(region.center, depth, 1f, new Vector3(0f, yaw, 0f));
                view = MarceViewportBounds(actor);
            }

            Vector3 target = menuCamera.ViewportToWorldPoint(new Vector3(reveal.x, reveal.y, depth));
            Vector3 now = menuCamera.ViewportToWorldPoint(new Vector3(view.center.x, view.center.y, depth));
            _actorRoot.transform.position += target - now;
        }
        private Rect MarceViewportBounds(GameObject actor)
        {
            bool has = false;
            Bounds combined = default;
            foreach (Renderer renderer in actor.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.name != "YMr-Body" && renderer.name != "Ymr-Head" && renderer.name != "Hmb") continue;
                Bounds b = BakedBounds(renderer);
                if (!has) { combined = b; has = true; }
                else combined.Encapsulate(b);
            }
            if (!has) return new Rect(0f, 0f, 0f, 0f);

            float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = combined.center + Vector3.Scale(combined.extents, new Vector3(
                    (i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 viewport = menuCamera.WorldToViewportPoint(corner);
                minX = Mathf.Min(minX, viewport.x);
                minY = Mathf.Min(minY, viewport.y);
                maxX = Mathf.Max(maxX, viewport.x);
                maxY = Mathf.Max(maxY, viewport.y);
            }
            return new Rect(minX, minY, maxX - minX, maxY - minY);
        }

        private static Bounds BakedBounds(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned && skinned.sharedMesh != null)
            {
                Mesh baked = new Mesh();
                skinned.BakeMesh(baked, true);
                Bounds local = baked.bounds;
                Destroy(baked);
                Vector3 center = skinned.transform.TransformPoint(local.center);
                Vector3 size = Vector3.Scale(local.size, skinned.transform.lossyScale);
                return new Bounds(center, size);
            }
            return renderer.bounds;
        }

        private void AlignMarceHeadToRegion(GameObject actor, Rect region, float depth)
        {
            if (_actorRoot == null || actor == null) return;
            Renderer head = null;
            foreach (Renderer renderer in actor.GetComponentsInChildren<Renderer>(true))
                if (renderer.name == "Ymr-Head") { head = renderer; break; }
            if (head == null) return;

            Bounds bounds = head.bounds;
            float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3(
                    (i & 1) == 0 ? -1f : 1f,
                    (i & 2) == 0 ? -1f : 1f,
                    (i & 4) == 0 ? -1f : 1f));
                Vector3 viewport = menuCamera.WorldToViewportPoint(corner);
                minX = Mathf.Min(minX, viewport.x);
                minY = Mathf.Min(minY, viewport.y);
                maxX = Mathf.Max(maxX, viewport.x);
                maxY = Mathf.Max(maxY, viewport.y);
            }

            float targetX = region.center.x;
            float targetY = region.center.y;
            Vector3 current = menuCamera.ViewportToWorldPoint(new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, depth));
            Vector3 target = menuCamera.ViewportToWorldPoint(new Vector3(targetX, targetY, depth));
            _actorRoot.transform.position += target - current;
        }

        private void AlignMarceHeadToPoint(GameObject actor, Vector2 viewport, float depth)
        {
            if (_actorRoot == null || actor == null) return;
            Renderer head = null;
            foreach (Renderer renderer in actor.GetComponentsInChildren<Renderer>(true))
                if (renderer.name == "Ymr-Head") { head = renderer; break; }
            if (head == null) return;

            Vector3 target = menuCamera.ViewportToWorldPoint(new Vector3(viewport.x, viewport.y, depth));
            Vector3 current = menuCamera.ViewportToWorldPoint(menuCamera.WorldToViewportPoint(head.bounds.center));
            _actorRoot.transform.position += target - current;
        }

        private void AddMarceFaceFill(GameObject actor, float fillRange, float fillIntensity)
        {
            if (_actorRoot == null || fillIntensity <= 0f) return;
            Renderer head = null;
            foreach (Renderer renderer in actor.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.name == "Ymr-Head") { head = renderer; break; }
            }
            if (head == null) return;

            GameObject fillObject = new GameObject("MarceFaceFill");
            fillObject.transform.SetParent(_actorRoot.transform, true);
            fillObject.transform.position = head.bounds.center + head.transform.forward * 0.25f;
            Light fill = fillObject.AddComponent<Light>();
            fill.type = LightType.Point;
            fill.color = new Color(1f, 0.9f, 0.78f);
            fill.intensity = Mathf.Max(0f, fillIntensity);
            fill.range = Mathf.Max(0.1f, fillRange);
            fill.shadows = LightShadows.None;
        }

        private static void ApplyMarceBearRig(GameObject actor)
        {
            Transform rig = actor.transform.Find("Hmb-Rig-Body");
            if (rig == null) return;
            rig.localPosition = new Vector3(0f, 0.84f, 0.13f);
            rig.localEulerAngles = new Vector3(285f, 180f, 180f);
            rig.localScale = new Vector3(0.9f, 0.9f, 0.9f);
        }

        private void AddMarceBearFill(GameObject actor)
        {
            if (_actorRoot == null || marceBearFillIntensity <= 0f) return;
            Renderer bear = null;
            foreach (Renderer renderer in actor.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.name == "Hmb") { bear = renderer; break; }
            }
            if (bear == null) return;

            GameObject fillObject = new GameObject("MarceBearFill");
            fillObject.transform.SetParent(_actorRoot.transform, true);
            fillObject.transform.position = bear.bounds.center;
            Light fill = fillObject.AddComponent<Light>();
            fill.type = LightType.Point;
            fill.color = new Color(1f, 0.87f, 0.72f);
            fill.intensity = Mathf.Max(0f, marceBearFillIntensity);
            fill.range = Mathf.Max(0.1f, marceBearFillRange);
            fill.shadows = LightShadows.None;
        }

        private void ApplyMarceMaterials(GameObject actor)
        {
            foreach (Renderer renderer in actor.GetComponentsInChildren<Renderer>(true))
            {
                switch (renderer.name)
                {
                    case "Hmb":
                        if (marceBearMaterial != null) renderer.sharedMaterial = marceBearMaterial;
                        break;
                    case "YMr-Body":
                        if (marceBodyMaterial != null) renderer.sharedMaterial = marceBodyMaterial;
                        break;
                    case "Ymr-Hair":
                    case "Ymr-Head":
                    case "Ymr-Inside":
                        if (marceHeadMaterial != null) renderer.sharedMaterial = marceHeadMaterial;
                        break;
                }
            }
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

        private void PlaceActor(Vector2 viewport, float depth, float scale, float yawOffset)
        {
            PlaceActorEuler(viewport, depth, scale, new Vector3(0f, 180f + yawOffset, 0f));
        }

        private void PlaceActorEuler(Vector2 viewport, float depth, float scale, Vector3 euler)
        {
            if (_actorRoot == null) return;
            Vector3 world = menuCamera.ViewportToWorldPoint(new Vector3(viewport.x, viewport.y, depth));
            _actorRoot.transform.localPosition = menuCamera.transform.InverseTransformPoint(world);
            _actorRoot.transform.localRotation = Quaternion.Euler(euler);
            _actorRoot.transform.localScale = Vector3.one * scale;
        }

        private void AlignActorHead(GameObject actor, Vector2 viewport, float depth)
        {
            if (_actorRoot == null || actor == null) return;
            Renderer head = null;
            foreach (Renderer renderer in actor.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.name == "Ymr-Head") { head = renderer; break; }
            }
            if (head == null) return;
            Vector3 target = menuCamera.ViewportToWorldPoint(new Vector3(viewport.x, viewport.y, depth));
            _actorRoot.transform.position += target - GetRendererCenter(head);
        }

        private static Vector3 GetRendererCenter(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned)
            {
                Mesh baked = new Mesh();
                skinned.BakeMesh(baked, true);
                Vector3 center = skinned.transform.TransformPoint(baked.bounds.center);
                Destroy(baked);
                return center;
            }
            return renderer.bounds.center;
        }

        private void CenterActorOnViewport(Vector2 viewport, float depth)
        {
            if (_actorRoot == null || _actorRenderers.Count == 0) return;
            Bounds bounds = _actorRenderers[0] != null ? _actorRenderers[0].bounds : default;
            bool hasBounds = _actorRenderers[0] != null;
            for (int i = 1; i < _actorRenderers.Count; i++)
            {
                if (_actorRenderers[i] == null) continue;
                if (!hasBounds) { bounds = _actorRenderers[i].bounds; hasBounds = true; }
                else bounds.Encapsulate(_actorRenderers[i].bounds);
            }
            if (!hasBounds) return;
            Vector3 target = menuCamera.ViewportToWorldPoint(new Vector3(viewport.x, viewport.y, depth));
            _actorRoot.transform.position += target - bounds.center;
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

        private Rect GetSnatcherRegion(int index)
        {
            if (snatcherViewportRegions == null || snatcherViewportRegions.Length == 0)
                return new Rect(0.45f, 0.30f, 0.10f, 0.25f);
            return snatcherViewportRegions[Mathf.Clamp(index, 0, snatcherViewportRegions.Length - 1)];
        }

        private static Vector2 RegionPoint(Rect region)
        {
            return new Vector2(
                Mathf.Lerp(region.xMin, region.xMax, Random.Range(0.3f, 0.7f)),
                Mathf.Lerp(region.yMin, region.yMax, Random.Range(0.3f, 0.7f)));
        }

        private static string Pick(string[] values)
        {
            if (values == null || values.Length == 0) return null;
            return values[Random.Range(0, values.Length)];
        }

        private void SetActorVisible(bool visible)
        {
            foreach (Renderer renderer in _actorRenderers)
                if (renderer != null) renderer.enabled = visible;
        }

        private void ClearActor()
        {
            _smillyCeilingActive = false;
            if (_actorRoot != null) Destroy(_actorRoot);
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
            _fadeBaseColor = default;
        }

        private void OnDisable()
        {
            _menuVisible = false;
            EndAtmosphere();
        }

        private void OnDestroy() => EndAtmosphere();
    }
}
