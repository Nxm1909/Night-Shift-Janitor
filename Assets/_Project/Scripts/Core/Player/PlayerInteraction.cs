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
    [SerializeField, Min(0f)] private float feedbackDuration = 2.5f;

    private float _currentHoldTime;
    private bool _hasInteractedThisHeld;
    private string _feedbackMessage;
    private float _feedbackRemaining;
    private Ray _debugRay;

    private void Awake()
    {
        heldItemUseController ??= GetComponent<PlayerItemUseController>();
        if (heldItemUseController != null)
        {
            heldItemUseController.FeedbackRequested += HandleFeedbackRequested;
        }
    }

    private void OnDestroy()
    {
        if (heldItemUseController != null)
        {
            heldItemUseController.FeedbackRequested -= HandleFeedbackRequested;
        }
    }

    public void ProcessInteraction(bool isInteractHeld)
    {
        _feedbackRemaining = Mathf.Max(0f, _feedbackRemaining - Time.deltaTime);

        if (!isInteractHeld)
        {
            _hasInteractedThisHeld = false;
            ResetHold();
        }

        Ray ray = new Ray(playerCamera.position, playerCamera.forward);
        _debugRay = ray;

        IInteractable interactable = ResolveInteractable(ray);
        if (interactable == null)
        {
            promptText?.gameObject.SetActive(false);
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
            ResetHold();
            return;
        }

        promptText?.gameObject.SetActive(true);
        if (promptText != null)
        {
            promptText.text = prompt;
        }

        if (!isInteractHeld || _hasInteractedThisHeld)
        {
            return;
        }

        float holdDuration = Mathf.Max(0f, interactable.HoldDuration);
        if (holdDuration <= 0f)
        {
            interactable.Interact(gameObject);
            _hasInteractedThisHeld = true;
            ResetHold();
            return;
        }

        _currentHoldTime += Time.deltaTime;
        if (holdProgressImage != null)
        {
            holdProgressImage.fillAmount = Mathf.Clamp01(_currentHoldTime / holdDuration);
        }

        if (_currentHoldTime >= holdDuration)
        {
            interactable.Interact(gameObject);
            ResetHold();
            _hasInteractedThisHeld = true;
        }
    }

    private IInteractable ResolveInteractable(Ray ray)
    {
        if (Physics.Raycast(ray, out RaycastHit hit, interactionDistance, interactableLayer) &&
            hit.collider.TryGetComponent<IInteractable>(out IInteractable worldInteractable))
        {
            return worldInteractable;
        }

        return heldItemUseController != null && heldItemUseController.CanInteract
            ? heldItemUseController
            : null;
    }

    private void HandleFeedbackRequested(string message)
    {
        _feedbackMessage = message;
        _feedbackRemaining = feedbackDuration;
    }

    private void ResetHold()
    {
        _currentHoldTime = 0f;
        if (holdProgressImage != null)
        {
            holdProgressImage.fillAmount = 0f;
        }
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawRay(_debugRay);
    }
}
