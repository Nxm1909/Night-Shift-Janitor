using System.Collections;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay.Stress;
using NightShiftJanitor.UI;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Interactables
{
    /// <summary>
    /// Completes a hold interaction, shows a shared jumpscare, then emits stress.
    /// The collider is disabled until the assigned stress cooldown expires.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public sealed class DeferredJumpscareInteractable : MonoBehaviour, IInteractable
    {
        [SerializeField] private string interactionPrompt = "[E] Tương tác";
        [SerializeField, Min(0.01f)] private float holdDuration = 1.4f;
        [SerializeField] private StressEmitter stressEmitter;
        [SerializeField] private RushJumpscareOverlay jumpscareOverlay;

        private Collider _interactionCollider;
        private Coroutine _cooldownRoutine;
        private bool _isBusy;
        private bool _isCooldownLocked;

        public string InteractionPrompt => NightShiftJanitor.Localization.GameLocalization.Text(interactionPrompt);
        public float HoldDuration => Mathf.Max(0.01f, holdDuration);
        public bool IsBusy => _isBusy;
        public bool IsCooldownLocked => _isCooldownLocked;
        public float CooldownRemaining
        {
            get
            {
                if (stressEmitter == null || stressEmitter.StressSystem == null || stressEmitter.Definition == null)
                {
                    return 0f;
                }

                return stressEmitter.StressSystem.GetCooldownRemaining(stressEmitter.Definition.CooldownGroup);
            }
        }

        private void Reset()
        {
            _interactionCollider = GetComponent<Collider>();
            if (stressEmitter == null)
            {
                stressEmitter = GetComponentInParent<StressEmitter>();
            }
        }

        private void Awake()
        {
            _interactionCollider = GetComponent<Collider>();
            if (stressEmitter == null)
            {
                stressEmitter = GetComponentInParent<StressEmitter>();
            }
        }

        private void OnEnable()
        {
            _isBusy = false;
            RefreshCooldownLock();
        }

        private void OnDisable()
        {
            if (_cooldownRoutine != null)
            {
                StopCoroutine(_cooldownRoutine);
                _cooldownRoutine = null;
            }
        }

        public void Interact(GameObject interactor)
        {
            if (_isBusy || _isCooldownLocked)
            {
                return;
            }

            if (stressEmitter == null || stressEmitter.StressSystem == null || stressEmitter.Definition == null)
            {
                Debug.LogError("DeferredJumpscareInteractable requires a valid StressEmitter.", this);
                return;
            }

            if (jumpscareOverlay == null)
            {
                Debug.LogError("DeferredJumpscareInteractable requires a RushJumpscareOverlay.", this);
                return;
            }

            if (CooldownRemaining > 0f)
            {
                RefreshCooldownLock();
                return;
            }

            _isBusy = true;
            if (!jumpscareOverlay.Play(CompleteAfterJumpscare))
            {
                _isBusy = false;
            }
        }

        /// <summary>
        /// Play Mode Inspector preview. Does not apply stress or start a cooldown.
        /// </summary>
        public void PlayRushVisualOnly()
        {
            jumpscareOverlay?.Play();
        }

        /// <summary>
        /// Play Mode Inspector reset for this interaction point and its own cooldown group.
        /// </summary>
        public void ResetInteractionForDebug()
        {
            if (_cooldownRoutine != null)
            {
                StopCoroutine(_cooldownRoutine);
                _cooldownRoutine = null;
            }

            _isBusy = false;
            jumpscareOverlay?.ResetToHidden();

            if (stressEmitter?.StressSystem != null && stressEmitter.Definition?.CooldownGroup != null)
            {
                stressEmitter.StressSystem.ResetCooldown(stressEmitter.Definition.CooldownGroup);
            }

            RefreshCooldownLock();
        }

        private void CompleteAfterJumpscare()
        {
            if (!_isBusy)
            {
                return;
            }

            _isBusy = false;
            stressEmitter.Trigger();
            RefreshCooldownLock();
        }

        private void RefreshCooldownLock()
        {
            float remaining = CooldownRemaining;
            _isCooldownLocked = remaining > 0f;
            if (_interactionCollider != null)
            {
                _interactionCollider.enabled = !_isCooldownLocked;
            }

            if (!_isCooldownLocked)
            {
                if (_cooldownRoutine != null)
                {
                    StopCoroutine(_cooldownRoutine);
                    _cooldownRoutine = null;
                }

                return;
            }

            if (_cooldownRoutine == null)
            {
                _cooldownRoutine = StartCoroutine(UnlockAfterCooldown(remaining));
            }
        }

        private IEnumerator UnlockAfterCooldown(float duration)
        {
            yield return new WaitForSeconds(duration);
            _cooldownRoutine = null;
            RefreshCooldownLock();
        }
    }
}
