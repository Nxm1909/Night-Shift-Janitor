using NightShiftJanitor.Core.Interfaces;
using NightShiftJanitor.Core;
using NightShiftJanitor.Gameplay.Items;
using NightShiftJanitor.Gameplay.Inventory;
using NightShiftJanitor.Save;
using UnityEngine;
using NightShiftJanitor.Gameplay;

public class WorldItemPickup : MonoBehaviour, IInteractable
{
    [Header("ItemData")]
    [Tooltip("Scriptable object chứa data của item")]
    [SerializeField] private ItemDataSO itemData;
    [SerializeField, HideInInspector] private string runtimeSaveId;
    [SerializeField, HideInInspector] private bool expandedCanPoolPosition;

    [Tooltip("Object gốc cần xóa sau khi nhặt. Để trống sẽ xóa GameObject đang gắn script này.")]
    [SerializeField] private GameObject pickupRoot;

    [Header("Interactions Settings")]
    [SerializeField] private float holdDuration = 0.4f;

    [Header("Action id for mission")]
    [Tooltip("Id cho hành động để update state cho objective của mission")]
    [SerializeField] private ObjectiveId objectiveId = ObjectiveId.None;

    [Header("Required ItemDataSO to be interacted")]
    [Tooltip("Item cần thiết để có thể được interact")]
    [SerializeField] private ItemDataSO requiredItem;

    [Header("World Visibility")]
    [SerializeField] private Material worldOutlineMaterial;
    
    private bool CanInteract => requiredItem == null ||
        (InventorySystem.Instance != null && InventorySystem.Instance.ActiveItemOnHand == requiredItem);

    private bool _hasClassroomOutline;

    /// <summary>Every enabled pickup in the world (for the blackout glow).</summary>
    public static readonly System.Collections.Generic.List<WorldItemPickup> Active = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Active.Clear();

    private void OnEnable() { if (!Active.Contains(this)) Active.Add(this); }
    private void OnDisable() => Active.Remove(this);

    /// <summary>
    /// Small things a player carries and may drop (flashlight, teddy, Python book, cola, keys...): they glow while the
    /// breaker is down so they can be found in the dark. Cleaning tools (broom, mop) and trash never do.
    /// </summary>
    public bool GlowsInDarkness => itemData != null && !IsCleaningPickup && itemData.ItemType != ItemType.Trash;

    private void Start()
    {
        if (IsCleaningPickup || worldOutlineMaterial == null) return;
        var properties = new MaterialPropertyBlock();
        properties.SetColor("_Color", new Color(1f, 0.78f, 0.4f, 0.32f));
        properties.SetFloat("_Width", 0.008f);
        CreateOutline(worldOutlineMaterial, "World Pickup Outline", properties);
    }

    public void AddClassroomOutline(Material material)
    {
        if (IsCleaningPickup || material == null || _hasClassroomOutline) return;
        _hasClassroomOutline = true;
        CreateOutline(material, "Classroom Can Outline");
    }

    private void CreateOutline(Material material, string outlineName, MaterialPropertyBlock properties = null)
    {
        foreach (var mesh in PersistenceRoot.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mesh.name.Contains("Outline") || mesh.sharedMesh == null || !mesh.TryGetComponent<MeshRenderer>(out _)) continue;
            var outline = GuidanceTarget.CreateOutlineRenderer(mesh, material, outlineName);
            if (properties != null) outline.SetPropertyBlock(properties);
        }
    }

    public ItemDataSO ItemData => itemData;
    public bool IsSodaCan => itemData != null && itemData.ItemType == ItemType.Trash && itemData.ItemId == "lonnuocsoda1";
    public bool IsCleaningPickup => IsSodaCan || (itemData != null &&
        (string.Equals(itemData.ItemId, "broom", System.StringComparison.OrdinalIgnoreCase) ||
         string.Equals(itemData.ItemId, "mop", System.StringComparison.OrdinalIgnoreCase)));
    public bool IsExpandedCanPoolPosition => expandedCanPoolPosition;
    public string RuntimeSaveId => runtimeSaveId;
    public GameObject PersistenceRoot => pickupRoot != null ? pickupRoot : gameObject;
    public string PersistentId => PersistentWorldObject.EnsureIdentity(PersistenceRoot).StableId;
    public void SetPickupRoot(GameObject root) => pickupRoot = root;

    public void AssignRuntimeSaveId(string runtimeId)
    {
        runtimeSaveId = runtimeId;
        PersistentWorldObject.EnsureIdentity(PersistenceRoot).SetRuntimeId(runtimeId);
    }

    public string InteractionPrompt => !CanInteract ? string.Empty : itemData != null
        ? NightShiftJanitor.Localization.GameLocalization.Format("[E] Nhặt {0}", itemData.ItemName) :
        NightShiftJanitor.Localization.GameLocalization.Text("[E] để nhặt vật phẩm");
    public float HoldDuration => holdDuration;

    public void Interact(GameObject interactor)
    {
        if (itemData == null)
        {
            Debug.LogWarning("Item chưa được gắn ItemDataSO", this);
            return;
        }

        //Return if not correct required item
        if (!CanInteract) return;

        if(interactor.TryGetComponent<InventorySystem>(out var inventory))
        {
            // A flashlight dropped while on comes back lit.
            DroppedFlashlightLight droppedBeam = GetComponentInParent<DroppedFlashlightLight>();
            bool wasLit = droppedBeam != null && droppedBeam.IsLit;

            //Add vao trong inventory
            bool isAdded = inventory.TryAddItem(itemData, 1);
            
            if (isAdded == true)
            {
                if (wasLit) inventory.KeepFlashlightLit(itemData);
                if (itemData.ItemType == ItemType.Trash && interactor.TryGetComponent<PlayerInteraction>(out var interaction))
                    interaction.PlayTrashPickupSound(PersistenceRoot.transform.position);
                if(objectiveId != ObjectiveId.None && itemData.ItemType != ItemType.Trash)
                {
                    MissionEvents.ReportProgress(objectiveId, 1);
                }
                if (PersistentWorldObject.MarkRemoved(PersistenceRoot))
                    ShopStation.ThankForPickup(runtimeSaveId);
                Destroy(pickupRoot != null ? pickupRoot : gameObject);
            }
            else
            {
                Debug.Log("Inventory is full");
            }
        }

    }
}
