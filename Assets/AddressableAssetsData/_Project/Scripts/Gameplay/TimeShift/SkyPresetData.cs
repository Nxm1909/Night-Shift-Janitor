using UnityEngine;

/// <summary>
/// Du lieu cho 1 trang thai bau troi (Afternoon, Sunset, Night...).
/// Moi preset la 1 asset rieng, chinh truc tiep trong Inspector.
/// SkyController se lerp giua 2 preset lien tiep de tao hieu ung chuyen canh muot.
/// </summary>
[CreateAssetMenu(fileName = "SkyPreset_", menuName = "Night Shift Janitor/TimeShift/Sky Preset Data")]
public class SkyPresetData : ScriptableObject
{
    [Header("Skybox Gradient")]
    [Tooltip("Skybox zenith color. Tune separately from ambient lighting.")]
    public Color skyColorTop = new Color(0.29f, 0.56f, 0.85f);

    [Tooltip("Skybox horizon color; keep night values dark to avoid a bright horizon.")]
    public Color skyColorHorizon = new Color(0.74f, 0.89f, 0.97f);

    [Tooltip("Amount of night panorama visible in this preset.")]
    [Range(0f, 1f)]
    public float nightPanoramaBlend;

    [Header("Sun / Directional Light")]
    public Color sunColor = Color.white;

    [Tooltip("Directional sun intensity for this shift preset.")]
    [Range(0f, 8f)]
    public float sunIntensity = 1f;

    [Tooltip("Sun pitch in degrees: 90 overhead, 0 at the horizon, negative below it.")]
    public float sunRotationX = 45f;

    [Header("Ambient & Fog")]
    [Tooltip("Flat environment light color; it affects surfaces even when local lights are off.")]
    public Color ambientColor = new Color(0.66f, 0.78f, 0.88f);
    [Tooltip("Fog color blended over distant surfaces by the URP horror fog pass.")]
    public Color fogColor = new Color(0.78f, 0.88f, 0.94f);

    [Tooltip("Distance fog density used by the URP horror fog pass.")]
    [Range(0f, 0.1f)]
    public float fogDensity = 0.005f;
}
