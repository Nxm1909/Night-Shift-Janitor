using NightShiftJanitor.Core;
using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Localization;
using UnityEngine;

public sealed class CartToolSlot : MonoBehaviour, IInteractable
{
    [SerializeField] private ItemDataSO item;
    [SerializeField] private Transform socket;
    [SerializeField] private GameObject storedTool;
    [SerializeField] private Vector3 storedLocalScale = Vector3.one;
    private bool Occupied => storedTool != null && storedTool.activeInHierarchy;
    public void BindStoredTool(GameObject tool)
    {
        storedTool = tool;
        tool.transform.SetParent(socket, true);
        foreach (var body in tool.GetComponentsInChildren<Rigidbody>()) Destroy(body);
    }
    public float HoldDuration => 0f;
    public string InteractionPrompt => !Occupied && InventorySystem.Instance != null &&
        InventorySystem.Instance.ActiveItemData == item
        ? GameLocalization.Pair("[E] Trả dụng cụ lên xe", "[E] Return tool to cart") : string.Empty;
    public void Interact(GameObject interactor)
    {
        if (Occupied || socket == null || item == null || item.WorldPrefab == null ||
            interactor == null || !interactor.TryGetComponent<InventorySystem>(out var inventory) ||
            !inventory.TryConsumeActiveItem(item)) return;
        storedTool = Instantiate(item.WorldPrefab, socket.position, socket.rotation, socket);
        storedTool.transform.localPosition = Vector3.zero;
        storedTool.transform.localRotation = Quaternion.identity;
        storedTool.transform.localScale = storedLocalScale;
        foreach (var body in storedTool.GetComponentsInChildren<Rigidbody>()) Destroy(body);
        var pickup = storedTool.GetComponentInChildren<WorldItemPickup>();
        if (pickup != null)
        {
            pickup.SetPickupRoot(storedTool);
            pickup.AssignRuntimeSaveId(System.Guid.NewGuid().ToString("N"));
        }
    }
}
