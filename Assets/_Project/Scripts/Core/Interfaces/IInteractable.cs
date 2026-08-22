using UnityEngine;

namespace NightShiftJanitor.Core.Interfaces
{
    public interface IInteractable
    {
        // Return prompt text
        string InteractionPrompt { get; }

        // Action to perform when interacting
        void Interact(GameObject interactor);
    }
}