using System;
using System.Collections.Generic;
using NightShiftJanitor.Core.Interfaces;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// What the screen-space outline (GuidanceOutlineRendererFeature) draws besides the tutorial guidance:
    /// - <see cref="Hovered"/>: the object under the crosshair whose [E] prompt is showing, so it is clear which of two
    ///   close things (cart / broom / mop...) E will take. Set every frame by PlayerInteraction; a frame without a call
    ///   clears it.
    /// - <see cref="InDarkness"/>: while the main breaker is down, small carried items lying in view (flashlight, teddy,
    ///   Python book, cola...), filled by <see cref="InteractionHighlightDriver"/>.
    /// Only mesh renderers of the object itself count: never other interactables nested in it, never outline helpers.
    /// </summary>
    public static class InteractionHighlight
    {
        public static readonly List<Renderer> Hovered = new List<Renderer>();
        public static readonly List<Renderer> InDarkness = new List<Renderer>();
        /// <summary>0..1, eases in when the power goes and out when it comes back.</summary>
        public static float DarknessFade { get; internal set; }

        private const float MaxRendererSize = 6f;   // never outline a whole room
        private static Component _hoverOwner;
        private static int _hoverFrame = -10, _hoverCollectedFrame;

        public static bool HasHover => Hovered.Count > 0 && Time.frameCount - _hoverFrame <= 1;
        public static bool HasDarkness => InDarkness.Count > 0 && DarknessFade > 0.001f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Hovered.Clear();
            InDarkness.Clear();
            DarknessFade = 0f;
            _hoverOwner = null;
            _hoverFrame = -10;
        }

        /// <summary>The interactable under the crosshair this frame (null: nothing).</summary>
        public static void SetHover(Component target)
        {
            _hoverFrame = Time.frameCount;
            if (target == null)
            {
                _hoverOwner = null;
                Hovered.Clear();
                return;
            }
            // Same target: refresh now and then (a tool put into the cart, a mesh swapped) instead of every frame.
            if (ReferenceEquals(target, _hoverOwner) && Time.frameCount - _hoverCollectedFrame < 30 && AllAlive(Hovered)) return;
            _hoverOwner = target;
            _hoverCollectedFrame = Time.frameCount;
            Collect(target, Hovered, append: false);
        }

        /// <summary>The mesh renderers that show <paramref name="target"/> (a WorldItemPickup counts from its root).</summary>
        public static void Collect(Component target, List<Renderer> into, bool append)
        {
            if (!append) into.Clear();
            if (target == null) return;
            GameObject root = target is WorldItemPickup pickup ? pickup.PersistenceRoot : target.gameObject;
            int before = into.Count;
            CollectUnder(root.transform, target as IInteractable, into);
            // Some interactables sit on a collider child with the mesh on its parent.
            if (into.Count == before && root.transform.parent != null)
                CollectUnder(root.transform.parent, target as IInteractable, into);
        }

        private static void CollectUnder(Transform root, IInteractable owner, List<Renderer> into)
        {
            int bodyLayer = LayerMask.NameToLayer("FirstPersonBody");
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(false))
            {
                if (!(renderer is MeshRenderer || renderer is SkinnedMeshRenderer) || !renderer.enabled) continue;
                if (renderer.gameObject.layer == bodyLayer && bodyLayer >= 0) continue;
                if (renderer.name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (renderer.bounds.size.sqrMagnitude > MaxRendererSize * MaxRendererSize) continue;
                // A broom stored in the cart is its own interactable: the cart's highlight leaves it out.
                IInteractable nearest = renderer.GetComponentInParent<IInteractable>(true);
                if (nearest != null && owner != null && !ReferenceEquals(nearest, owner)) continue;
                into.Add(renderer);
            }
        }

        private static bool AllAlive(List<Renderer> renderers)
        {
            foreach (Renderer renderer in renderers)
                if (renderer == null) return false;
            return renderers.Count > 0;
        }
    }
}
