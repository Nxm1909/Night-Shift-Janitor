using System.Collections.Generic;
using NightShiftJanitor.Gameplay.Stress;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// Lists the small carried items the player can see (<see cref="WorldItemPickup.GlowsInDarkness"/>: flashlight,
    /// teddy, Python book, cola...; never the cart, broom, mop or trash) that lie in the dark into
    /// <see cref="InteractionHighlight.InDarkness"/>, so they glow softly and a dropped item can be found again. In the
    /// dark means: the main breaker is down, or no lamp reaches the item (every room light switched off, a dark corner).
    /// Lamps are estimated from the enabled Light components (range, cone, falloff, a wall in between); the player's
    /// own flashlight and the item's own light do not count, so the glow does not blink as the beam sweeps past.
    /// Only items within <see cref="range"/> and in line of sight: the glow does not show things through walls.
    /// Added to the player by PlayerInteraction.
    /// </summary>
    public sealed class InteractionHighlightDriver : MonoBehaviour
    {
        [SerializeField, Min(1f)] private float range = 10f;
        [SerializeField, Min(0.05f)] private float refreshSeconds = 0.2f;
        [SerializeField, Min(0.05f)] private float fadeSeconds = 0.6f;
        [Tooltip("Estimated light at the item (intensity / distance², with the light's range falloff) below which it glows.")]
        [SerializeField, Min(0f)] private float litThreshold = 0.08f;
        [SerializeField, Min(0.2f)] private float lightListSeconds = 1.5f;

        private Transform _view;
        private float _nextRefresh;
        private readonly Dictionary<WorldItemPickup, List<Renderer>> _renderers = new Dictionary<WorldItemPickup, List<Renderer>>();
        private readonly List<WorldItemPickup> _gone = new List<WorldItemPickup>();
        private readonly List<Renderer> _found = new List<Renderer>();
        private Light[] _lights = new Light[0];
        private float _nextLightList;
        private bool _glow;
        private static readonly RaycastHit[] Hits = new RaycastHit[16];

        public void SetView(Transform view) => _view = view;

        /// <summary>The breaker is down: the snatcher outage or the night-hunt blackout cut the building's power.</summary>
        public static bool PowerIsOut => LightSwitchInteract.AnyBreakerCut || SnatcherPowerOutage.Active?.HasPowerCut == true;

        private void LateUpdate()
        {
            if (_view == null) _glow = false;
            else if (Time.unscaledTime >= _nextRefresh)
            {
                _nextRefresh = Time.unscaledTime + refreshSeconds;
                Refresh();
            }
            InteractionHighlight.DarknessFade = Mathf.MoveTowards(InteractionHighlight.DarknessFade, _glow ? 1f : 0f,
                Time.unscaledDeltaTime / fadeSeconds);
            if (InteractionHighlight.DarknessFade <= 0f && InteractionHighlight.InDarkness.Count > 0)
                InteractionHighlight.InDarkness.Clear();
        }

        private void Refresh()
        {
            _found.Clear();
            bool powerOut = PowerIsOut;
            if (!powerOut && Time.unscaledTime >= _nextLightList)
            {
                _nextLightList = Time.unscaledTime + lightListSeconds;
                _lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            }
            Vector3 eye = _view.position;
            foreach (WorldItemPickup pickup in WorldItemPickup.Active)
            {
                if (pickup == null || !pickup.isActiveAndEnabled || !pickup.GlowsInDarkness) continue;
                List<Renderer> renderers = RenderersOf(pickup);
                if (renderers.Count == 0 || !TryBounds(renderers, out Bounds bounds)) continue;
                if ((bounds.center - eye).sqrMagnitude > range * range) continue;
                Transform root = pickup.PersistenceRoot.transform;
                if (!InSight(eye, bounds.center, root) && !InSight(eye, bounds.center + Vector3.up * bounds.extents.y, root)) continue;
                if (!powerOut && IsLit(bounds.center + Vector3.up * bounds.extents.y, root)) continue;
                _found.AddRange(renderers);
            }
            // Nothing left to glow: keep the last list while it fades out.
            _glow = _found.Count > 0;
            if (_glow)
            {
                InteractionHighlight.InDarkness.Clear();
                InteractionHighlight.InDarkness.AddRange(_found);
            }
            // Forget picked-up / destroyed items.
            _gone.Clear();
            foreach (var entry in _renderers) if (entry.Key == null) _gone.Add(entry.Key);
            foreach (var key in _gone) _renderers.Remove(key);
        }

        private List<Renderer> RenderersOf(WorldItemPickup pickup)
        {
            if (!_renderers.TryGetValue(pickup, out var list) || list.Exists(r => r == null))
            {
                list ??= new List<Renderer>();
                InteractionHighlight.Collect(pickup, list, append: false);
                _renderers[pickup] = list;
            }
            return list;
        }

        private static bool TryBounds(List<Renderer> renderers, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            foreach (Renderer renderer in renderers)
            {
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                if (!any) { bounds = renderer.bounds; any = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            return any;
        }

        /// <summary>
        /// Whether the lamps around light the point enough to see the item: the sum over enabled point and spot lights
        /// of intensity / distance² (URP's smooth range falloff, inside the cone, no wall in between) reaches
        /// <see cref="litThreshold"/>. The moon (directional) and the player's and the item's own lights do not count.
        /// </summary>
        private bool IsLit(Vector3 point, Transform item)
        {
            float light = 0f;
            foreach (Light lamp in _lights)
            {
                if (lamp == null || !lamp.isActiveAndEnabled || lamp.intensity <= 0f) continue;
                if (lamp.type != LightType.Point && lamp.type != LightType.Spot) continue;
                Transform at = lamp.transform;
                if (at.IsChildOf(transform) || at.IsChildOf(item)) continue;
                Vector3 toPoint = point - at.position;
                float distance = toPoint.magnitude;
                if (distance >= lamp.range || distance < 1e-3f) continue;
                if (lamp.type == LightType.Spot && Vector3.Angle(at.forward, toPoint) > lamp.spotAngle * 0.5f) continue;
                float window = 1f - (distance / lamp.range) * (distance / lamp.range);
                float amount = lamp.intensity * window * window / Mathf.Max(distance * distance, 0.25f);
                if (amount < litThreshold * 0.1f) continue;
                // A lamp behind a wall lights the next room, not this one. Start a little out of the fitting.
                Vector3 direction = toPoint / distance;
                float skip = Mathf.Min(0.3f, distance * 0.5f);
                if (!InSight(at.position + direction * skip, point, item)) continue;
                light += amount;
                if (light >= litThreshold) return true;
            }
            return false;
        }

        /// <summary>Nothing solid between the eye and the point except the item itself and the player.</summary>
        private bool InSight(Vector3 eye, Vector3 point, Transform item)
        {
            Vector3 delta = point - eye;
            float distance = delta.magnitude;
            if (distance < 0.01f) return true;
            int count = Physics.RaycastNonAlloc(eye, delta / distance, Hits, distance, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Transform hit = Hits[i].transform;
                if (hit == null || hit.IsChildOf(item) || hit.IsChildOf(transform)) continue;
                return false;
            }
            return true;
        }

        private void OnDisable()
        {
            _glow = false;
            InteractionHighlight.InDarkness.Clear();
            InteractionHighlight.DarknessFade = 0f;
        }
    }
}
