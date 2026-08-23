using NightShiftJanitor.Core.Interfaces;
using System;
using UnityEngine;

public class PlayerInteraction : MonoBehaviour
{
    [SerializeField] private Transform playerCamera;
    [SerializeField] private float interactionDistance = 2f;
    [SerializeField] private LayerMask interactableLayer;

    public void ProcessInteraction(bool interactPressed)
    {
        Ray ray = new Ray(playerCamera.position, playerCamera.forward);

        if(Physics.Raycast(ray, out RaycastHit hit, interactionDistance, interactableLayer))
        {
            //Check if the hit object has IInteractable interface or not
            if (hit.collider.TryGetComponent<IInteractable>(out var interactable))
            {
                //TODO: If it does, show the text to interact

                //If player presses E button as action map
                if (interactPressed == true)
                {
                    interactable.Interact(this.gameObject);
                }
            }
        }
    }
}
