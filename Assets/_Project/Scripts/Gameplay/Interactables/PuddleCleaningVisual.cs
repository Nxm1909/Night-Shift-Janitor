using NightShiftJanitor.Core.Interfaces;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>Visual-only progress; the task's collider remains full sized throughout cleaning.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(TaskInteractable))]
    public sealed class PuddleCleaningVisual : MonoBehaviour, IHoldInteractionProgress
    {
        [SerializeField] private Transform visual;
        private Vector3 _initialScale;

        internal void SetVisual(Transform target) => visual = target;

        private void Awake()
        {
            if (visual == null)
            {
                Debug.LogError("PuddleCleaningVisual requires a separate visual Transform.", this);
                enabled = false;
                return;
            }
            _initialScale = visual.localScale;
        }

        public void SetHoldProgress(float normalizedProgress)
        {
            if (!enabled || visual == null) return;
            float remaining = 1f - Mathf.Clamp01(normalizedProgress);
            // The artwork lies in its own local XY plane.
            visual.localScale = new Vector3(_initialScale.x * remaining, _initialScale.y * remaining, _initialScale.z);
        }
    }
}
