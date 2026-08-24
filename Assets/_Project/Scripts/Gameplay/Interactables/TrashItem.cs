using NightShiftJanitor.Core.Interfaces;
using UnityEngine;

public class TrashItem : MonoBehaviour, IInteractable
{
    [Header("Item hover info")]
    [SerializeField] private string prompt = "[E] để nhặt rác";
    [SerializeField] private float holdDuration = 0.4f;
    public string InteractionPrompt => prompt;
    public float HoldDuration => holdDuration;

    public void Interact(GameObject interactor)
    {
        Debug.Log($"{interactor.name} đã nhặt rác");

        //Destroy
        Destroy(gameObject);
    }
}
