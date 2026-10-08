using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Localization;
using UnityEngine;

namespace NightShiftJanitor.Gameplay.Stress
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider))]
    public sealed class MarceInteractable : MonoBehaviour, IInteractable
    {
        [SerializeField] private MarceLittleGame encounter;
        [SerializeField] private int characterIndex;
        public string InteractionPrompt => encounter != null && encounter.CanInteract(characterIndex)
            ? GameLocalization.Pair("Giữ E để nói chuyện với cô ấy", "Hold E to talk to her") : string.Empty;
        public float HoldDuration => 1f;
        public void Interact(GameObject interactor)
        {
            if (interactor != null && encounter != null) encounter.TryDismiss(characterIndex);
        }
    }
}
