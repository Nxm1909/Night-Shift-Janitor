using UnityEngine;

namespace NightShiftJanitor.Core.Interfaces
{
    public interface IInteractable
    {
        // Return prompt text
        string InteractionPrompt { get; }
        float HoldDuration { get; }

        // Action to perform when interacting
        void Interact(GameObject interactor);
    }

    public enum HoldAudioKind
    {
        None,
        Sweep,
        Mop
    }

    public interface IHoldInteractionAudio
    {
        HoldAudioKind CleaningSound { get; }
    }

    public interface IHoldInteractionProgress
    {
        void SetHoldProgress(float normalizedProgress);
    }
}
