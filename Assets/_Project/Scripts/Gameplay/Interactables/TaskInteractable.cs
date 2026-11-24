using UnityEngine;
using System;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Inventory;
using UnityEngine.Events;
using NightShiftJanitor.Save;

namespace NightShiftJanitor.Gameplay
{
    public class TaskInteractable : MonoBehaviour, IInteractable, IHoldInteractionAudio
    {
        [SerializeField] private string _interactionPrompt;
        public string InteractionPrompt => !CanInteract ? string.Empty :
            NightShiftJanitor.Localization.GameLocalization.Text(_interactionPrompt == "" ? "[E] để tương tác" : _interactionPrompt);
        [SerializeField] private float _holdDuration;
        public float HoldDuration => _holdDuration;
        [SerializeField] private float _progressAmount = 25f;
        [SerializeField] private ItemDataSO requiredItem;
         private bool CanInteract => requiredItem == null ||
                (InventorySystem.Instance != null && InventorySystem.Instance.ActiveItemOnHand == requiredItem);


        [SerializeField] private ObjectiveId objectiveId = ObjectiveId.None;
        [SerializeField] private bool destroyOnComplete = true;
        [SerializeField] private UnityEvent onCompleted;
        public ObjectiveId Objective => objectiveId;
        public HoldAudioKind CleaningSound => objectiveId switch
        {
            ObjectiveId.SweepTrash => HoldAudioKind.Sweep,
            ObjectiveId.CleanPuddle => HoldAudioKind.Mop,
            ObjectiveId.CleanBlood => HoldAudioKind.Mop,
            _ => HoldAudioKind.None
        };

        public void Interact(GameObject interactor)
        {
            if(!CanInteract) return;

            if(objectiveId != ObjectiveId.None)
            {
                MissionEvents.ReportProgress(objectiveId, _progressAmount);
                onCompleted?.Invoke();
                if (destroyOnComplete)
                {
                    PersistentWorldObject.MarkRemoved(gameObject);
                    Destroy(gameObject);
                }
            }
        }
    }
}
