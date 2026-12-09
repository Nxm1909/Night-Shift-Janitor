using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay.Items;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class PlayerInteraction : MonoBehaviour
{
    /// <summary>An interaction prompt is on screen (the touch HUD lights up its INTERACT button).</summary>
    public static bool PromptShowing { get; private set; }
    private string _rawPrompt, _shownPrompt;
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
    [Header("Pickup SFX")]
    [SerializeField] private AudioClip trashPickupSfx;
    [SerializeField, Range(0f, 1f)] private float trashPickupVolume = 0.75f;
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
    private RectTransform _promptBackdrop;
    private Component _automaticWorkOwner;
    private float _automaticWorkProgress;

    public event System.Action<HoldAudioKind> CleaningStarted;
    public event System.Action CleaningStopped;
    public event System.Action<IInteractable, float> HoldInteractionStarted;
    public event System.Action HoldInteractionCancelled;
    public event System.Action<IInteractable> InteractionCompleted;
    public System.Func<IInteractable, float?> HoldDurationOverride;

    public void SetAutomaticWorkProgress(Component owner, float progress)
    { _automaticWorkOwner = owner; _automaticWorkProgress = Mathf.Clamp01(progress); }
    public void ClearAutomaticWorkProgress(Component owner)
    {
        if (_automaticWorkOwner != owner) return;
        _automaticWorkOwner = null;
        if (holdProgressImage != null) holdProgressImage.fillAmount = 0f;
    }
    private void LateUpdate()
    {
        if (_automaticWorkOwner != null && holdProgressImage != null)
            holdProgressImage.fillAmount = _automaticWorkProgress;
    }

    public bool IsInteractionInProgress => _automaticWorkOwner != null || _currentHoldTime > 0f || _isHeldUseAudioPlaying;

    internal void PlayTrashPickupSound(Vector3 position)
    {
        if (trashPickupSfx != null) AudioSource.PlayClipAtPoint(trashPickupSfx, position, trashPickupVolume);
    }

    public void SetTemporaryTarget(IInteractable target)
    {
        _temporaryTarget = target;
        if (target != null && !ReferenceEquals(_currentHoldTarget, target))
        {
            ResetHold();
            ShowPrompt(null);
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
            ShowPrompt(null);
        }
    }

    public void CancelCurrentInteraction()
    {
        _hasInteractedThisHeld = false;
        StopHeldUseAudio();
        StopTaskHoldAudio();
        ResetHold();
        ShowPrompt(null);
    }

    private void Awake()
    {
        NightShiftJanitor.Localization.GameLocalization.Changed += ClearLocalizedFeedback;
        heldItemUseController ??= GetComponent<PlayerItemUseController>();
        // Items glowing in a blackout (the breaker is down).
        if (!TryGetComponent(out NightShiftJanitor.Gameplay.InteractionHighlightDriver highlighter))
            highlighter = gameObject.AddComponent<NightShiftJanitor.Gameplay.InteractionHighlightDriver>();
        highlighter.SetView(playerCamera);
        if (promptText != null)
        {
            promptText.verticalAlignment = VerticalAlignmentOptions.Middle;
            promptText.raycastTarget = false;
        }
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

    public void ProcessInteraction(bool isInteractHeld, bool isAttackPressed, IInteractable onlyInteraction = null)
    {
        if (NightShiftJanitor.UI.PlayerDialogueUI.IsInteractionActive)
        {
            CancelCurrentInteraction();
            return;
        }
        _feedbackRemaining = Mathf.Max(0f, _feedbackRemaining - Time.deltaTime);

        if (onlyInteraction == null && PushableCart.Active != null && _temporaryTarget == null)
        {
            if (!isInteractHeld) _hasInteractedThisHeld = false;
            ShowPrompt(PushableCart.StopPrompt);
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

        IInteractable interactable = onlyInteraction ?? ResolveInteractable(ray);
        // Cinematic overrides still need to be within reach and in view.
        if (interactable is NightShiftJanitor.Gameplay.LightSwitchInteract lightSwitch && !CanReachSwitch(lightSwitch))
            interactable = null;
        if (interactable == null)
        {
            ShowPrompt(null);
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
            ShowPrompt(null);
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

        ShowPrompt(NightShiftJanitor.Localization.GameLocalization.Text(prompt));
        // Outline what E acts on (a frame without this call clears it: no prompt, no outline).
        NightShiftJanitor.Gameplay.InteractionHighlight.SetHover(HighlightTarget(interactable));

        if (!isInteractHeld || _hasInteractedThisHeld)
        {
            return;
        }

        float baseDuration = HoldDurationOverride?.Invoke(interactable) ?? interactable.HoldDuration;
        float holdDuration = heldItemUseController != null
            ? heldItemUseController.GetEffectiveHoldDuration(baseDuration)
            : Mathf.Max(0f, baseDuration);
        if (holdDuration <= 0f)
        {
            interactable.Interact(gameObject);
            InteractionCompleted?.Invoke(interactable);
            NotifyGuidance(interactable);
            _hasInteractedThisHeld = true;
            _isHeldUseAudioPlaying = false;
            ResetHold();
            return;
        }

        if (_currentHoldTime <= 0f)
        {
            HoldInteractionStarted?.Invoke(interactable, holdDuration);
            if (showingHeldItem)
                _isHeldUseAudioPlaying = heldItemUseController.BeginUseAudio();
            if (interactable is IHoldInteractionAudio holdAudio)
            {
                if (holdAudio.CleaningSound != HoldAudioKind.None)
                {
                    _activeHoldAudio = holdAudio;
                    CleaningStarted?.Invoke(holdAudio.CleaningSound);
                }
                if (cleaningAudioSource != null)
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
                    }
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
            InteractionCompleted?.Invoke(interactable);
            NotifyGuidance(interactable);
            StopTaskHoldAudio();
            ResetHold(false);
            _hasInteractedThisHeld = true;
            _isHeldUseAudioPlaying = false;
        }
    }

    private void ShowPrompt(string message)
    {
        if (promptText == null) return;
        bool visible = !string.IsNullOrEmpty(message);
        PromptShowing = visible;
        // Touch: "[E] Pick up" becomes "Pick up" (the INTERACT button lights up instead).
        if (visible && message != _rawPrompt)
        {
            _rawPrompt = message;
            _shownPrompt = NightShiftJanitor.Core.InputPrompts.Adapt(message);
        }
        if (visible) message = _shownPrompt;
        if (visible && _promptBackdrop == null)
        {
            var backdrop = new GameObject("Interaction Prompt Backdrop", typeof(RectTransform), typeof(Image));
            var label = promptText.rectTransform;
            _promptBackdrop = backdrop.GetComponent<RectTransform>();
            _promptBackdrop.SetParent(label.parent, false);
            _promptBackdrop.SetSiblingIndex(label.GetSiblingIndex());
            _promptBackdrop.anchorMin = label.anchorMin;
            _promptBackdrop.anchorMax = label.anchorMax;
            _promptBackdrop.pivot = label.pivot;
            _promptBackdrop.anchoredPosition = label.anchoredPosition;
            var image = backdrop.GetComponent<Image>();
            image.color = new Color(0.035f, 0.035f, 0.035f, 0.88f);
            image.raycastTarget = false;
        }

        if (visible && (!promptText.gameObject.activeSelf || promptText.text != message))
        {
            promptText.text = message;
            var label = promptText.rectTransform;
            Vector2 size = promptText.GetPreferredValues(message, label.rect.width, 0f);
            _promptBackdrop.sizeDelta = size + new Vector2(28f, 12f);
        }
        if (_promptBackdrop != null) _promptBackdrop.gameObject.SetActive(visible);
        promptText.gameObject.SetActive(visible);
    }

    private IInteractable ResolveInteractable(Ray ray)
    {
        if (_temporaryTarget is Behaviour targetBehaviour && targetBehaviour != null && targetBehaviour.isActiveAndEnabled)
            return _temporaryTarget;

        _temporaryTarget = null;

        // Keep the active hold target locked while holding E so head/camera animation doesn't break the raycast.
        if (_currentHoldTime > 0f && _currentHoldTarget is Component holdComp && holdComp != null &&
            holdComp.gameObject.activeInHierarchy &&
            Vector3.Distance(playerCamera.position, holdComp.transform.position) <= interactionDistance + 1.5f)
        {
            return _currentHoldTarget;
        }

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

    /// <summary>The world object to outline for <paramref name="interactable"/>; null for the held item and the player.</summary>
    private Component HighlightTarget(IInteractable interactable)
    {
        if (ReferenceEquals(interactable, heldItemUseController) || interactable is not Component component || component == null)
            return null;
        // Floor dirt cleaned with the broom or the mop (litter, puddles, blood) is found by looking, never outlined.
        if (component is NightShiftJanitor.Gameplay.TaskInteractable task && task.Objective is ObjectiveId.SweepTrash or
                ObjectiveId.CleanPuddle or ObjectiveId.CleanBlood)
            return null;
        return component.transform.IsChildOf(transform) ? null : component;
    }

    public bool CanReachSwitch(NightShiftJanitor.Gameplay.LightSwitchInteract target)
    {
        if (playerCamera == null || target == null) return false;
        Collider surface = target.GetComponentInChildren<Collider>();
        Vector3 point = surface != null ? surface.bounds.center : target.transform.position;
        Vector3 delta = point - playerCamera.position;
        if (delta.magnitude > Mathf.Min(interactionDistance, 1.6f)) return false;
        if (delta.sqrMagnitude < 0.001f) return true;
        if (Vector3.Dot(playerCamera.forward, delta.normalized) < 0.92f) return false;
        // Ignore room triggers and the player's own held tools, but never reach through a wall.
        foreach (RaycastHit obstruction in Physics.RaycastAll(playerCamera.position, delta.normalized,
                     delta.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (obstruction.transform.IsChildOf(transform) || obstruction.transform.IsChildOf(target.transform)) continue;
            return false;
        }
        return true;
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
        bool wasHolding = _currentHoldTime > 0f;
        if (resetVisual && _holdProgressTarget is Component component && component != null)
            _holdProgressTarget.SetHoldProgress(0f);
        _currentHoldTime = 0f;
        _currentHoldTarget = null;
        _holdProgressTarget = null;
        if (holdProgressImage != null)
        {
            holdProgressImage.fillAmount = 0f;
        }
        if (wasHolding && resetVisual)
        {
            HoldInteractionCancelled?.Invoke();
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
        if (_activeHoldAudio != null)
        {
            if (cleaningAudioSource != null) cleaningAudioSource.Stop();
            _activeHoldAudio = null;
            CleaningStopped?.Invoke();
        }
    }

    private void OnDisable()
    {
        ShowPrompt(null);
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
