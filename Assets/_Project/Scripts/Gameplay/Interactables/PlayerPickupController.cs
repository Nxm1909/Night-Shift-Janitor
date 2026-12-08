using System.Collections;
using NightShiftJanitor.Core.Animation;
using NightShiftJanitor.Gameplay.Inventory;
using UnityEngine;

namespace NightShiftJanitor.Gameplay
{
    /// <summary>
    /// Runs one pick-up at a time for the player (WorldItemPickup.Interact starts it):
    /// - an item on the floor plays the PickUp clip; the item leaves the world when the hand reaches it
    ///   (<see cref="grabAt"/> of the clip) and goes into the hotbar, straight into the hand, at <see cref="handOverAt"/>,
    ///   so the hotbar never fills before the animation and the hand is never left empty at its end;
    /// - an item without the floor animation (on a table, in the cart) goes into the hand at once.
    /// Follows the Animator's own progress, so it pauses with the game and copes with any clip speed.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerPickupController : MonoBehaviour
    {
        [Tooltip("Fraction of the PickUp clip at which the hand reaches the item.")]
        [SerializeField, Range(0.1f, 0.9f)] private float grabAt = 0.42f;
        [Tooltip("Fraction of the PickUp clip at which the item is in the hotbar and in hand.")]
        [SerializeField, Range(0.2f, 1f)] private float handOverAt = 0.85f;
        [Tooltip("Safety limit: the pick-up always finishes after this long.")]
        [SerializeField, Min(0.5f)] private float maximumSeconds = 3f;

        private PlayerAnimationPresenter _presenter;
        private Coroutine _routine;
        private WorldItemPickup _current;

        public bool IsBusy => _current != null;

        public bool Begin(WorldItemPickup pickup, InventorySystem inventory)
        {
            if (IsBusy || pickup == null || inventory == null) return false;
            if (_presenter == null) TryGetComponent(out _presenter);
            pickup.MarkPickingUp();
            _current = pickup;
            if (_presenter != null && isActiveAndEnabled && _presenter.TryPlayFloorPickup(pickup))
            {
                _routine = StartCoroutine(Animated(pickup, inventory));
                return true;
            }
            // No floor animation: straight into the hand, this frame.
            pickup.Grab(gameObject);
            pickup.Complete(inventory);
            _current = null;
            return true;
        }

        private IEnumerator Animated(WorldItemPickup pickup, InventorySystem inventory)
        {
            float elapsed = 0f;
            bool started = false;
            while (pickup != null && elapsed < maximumSeconds)
            {
                bool playing = _presenter.TryGetPickUpProgress(out float progress);
                if (playing) started = true;
                // Left the clip early (interrupted), or it never began (a frame or two for the cross-fade).
                else if (started || elapsed > 0.4f) break;
                if (playing && progress >= grabAt) pickup.Grab(gameObject);
                if (playing && progress >= handOverAt) break;
                elapsed += Time.deltaTime;
                yield return null;
            }
            if (pickup != null)
            {
                pickup.Grab(gameObject);
                pickup.Complete(inventory);
            }
            _routine = null;
            _current = null;
        }

        private void OnDisable()
        {
            if (_routine != null) StopCoroutine(_routine);
            _routine = null;
            // Interrupted (player disabled, scene unloading): the item goes back where it was.
            if (_current != null) _current.CancelPickup();
            _current = null;
        }
    }
}
