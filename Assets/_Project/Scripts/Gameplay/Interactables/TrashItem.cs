using NightShiftJanitor.Core.Interfaces;
using UnityEngine;

public class TrashItem : MonoBehaviour, IInteractable
{
    [Header("Item hover info")]
    [SerializeField] private string prompt = "[E] để nhặt rác";
    public string InteractionPrompt => prompt;
    public void Interact(GameObject interactor)
    {
        Debug.Log($"{interactor.name} đã nhặt rác");

        //Destroy
        Destroy(gameObject);
    }
}
