using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay.Items;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class PlayerInteraction : MonoBehaviour
{
    [SerializeField] private Transform playerCamera;
    [SerializeField] private float interactionDistance = 2f;
    [SerializeField] private LayerMask interactableLayer;
    [SerializeField] private Image holdProgressImage;
    [SerializeField] private TMP_Text promptText;
    [SerializeField] private PlayerItemUseController heldItemUseController;
    [Header("Cleaning SFX")]
    [Tooltip("The looping clip played while sweeping a task.")]
    [SerializeField] private AudioClip broomSweepSfx;
    [Tooltip("The looping clip played while mopping a task.")]
    [SerializeField] private AudioClip mopCleaningSfx;
    [SerializeField] private AudioSource cleaningAudioSource;
    [SerializeField, Min(0f)] private float feedbackDuration = 2.5f;

    private float _currentHoldTime;
    private bool _hasInteractedThisHeld;
    private bool _isHeldUseAudioPlaying;
    private IInteractable _currentHoldTarget;
    private IInteractable _temporaryTarget;
    private IHoldInteractionProgress _holdProgressTarget;
    private IHoldInteractionAudio _activeHoldAudio;
    private string _feedbackMessage;
    private float _feedbackRemaining;
    private Ray _debugRay;

    public bool IsInteractionInProgress => _currentHoldTime > 0f || _isHeldUseAudioPlaying;

    public void SetTemporaryTarget(IInteractable target)
    {
        _temporaryTarget = target;
        if (target != null && !ReferenceEquals(_currentHoldTarget, target))
        {
            ResetHold();
            if (promptText != null) promptText.gameObject.SetActive(false);
        }
    }

    public void ClearTemporaryTarget(IInteractable expectedTarget = null)
    {
        if (expectedTarget != null && !ReferenceEquals(_temporaryTarget, expectedTarget)) return;
        IInteractable previousTarget = _temporaryTarget;
        _temporaryTarget = null;
        if (previousTarget != null && ReferenceEquals(_currentHoldTarget, previousTarget))
        {
            ResetHold();
            if (promptText != null) promptText.gameObject.SetActive(false);
        }
    }

    public void CancelCurrentInteraction()
    {
        _hasInteractedThisHeld = false;
        StopHeldUseAudio();
        StopTaskHoldAudio();
        ResetHold();
        if (promptText != null) promptText.gameObject.SetActive(false);
    }

    private void Awake()
    {
        NightShiftJanitor.Localization.GameLocalization.Changed += ClearLocalizedFeedback;
        heldItemUseController ??= GetComponent<PlayerItemUseController>();
        if (cleaningAudioSource != null)
        {
            cleaningAudioSource.playOnAwake = false;
            cleaningAudioSource.loop = true;
            cleaningAudioSource.spatialBlend = 0f;
            cleaningAudioSource.Stop();
        }
        if (heldItemUseController != null)
        {
            heldItemUseController.FeedbackRequested += HandleFeedbackRequested;
        }
    }

    private void OnDestroy()
    {
        NightShiftJanitor.Localization.GameLocalization.Changed -= ClearLocalizedFeedback;
        if (heldItemUseController != null)
        {
            heldItemUseController.FeedbackRequested -= HandleFeedbackRequested;
        }
    }

    private void ClearLocalizedFeedback()
    {
        _feedbackMessage = null;
        _feedbackRemaining = 0f;
    }

    public void ProcessInteraction(bool isInteractHeld, bool isAttackPressed)
    {
        _feedbackRemaining = Mathf.Max(0f, _feedbackRemaining - Time.deltaTime);

        if (PushableCart.Active != null && _temporaryTarget == null)
        {
            if (!isInteractHeld) _hasInteractedThisHeld = false;
            if (promptText != null)
            {
                promptText.gameObject.SetActive(true);
                promptText.text = PushableCart.StopPrompt;
            }
            if (isInteractHeld && !_hasInteractedThisHeld)
            {
                PushableCart.Active.Release();
                _hasInteractedThisHeld = true;
            }
            return;
        }

        if (isAttackPressed)
        {
            heldItemUseController?.TryUsePrimaryAction();
        }

        if (!isInteractHeld)
        {
            _hasInteractedThisHeld = false;
            StopHeldUseAudio();
            StopTaskHoldAudio();
            ResetHold();
        }

        Ray ray = new Ray(playerCamera.position, playerCamera.forward);
        _debugRay = ray;

        IInteractable interactable = ResolveInteractable(ray);
        if (interactable == null)
        {
            promptText?.gameObject.SetActive(false);
            StopHeldUseAudio();
            StopTaskHoldAudio();
            ResetHold();
            return;
        }

        bool showingHeldItem = ReferenceEquals(interactable, heldItemUseController);
        string prompt = showingHeldItem && _feedbackRemaining > 0f && !string.IsNullOrEmpty(_feedbackMessage)
            ? _feedbackMessage
            : interactable.InteractionPrompt;

        if (string.IsNullOrEmpty(prompt))
        {
            promptText?.gameObject.SetActive(false);
            StopHeldUseAudio();
            StopTaskHoldAudio();
            ResetHold();
            return;
        }

        if (!ReferenceEquals(_currentHoldTarget, interactable))
        {
            StopHeldUseAudio();
            StopTaskHoldAudio();
            ResetHold();
            _currentHoldTarget = interactable;
            _holdProgressTarget = (interactable as Component)?.GetComponent<IHoldInteractionProgress>();
        }

        promptText?.gameObject.SetActive(true);
        if (promptText != null)
        {
            promptText.text = NightShiftJanitor.Localization.GameLocalization.Text(prompt);
        }

        if (!isInteractHeld || _hasInteractedThisHeld)
        {
            return;
        }

        float holdDuration = heldItemUseController != null
            ? heldItemUseController.GetEffectiveHoldDuration(interactable.HoldDuration)
            : Mathf.Max(0f, interactable.HoldDuration);
        if (holdDuration <= 0f)
        {
            interactable.Interact(gameObject);
            NotifyGuidance(interactable);
            _hasInteractedThisHeld = true;
            _isHeldUseAudioPlaying = false;
            ResetHold();
            return;
        }

        if (_currentHoldTime <= 0f)
        {
            if (showingHeldItem)
                _isHeldUseAudioPlaying = heldItemUseController.BeginUseAudio();
            if (interactable is IHoldInteractionAudio holdAudio && cleaningAudioSource != null)
            {
                AudioClip clip = holdAudio.CleaningSound switch
                {
                    HoldAudioKind.Sweep => broomSweepSfx,
                    HoldAudioKind.Mop => mopCleaningSfx,
                    _ => null
                };
                if (clip != null)
                {
                    cleaningAudioSource.clip = clip;
                    cleaningAudioSource.Play();
                    _activeHoldAudio = holdAudio;
                }
            }
        }

        _currentHoldTime += Time.deltaTime;
        _holdProgressTarget?.SetHoldProgress(Mathf.Clamp01(_currentHoldTime / holdDuration));
        if (holdProgressImage != null)
        {
            holdProgressImage.fillAmount = Mathf.Clamp01(_currentHoldTime / holdDuration);
        }

        if (_currentHoldTime >= holdDuration)
        {
            interactable.Interact(gameObject);
            NotifyGuidance(interactable);
            StopTaskHoldAudio();
            ResetHold(false);
            _hasInteractedThisHeld = true;
            _isHeldUseAudioPlaying = false;
        }
    }

    private IInteractable ResolveInteractable(Ray ray)
    {
        if (_temporaryTarget is Behaviour targetBehaviour && targetBehaviour != null && targetBehaviour.isActiveAndEnabled)
            return _temporaryTarget;

        _temporaryTarget = null;
        if (Physics.Raycast(ray, out RaycastHit hit, interactionDistance, interactableLayer, QueryTriggerInteraction.Collide) &&
            hit.collider.GetComponentInParent<IInteractable>() is IInteractable worldInteractable)
        {
            if (worldInteractable is CartToolSlot && string.IsNullOrEmpty(worldInteractable.InteractionPrompt))
            {
                var cart = hit.collider.GetComponentInParent<PushableCart>();
                if (cart != null) return cart;
            }
            return worldInteractable;
        }

        return heldItemUseController != null && heldItemUseController.CanInteract
            ? heldItemUseController
            : null;
    }

    private static void NotifyGuidance(IInteractable interactable)
    {
        if (interactable is Component component && component != null)
        {
            var target = component.GetComponentInParent<GuidanceTarget>();
            if (target != null && string.IsNullOrEmpty(interactable.InteractionPrompt)) target.NotifyInteraction();
        }
    }

    private void HandleFeedbackRequested(string message)
    {
        _feedbackMessage = message;
        _feedbackRemaining = feedbackDuration;
    }

    private void ResetHold(bool resetVisual = true)
    {
        if (resetVisual && _holdProgressTarget is Component component && component != null)
            _holdProgressTarget.SetHoldProgress(0f);
        _currentHoldTime = 0f;
        _currentHoldTarget = null;
        _holdProgressTarget = null;
        if (holdProgressImage != null)
        {
            holdProgressImage.fillAmount = 0f;
        }
    }

    private void StopHeldUseAudio()
    {
        if (_isHeldUseAudioPlaying)
        {
            heldItemUseController?.EndUseAudio();
            _isHeldUseAudioPlaying = false;
        }
    }

    private void StopTaskHoldAudio()
    {
        if (_activeHoldAudio != null && cleaningAudioSource != null)
            cleaningAudioSource.Stop();
        _activeHoldAudio = null;
    }

    private void OnDisable()
    {
        ClearTemporaryTarget();
        StopHeldUseAudio();
        StopTaskHoldAudio();
        ResetHold();
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawRay(_debugRay);
    }
}
