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
    public IReadOnlyList<Renderer> OutlineRenderers => _outlineRenderers;
    public static readonly List<GuidanceTarget> Targets = new();
    public GuidanceRole Role => role;
    public ObjectiveId Objective => objective;
    public bool Interacted { get; private set; }
    private NightShiftJanitor.Gameplay.LightSwitchInteract _lightSwitch;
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

    private void BuildOutlines(IEnumerable<MeshFilter> sources)
    {
        if (outlineMaterial == null || _outlines.Count != 0) return;
        foreach (var source in sources)
        {
            if (source.name == "GuidanceOutline" || source.sharedMesh == null || source.GetComponent<MeshRenderer>() == null) continue;
            var renderer = CreateOutlineRenderer(source, outlineMaterial, "GuidanceOutline");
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
        return renderer;
    }

    public void SetHighlighted(bool value)
    {
        foreach (var outline in _outlines)
            if (outline != null && outline.activeSelf != value) outline.SetActive(value);
    }
}
