using System.Collections.Generic;
using NightShiftJanitor.Gameplay.Stress;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// While the main breaker is down (the building is dark), lists the small carried items the player can see
    /// (<see cref="WorldItemPickup.GlowsInDarkness"/>: flashlight, teddy, Python book, cola...; never the cart, broom,
    /// mop or trash) into <see cref="InteractionHighlight.InDarkness"/>, so they glow and can be found again. Only items
    /// within <see cref="range"/> and in line of sight: the glow does not show things through walls.
    /// Added to the player by PlayerInteraction.
    /// </summary>
    public sealed class InteractionHighlightDriver : MonoBehaviour
    {
        [SerializeField, Min(1f)] private float range = 10f;
        [SerializeField, Min(0.05f)] private float refreshSeconds = 0.2f;
        [SerializeField, Min(0.05f)] private float fadeSeconds = 0.6f;

        private Transform _view;
        private float _nextRefresh;
        private readonly Dictionary<WorldItemPickup, List<Renderer>> _renderers = new Dictionary<WorldItemPickup, List<Renderer>>();
        private readonly List<WorldItemPickup> _gone = new List<WorldItemPickup>();
        private static readonly RaycastHit[] Hits = new RaycastHit[16];

        public void SetView(Transform view) => _view = view;

        /// <summary>The breaker is down: the snatcher outage or the night-hunt blackout cut the building's power.</summary>
        public static bool PowerIsOut => LightSwitchInteract.AnyBreakerCut || SnatcherPowerOutage.Active?.HasPowerCut == true;

        private void LateUpdate()
        {
            bool dark = PowerIsOut && _view != null;
            InteractionHighlight.DarknessFade = Mathf.MoveTowards(InteractionHighlight.DarknessFade, dark ? 1f : 0f,
                Time.unscaledDeltaTime / fadeSeconds);
            if (InteractionHighlight.DarknessFade <= 0f)
            {
                if (InteractionHighlight.InDarkness.Count > 0) InteractionHighlight.InDarkness.Clear();
                return;
            }
            if (Time.unscaledTime < _nextRefresh) return;
            _nextRefresh = Time.unscaledTime + refreshSeconds;
            if (dark) Refresh();   // while fading out, keep the last list
        }

        private void Refresh()
        {
            InteractionHighlight.InDarkness.Clear();
            Vector3 eye = _view.position;
            foreach (WorldItemPickup pickup in WorldItemPickup.Active)
            {
                if (pickup == null || !pickup.isActiveAndEnabled || !pickup.GlowsInDarkness) continue;
                List<Renderer> renderers = RenderersOf(pickup);
                if (renderers.Count == 0 || !TryBounds(renderers, out Bounds bounds)) continue;
                if ((bounds.center - eye).sqrMagnitude > range * range) continue;
                Transform root = pickup.PersistenceRoot.transform;
                if (!InSight(eye, bounds.center, root) && !InSight(eye, bounds.center + Vector3.up * bounds.extents.y, root)) continue;
                InteractionHighlight.InDarkness.AddRange(renderers);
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
            InteractionHighlight.InDarkness.Clear();
            InteractionHighlight.DarknessFade = 0f;
        }
    }
}
