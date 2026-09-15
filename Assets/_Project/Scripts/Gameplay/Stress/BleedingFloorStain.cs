using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    /// <summary>
    /// Owns the single persistent floor stain used by the bleeding event.
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class BleedingFloorStain : MonoBehaviour
    {
        [SerializeField] private SpriteRenderer stainRenderer;

        public bool IsVisible => stainRenderer != null && stainRenderer.enabled;

        private void Awake()
        {
            ResolveRenderer();
            ClearStain();
        }

        public void ShowAt(Vector3 position, Quaternion rotation)
        {
            ResolveRenderer();
            if (stainRenderer == null)
            {
                Debug.LogError($"[{nameof(BleedingFloorStain)}] '{name}' requires a SpriteRenderer.", this);
                return;
            }

            transform.SetPositionAndRotation(position, rotation);
            stainRenderer.enabled = true;
        }

        /// <summary>
        /// Future cleaning-tool hook. Hides the stain without destroying the scene object.
        /// </summary>
        public void ClearStain()
        {
            ResolveRenderer();
            if (stainRenderer != null)
            {
                stainRenderer.enabled = false;
            }
        }

        private void ResolveRenderer()
        {
            if (stainRenderer == null)
            {
                stainRenderer = GetComponent<SpriteRenderer>();
            }
        }
    }
}
