using UnityEngine;
using System;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Inventory;

namespace NightShiftJanitor.Gameplay
{
    public class TaskInteractable : MonoBehaviour, IInteractable
    {
        [SerializeField] private string _interactionPrompt;
        public string InteractionPrompt => !CanInteract ? string.Empty :
            _interactionPrompt == "" ? "[E] để tương tác" : _interactionPrompt;
        [SerializeField] private float _holdDuration;
        public float HoldDuration => _holdDuration;
        [SerializeField] private float _progressAmount = 25f;
        [SerializeField] private ItemDataSO requiredItem;
         private bool CanInteract => requiredItem == null ||
                (InventorySystem.Instance != null && InventorySystem.Instance.ActiveItemOnHand == requiredItem);


        [SerializeField] private ObjectiveId objectiveId = ObjectiveId.None;
        public void Interact(GameObject interactor)
        {
            if(!CanInteract) return;

            if(objectiveId != ObjectiveId.None)
            {
                MissionEvents.ReportProgress(objectiveId, _progressAmount);
                Destroy(gameObject);
            }
        }
    }
}
