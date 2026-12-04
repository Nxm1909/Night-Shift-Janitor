using System.Collections.Generic;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Scene-authored area metadata. It describes context only; it never triggers an event.
    /// </summary>
    public sealed class AbnormalArea : MonoBehaviour
    {
        [SerializeField] private string areaId = "Area";
        [SerializeField] private int priority;
        [SerializeField] private List<Bounds> bounds = new();
        [SerializeField] private List<Bounds> protectedBounds = new();

        public string AreaId => areaId;
        public int Priority => priority;
        internal IReadOnlyList<Bounds> LocalBounds => bounds;

        public bool Contains(Vector3 worldPosition)
        {
            if (bounds == null || bounds.Count == 0)
            {
                return false;
            }

            foreach (Bounds localBounds in bounds)
            {
                if (localBounds.Contains(transform.InverseTransformPoint(worldPosition)))
                {
                    return true;
                }
            }

            return false;
        }

        public bool IsProtected(Vector3 worldPosition)
        {
            if (protectedBounds == null)
            {
                return false;
            }

            foreach (Bounds localBounds in protectedBounds)
            {
                if (localBounds.Contains(transform.InverseTransformPoint(worldPosition)))
                {
                    return true;
                }
            }

            return false;
        }

        private void OnValidate()
        {
            areaId = string.IsNullOrWhiteSpace(areaId) ? name : areaId.Trim();
            priority = Mathf.Clamp(priority, -100, 100);
        }

        private void OnDrawGizmosSelected()
        {
            DrawBounds(bounds, new Color(0.1f, 0.8f, 1f, 0.35f));
            DrawBounds(protectedBounds, new Color(1f, 0.35f, 0.1f, 0.4f));
        }

        private void DrawBounds(IReadOnlyList<Bounds> source, Color color)
        {
            if (source == null)
            {
                return;
            }

            Gizmos.color = color;
            foreach (Bounds localBounds in source)
            {
                Matrix4x4 previous = Gizmos.matrix;
                Gizmos.matrix = transform.localToWorldMatrix;
                Gizmos.DrawWireCube(localBounds.center, localBounds.size);
                Gizmos.matrix = previous;
            }
        }
    }
}
