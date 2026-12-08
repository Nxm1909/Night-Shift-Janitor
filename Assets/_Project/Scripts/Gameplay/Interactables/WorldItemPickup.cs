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

    private void OnEnable()
    {
        if (!Active.Contains(this)) Active.Add(this);
        var regions=FindFirstObjectByType<RoomLightingRegions>();
        if(regions)regions.RegisterMovingObject(PersistenceRoot);
    }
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

    public string InteractionPrompt => !CanInteract || _pickingUp ? string.Empty : itemData != null
        ? NightShiftJanitor.Localization.GameLocalization.Format("[E] Nhặt {0}", itemData.ItemName) :
        NightShiftJanitor.Localization.GameLocalization.Text("[E] để nhặt vật phẩm");
    public float HoldDuration => holdDuration;

    private bool _pickingUp, _grabbed, _wasLit;
    private readonly System.Collections.Generic.List<Behaviour> _hiddenBehaviours = new();
    private readonly System.Collections.Generic.List<Renderer> _hiddenRenderers = new();
    private readonly System.Collections.Generic.List<Collider> _hiddenColliders = new();
    private readonly System.Collections.Generic.List<Rigidbody> _frozenBodies = new();

    /// <summary>
    /// E starts a pick-up (PlayerPickupController): the item stays in the world while the player bends down, leaves it
    /// when the hand reaches it, and lands in the hotbar, already in hand, only when the animation is over.
    /// A full hotbar refuses before anything plays.
    /// </summary>
    public void Interact(GameObject interactor)
    {
        if (itemData == null)
        {
            Debug.LogWarning("Item chưa được gắn ItemDataSO", this);
            return;
        }

        //Return if not correct required item
        if (!CanInteract || _pickingUp || interactor == null) return;
        if (!interactor.TryGetComponent<InventorySystem>(out var inventory)) return;
        if (!inventory.CanAddItem(itemData))
        {
            Debug.Log("Inventory is full");
            return;
        }

        if (!interactor.TryGetComponent(out PlayerPickupController picker))
            picker = interactor.AddComponent<PlayerPickupController>();
        picker.Begin(this, inventory);
    }

    internal void MarkPickingUp() => _pickingUp = true;

    /// <summary>The hand reaches the item: it leaves the world (hidden, no collisions) but is not added yet.</summary>
    internal void Grab(GameObject interactor)
    {
        if (_grabbed) return;
        _grabbed = true;
        // A flashlight dropped while on comes back lit (read before its beam is hidden).
        DroppedFlashlightLight droppedBeam = GetComponentInParent<DroppedFlashlightLight>();
        _wasLit = droppedBeam != null && droppedBeam.IsLit;
        if (itemData.PickupSfx != null)
            NightShiftJanitor.Audio.GameSfx.PlayPickup(itemData.PickupSfx, PersistenceRoot.transform.position);
        else if (itemData.ItemType == ItemType.Trash && interactor != null && interactor.TryGetComponent<PlayerInteraction>(out var interaction))
            interaction.PlayTrashPickupSound(PersistenceRoot.transform.position);
        else NightShiftJanitor.Audio.GameSfx.Play(IsCleaningPickup ? NightShiftJanitor.Audio.SfxId.ToolPickup : NightShiftJanitor.Audio.SfxId.ItemPickup);
        SetHiddenInWorld(true);
    }

    /// <summary>The pick-up is over: into the hotbar and straight into the hand. False (item back in the world) if it no
    /// longer fits.</summary>
    internal bool Complete(InventorySystem inventory)
    {
        if (inventory == null || !inventory.TryAddItemToHand(itemData))
        {
            Debug.Log("Inventory is full");
            CancelPickup();
            return false;
        }
        if (_wasLit) inventory.KeepFlashlightLit(itemData);
        if (objectiveId != ObjectiveId.None && itemData.ItemType != ItemType.Trash)
            MissionEvents.ReportProgress(objectiveId, 1);
        PersistentWorldObject.MarkRemoved(PersistenceRoot);
        Destroy(pickupRoot != null ? pickupRoot : gameObject);
        return true;
    }

    /// <summary>Puts the item back as it was (the pick-up was interrupted).</summary>
    internal void CancelPickup()
    {
        SetHiddenInWorld(false);
        _pickingUp = _grabbed = false;
    }

    private void SetHiddenInWorld(bool hidden)
    {
        if (hidden)
        {
            foreach (Renderer renderer in PersistenceRoot.GetComponentsInChildren<Renderer>())
                if (renderer.enabled) { renderer.enabled = false; _hiddenRenderers.Add(renderer); }
            foreach (Collider collider in PersistenceRoot.GetComponentsInChildren<Collider>())
                if (collider.enabled) { collider.enabled = false; _hiddenColliders.Add(collider); }
            foreach (Light light in PersistenceRoot.GetComponentsInChildren<Light>())
                if (light.enabled) { light.enabled = false; _hiddenBehaviours.Add(light); }
            // Without colliders a falling body would drop through the floor.
            foreach (Rigidbody body in PersistenceRoot.GetComponentsInChildren<Rigidbody>())
                if (!body.isKinematic) { body.isKinematic = true; _frozenBodies.Add(body); }
            return;
        }
        foreach (Renderer renderer in _hiddenRenderers) if (renderer != null) renderer.enabled = true;
        foreach (Collider collider in _hiddenColliders) if (collider != null) collider.enabled = true;
        foreach (Behaviour behaviour in _hiddenBehaviours) if (behaviour != null) behaviour.enabled = true;
        foreach (Rigidbody body in _frozenBodies) if (body != null) body.isKinematic = false;
        _hiddenRenderers.Clear();
        _hiddenColliders.Clear();
        _hiddenBehaviours.Clear();
        _frozenBodies.Clear();
    }
}
