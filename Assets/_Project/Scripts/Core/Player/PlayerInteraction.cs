using NightShiftJanitor.Core.Interfaces;
using System;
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
    private float _currentHoldTime = 0f; //Differents task has different holding time
    private bool _hasInteractedThisHeld = false; //Keep track if player has finished collecting item or not
    private Ray _debugRay;

    public void ProcessInteraction(bool isInteractHeld)
    {
        if (!isInteractHeld)
        {
            _hasInteractedThisHeld = false;
            ResetHold();
        }    
        Ray ray = new Ray(playerCamera.position, playerCamera.forward);
        _debugRay = ray;

        if(Physics.Raycast(ray, out RaycastHit hit, interactionDistance, interactableLayer))
        {
            //Check if the hit object has IInteractable interface or not
            if (hit.collider.TryGetComponent<IInteractable>(out var interactable))
            {
                string prompt = interactable.InteractionPrompt;
                if (string.IsNullOrEmpty(prompt))
                {
                    promptText.gameObject.SetActive(false);
                    ResetHold();
                    return;
                }

                //TODO: If it does, show the text to interact
                promptText.gameObject.SetActive(true);
                promptText.text = prompt;

                //If players holding E button 
                if (isInteractHeld == true && _hasInteractedThisHeld == false)
                {
                    _currentHoldTime += Time.deltaTime;

                    holdProgressImage.fillAmount = _currentHoldTime / interactable.HoldDuration;

                    if (_currentHoldTime >= interactable.HoldDuration)
                    {
                        interactable.Interact(this.gameObject);
                        ResetHold();
                        _hasInteractedThisHeld = true; //Require player to relase the hold button to continue interacting
                    }
                }
                else
                {
                    ResetHold();
                }

                return;
            }
        }
        promptText.gameObject.SetActive(false);
        ResetHold();
    }

    private void ResetHold()
    {
        _currentHoldTime = 0f;
        holdProgressImage.fillAmount = 0f;
    }

    private void OnDrawGizmos()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawRay(_debugRay);
    }
}
