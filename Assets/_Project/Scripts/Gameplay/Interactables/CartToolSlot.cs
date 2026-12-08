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
    public ItemDataSO Item => item;
    public bool Occupied => storedTool != null && storedTool.activeInHierarchy;
    public bool CanReturn(InventorySystem inventory) => !Occupied && item != null && inventory != null && inventory.ActiveItemData == item;
    private void Awake() { if (storedTool != null) PrepareStoredTool(storedTool); }
    private void PrepareStoredTool(GameObject tool)
    {
        foreach (var collider in tool.GetComponentsInChildren<Collider>(true)) collider.isTrigger = true;
        foreach (var body in tool.GetComponentsInChildren<Rigidbody>(true)) { body.isKinematic = true; body.detectCollisions = false; Destroy(body); }
        var pickup = tool.GetComponentInChildren<WorldItemPickup>(true);
        if (pickup != null) pickup.SetPickupRoot(tool);
    }
    public void BindStoredTool(GameObject tool)
    {
        storedTool = tool;
        tool.transform.SetParent(socket, true);
        PrepareStoredTool(tool);
    }
    public float HoldDuration => 0f;
    public string InteractionPrompt => CanReturn(InventorySystem.Instance)
        ? GameLocalization.Pair("[E] Trả dụng cụ lên xe", "[E] Return tool to cart") : string.Empty;
    public void Interact(GameObject interactor)
    {
        TryReturnTool(interactor);
    }
    public bool TryReturnTool(GameObject interactor)
    {
        if (Occupied || socket == null || item == null || item.WorldPrefab == null ||
            interactor == null || !interactor.TryGetComponent<InventorySystem>(out var inventory) ||
            !inventory.TryConsumeActiveItem(item)) return false;
        storedTool = Instantiate(item.WorldPrefab, socket.position, socket.rotation, socket);
        storedTool.transform.localPosition = Vector3.zero;
        storedTool.transform.localRotation = Quaternion.identity;
        storedTool.transform.localScale = storedLocalScale;
        PrepareStoredTool(storedTool);
        var pickup = storedTool.GetComponentInChildren<WorldItemPickup>();
        if (pickup != null)
        {
            pickup.SetPickupRoot(storedTool);
            pickup.AssignRuntimeSaveId(System.Guid.NewGuid().ToString("N"));
        }
        NightShiftJanitor.Audio.GameSfx.PlayAt(NightShiftJanitor.Audio.SfxId.ToolRack, socket.position);
        return true;
    }
}
