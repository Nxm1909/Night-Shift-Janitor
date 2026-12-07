using System.Collections.Generic;
using UnityEngine;

public enum GuidanceRole { Note, Cart, Elevator, ElevatorButton, Door, Objective, Flashlight, ElevatorCallButton, PowerCheck }
public sealed class GuidanceTarget : MonoBehaviour
{
    [SerializeField] private GuidanceRole role;
    [SerializeField] private ObjectiveId objective;
    [SerializeField] private Material outlineMaterial;
    private readonly List<GameObject> _outlines = new();
    private readonly List<Renderer> _outlineRenderers = new();
    private Vector4 _frontSlice;
    private static readonly int FrontSlice = Shader.PropertyToID("_GuidanceFrontSlice");
    private static readonly int FlatAxis = Shader.PropertyToID("_GuidanceFlatAxis");
    private static readonly int BoundsCenter = Shader.PropertyToID("_GuidanceBoundsCenter");
    private static readonly int FrontOnly = Shader.PropertyToID("_GuidanceFrontOnly");
    public bool IsHighlighted { get; private set; }
    public bool UsesViewFacingHighlight => role == GuidanceRole.Door || role == GuidanceRole.Elevator;
    public bool IsCleaningTarget => IsCleaningObjective(objective) ||
        (TryGetComponent<NightShiftJanitor.Gameplay.TaskInteractable>(out var task) && IsCleaningObjective(task.Objective)) ||
        (TryGetComponent<WorldItemPickup>(out var pickup) && pickup.IsCleaningPickup);
    private static bool IsCleaningObjective(ObjectiveId id) => id == ObjectiveId.CollectCan ||
        id == ObjectiveId.CleanPuddle || id == ObjectiveId.SweepTrash || id == ObjectiveId.CleanBlood || id == ObjectiveId.CleanBoard;
    public IReadOnlyList<Renderer> OutlineRenderers => _outlineRenderers;
    public static readonly List<GuidanceTarget> Targets = new();
    public GuidanceRole Role => role;
    public ObjectiveId Objective => objective;
    public bool Interacted { get; private set; }
    private NightShiftJanitor.Gameplay.LightSwitchInteract _lightSwitch;
    private SpriteRenderer _objectiveSprite;
    private Color _spriteColor;
    public bool IsAvailable => !Interacted && (_lightSwitch == null || _lightSwitch.LightsOn || _lightSwitch.CanCheckPower);
    private void Awake() => _lightSwitch = GetComponent<NightShiftJanitor.Gameplay.LightSwitchInteract>();
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Targets.Clear();
    private void OnEnable() { if (!Targets.Contains(this)) Targets.Add(this); }
    private void OnDisable() { Targets.Remove(this); SetHighlighted(false); }
    public void NotifyInteraction() { Interacted = true; SetHighlighted(false); }
    public void ResetInteraction() => Interacted = false;
    private void Start() => BuildOutlines(GetComponentsInChildren<MeshFilter>(true));

    internal void Configure(GuidanceRole targetRole, Material material, IEnumerable<MeshFilter> sources)
    {
        role = targetRole;
        outlineMaterial = material;
        BuildOutlines(sources);
    }

    internal void ConfigureObjectiveSprite(ObjectiveId targetObjective, SpriteRenderer sprite)
    {
        role = GuidanceRole.Objective;
        objective = targetObjective;
        _objectiveSprite = sprite;
        _spriteColor = sprite.color;
    }

    internal void SetFrontSlice(Vector3 outward, float depth)
    {
        _frontSlice = new Vector4(outward.x, outward.y, outward.z, depth);
        foreach (Renderer renderer in _outlineRenderers) SetFrontSlice(renderer);
    }

    private void SetFrontSlice(Renderer renderer)
    {
        var properties = new MaterialPropertyBlock();
        renderer.GetPropertyBlock(properties);
        properties.SetVector(FrontSlice, _frontSlice);
        properties.SetFloat(FrontOnly, UsesViewFacingHighlight ? 1f : 0f);
        renderer.SetPropertyBlock(properties);
    }

    private void BuildOutlines(IEnumerable<MeshFilter> sources)
    {
        if (IsCleaningTarget || outlineMaterial == null || _outlines.Count != 0) return;
        foreach (var source in sources)
        {
            if (source.name.Contains("Outline") || source.sharedMesh == null || source.GetComponent<MeshRenderer>() == null) continue;
            var renderer = CreateOutlineRenderer(source, outlineMaterial, "GuidanceOutline");
            SetFrontSlice(renderer);
            renderer.gameObject.SetActive(false);
            _outlines.Add(renderer.gameObject);
            _outlineRenderers.Add(renderer);
        }
    }
    internal static MeshRenderer CreateOutlineRenderer(MeshFilter source, Material material, string objectName)
    {
        var outline = new GameObject(objectName, typeof(MeshFilter), typeof(MeshRenderer));
        outline.layer = source.gameObject.layer;
        outline.transform.SetParent(source.transform, false);
        // Static batching can replace a MeshFilter with the combined floor mesh. The
        // collider retains the cabinet's own mesh and local coordinate system.
        Mesh mesh = source.sharedMesh;
        if (source.TryGetComponent(out MeshCollider collider) && collider.sharedMesh != null &&
            source.GetComponent<MeshRenderer>().isPartOfStaticBatch) mesh = collider.sharedMesh;
        outline.GetComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = outline.GetComponent<MeshRenderer>();
        var materials = new Material[mesh.subMeshCount];
        System.Array.Fill(materials, material);
        renderer.sharedMaterials = materials;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        Vector3 size = mesh.bounds.size;
        float largest = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
        var properties = new MaterialPropertyBlock();
        // Imported map meshes can have vertices far from their transform origin.
        // Facing must be measured from the outlined mesh, not that unrelated pivot.
        properties.SetVector(BoundsCenter, mesh.bounds.center);
        if (Mathf.Min(size.x, Mathf.Min(size.y, size.z)) < largest * 0.12f)
        {
            // Floor and panel meshes keep their flat face even when viewed at a shallow angle.
            Vector3 axis = size.x <= size.y && size.x <= size.z ? Vector3.right :
                size.y <= size.z ? Vector3.up : Vector3.forward;
            properties.SetVector(FlatAxis, axis);
        }
        renderer.SetPropertyBlock(properties);
        return renderer;
    }

    public void SetHighlighted(bool value, bool allowUnlitSwitch = false)
    {
        if (!this) return;
        value &= !IsCleaningTarget && isActiveAndEnabled &&
            (IsAvailable || allowUnlitSwitch && !Interacted && _lightSwitch != null && !_lightSwitch.IsPowerInterrupted);
        if (value && _outlines.Count == 0) BuildOutlines(GetComponentsInChildren<MeshFilter>(true));
        IsHighlighted = value;
        if (_objectiveSprite != null)
        {
            Color color = _spriteColor;
            if (value) color.a = 1f;
            _objectiveSprite.color = color;
        }
        foreach (var outline in _outlines)
            if (outline != null && outline.activeSelf != value) outline.SetActive(value);
    }
}
