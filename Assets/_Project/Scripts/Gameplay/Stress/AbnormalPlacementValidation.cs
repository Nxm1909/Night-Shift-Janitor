using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Conservative authored-placement checks shared by moving and landing events.
    /// A failed check is a valid preparation abort; callers must not force placement.
    /// </summary>
    public static class AbnormalPlacementValidation
    {
        public static bool IsSafeDestination(
            Transform target,
            in AbnormalContext context,
            Vector3 offset,
            Collider ignoredCollider = null,
            float minimumPlayerClearance = 0.5f)
        {
            if (target == null)
            {
                return false;
            }

            Vector3 destination = target.position + offset;
            if (context.CurrentArea != null && context.CurrentArea.IsProtected(destination))
            {
                return false;
            }

            if (Vector3.Distance(destination, context.PlayerPosition) < Mathf.Max(0f, minimumPlayerClearance))
            {
                return false;
            }

            if (!TryGetRendererBounds(target, offset, out Bounds bounds))
            {
                return false;
            }

            // Renderer bounds are world-axis-aligned. Trim resting contact at the
            // bottom so a prop sitting on its supporting floor can still move.
            Vector3 min = bounds.min;
            min.y += Mathf.Min(0.025f, bounds.size.y * 0.1f);
            bounds.SetMinMax(min, bounds.max);
            Collider[] overlaps = Physics.OverlapBox(
                bounds.center,
                bounds.extents,
                Quaternion.identity,
                ~0,
                QueryTriggerInteraction.Ignore);
            foreach (Collider overlap in overlaps)
            {
                if (overlap == null
                    || overlap == ignoredCollider
                    || overlap.transform.IsChildOf(target)
                    || target.IsChildOf(overlap.transform)
                    || overlap.transform == target)
                {
                    continue;
                }

                return false;
            }

            return true;
        }

        public static bool TryGetRendererBounds(Transform target, Vector3 offset, out Bounds bounds)
        {
            bounds = default;
            if (target == null)
            {
                return false;
            }

            Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return false;
            }

            bounds = renderers[0].bounds;
            for (int index = 1; index < renderers.Length; index++)
            {
                bounds.Encapsulate(renderers[index].bounds);
            }

            bounds.center += offset;
            return true;
        }

        public static bool IsSafePath(
            Transform target,
            in AbnormalContext context,
            Vector3 offset,
            Collider ignoredCollider = null,
            float minimumPlayerClearance = 0.5f)
        {
            if (!IsSafeDestination(target, context, Vector3.zero, ignoredCollider, minimumPlayerClearance))
            {
                return false;
            }

            return IsSafeDestination(target, context, offset, ignoredCollider, minimumPlayerClearance);
        }
    }
}
