using System.Collections.Generic;
using UnityEngine;

public enum GuidanceRole { Note, Cart, Elevator, ElevatorButton, Door, Objective, Flashlight, ElevatorCallButton }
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
    public IReadOnlyList<Renderer> OutlineRenderers => _outlineRenderers;
    public static readonly List<GuidanceTarget> Targets = new();
    public GuidanceRole Role => role;
    public ObjectiveId Objective => objective;
    public bool Interacted { get; private set; }
    private NightShiftJanitor.Gameplay.LightSwitchInteract _lightSwitch;
    private SpriteRenderer _objectiveSprite;
    private Color _spriteColor;
    public bool IsAvailable => !Interacted && (_lightSwitch == null || _lightSwitch.LightsOn);
    private void Awake() => _lightSwitch = GetComponent<NightShiftJanitor.Gameplay.LightSwitchInteract>();
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Targets.Clear();
    private void OnEnable() { if (!Targets.Contains(this)) Targets.Add(this); }
    private void OnDisable() { Targets.Remove(this); SetHighlighted(false); }
    public void NotifyInteraction() { Interacted = true; SetHighlighted(false); }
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
        renderer.SetPropertyBlock(properties);
    }

    private void BuildOutlines(IEnumerable<MeshFilter> sources)
    {
        if (outlineMaterial == null || _outlines.Count != 0) return;
        foreach (var source in sources)
        {
            if (source.name == "GuidanceOutline" || source.sharedMesh == null || source.GetComponent<MeshRenderer>() == null) continue;
            var renderer = CreateOutlineRenderer(source, outlineMaterial, "GuidanceOutline");
            if (_frontSlice != Vector4.zero) SetFrontSlice(renderer);
            renderer.gameObject.SetActive(false);
            _outlines.Add(renderer.gameObject);
            _outlineRenderers.Add(renderer);
        }
    }
    internal static MeshRenderer CreateOutlineRenderer(MeshFilter source, Material material, string objectName)
    {
        var outline = new GameObject(objectName, typeof(MeshFilter), typeof(MeshRenderer));
        outline.transform.SetParent(source.transform, false);
        outline.GetComponent<MeshFilter>().sharedMesh = source.sharedMesh;
        var renderer = outline.GetComponent<MeshRenderer>();
        var materials = new Material[source.sharedMesh.subMeshCount];
        System.Array.Fill(materials, material);
        renderer.sharedMaterials = materials;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        Vector3 size = source.sharedMesh.bounds.size;
        float largest = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
        if (Mathf.Min(size.x, Mathf.Min(size.y, size.z)) < largest * 0.12f)
        {
            // Floor and panel meshes keep their flat face even when viewed at a shallow angle.
            Vector3 axis = size.x <= size.y && size.x <= size.z ? Vector3.right :
                size.y <= size.z ? Vector3.up : Vector3.forward;
            var properties = new MaterialPropertyBlock();
            properties.SetVector(FlatAxis, axis);
            renderer.SetPropertyBlock(properties);
        }
        return renderer;
    }

    public void SetHighlighted(bool value)
    {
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
