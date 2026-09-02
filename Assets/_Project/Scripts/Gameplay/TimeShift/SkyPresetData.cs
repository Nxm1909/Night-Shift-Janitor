using UnityEngine;

/// <summary>
/// Du lieu cho 1 trang thai bau troi (Afternoon, Sunset, Evening, Night...).
/// Moi preset la 1 asset rieng, chinh truc tiep trong Inspector.
/// SkyController se lerp giua 2 preset lien tiep de tao hieu ung chuyen canh muot.
/// </summary>
[CreateAssetMenu(fileName = "SkyPreset_", menuName = "Night Shift Janitor/TimeShift/Sky Preset Data")]
public class SkyPresetData : ScriptableObject
{
    [Header("Skybox Gradient")]
    [Tooltip("Mau tren dinh bau troi (thien dinh)")]
    public Color skyColorTop = new Color(0.29f, 0.56f, 0.85f);

    [Tooltip("Mau o duong chan troi")]
    public Color skyColorHorizon = new Color(0.74f, 0.89f, 0.97f);

    [Header("Sun / Directional Light")]
    public Color sunColor = Color.white;

    [Range(0f, 8f)]
    public float sunIntensity = 1f;

    [Tooltip("Goc xoay quanh truc X (pitch). 90 = dinh dau, 0 = ngang duong chan troi, am = duoi duong chan troi")]
    public float sunRotationX = 45f;

    [Header("Ambient & Fog")]
    public Color ambientColor = new Color(0.66f, 0.78f, 0.88f);
    public Color fogColor = new Color(0.78f, 0.88f, 0.94f);

    [Range(0f, 0.1f)]
    public float fogDensity = 0.005f;
}
