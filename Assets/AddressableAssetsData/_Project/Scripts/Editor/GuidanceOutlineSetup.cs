using System.Linq;
using NightShiftJanitor.Rendering;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

public static class GuidanceOutlineSetup
{
    [MenuItem("Tools/Night Shift Janitor/Rendering/Enable clear through-wall guidance")]
    public static void Install()
    {
        var mask = Shader.Find("NightShiftJanitor/GuidanceSilhouetteMask");
        var composite = Shader.Find("NightShiftJanitor/GuidanceOutlineComposite");
        if (mask == null || composite == null) throw new System.InvalidOperationException("Import outline shaders first.");
        foreach (string path in new[] { "Assets/Settings/PC_Renderer.asset", "Assets/Settings/Mobile_Renderer.asset" })
        {
            var renderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(path);
            if (renderer == null) continue;
            var feature = renderer.rendererFeatures.OfType<GuidanceOutlineRendererFeature>().FirstOrDefault();
            if (feature == null)
            {
                feature = ScriptableObject.CreateInstance<GuidanceOutlineRendererFeature>();
                feature.name = "Clear Through-Wall Guidance";
                AssetDatabase.AddObjectToAsset(feature, renderer);
                renderer.rendererFeatures.Add(feature);
            }
            var so = new SerializedObject(feature);
            so.FindProperty("maskShader").objectReferenceValue = mask;
            so.FindProperty("compositeShader").objectReferenceValue = composite;
            so.ApplyModifiedPropertiesWithoutUndo();
            feature.SetActive(true); feature.Create();
            EditorUtility.SetDirty(feature); renderer.SetDirty(); EditorUtility.SetDirty(renderer);
        }
        var outlineMaterial = AssetDatabase.LoadAssetAtPath<Material>(
            "Assets/AddressableAssetsData/_Project/Materials/ShaderMat/GuidanceOutline.mat");
        if (outlineMaterial != null) { outlineMaterial.shader = mask; EditorUtility.SetDirty(outlineMaterial); }
        AssetDatabase.SaveAssets();
        Debug.Log("Guidance outline feature installed; existing horror/post-processing features unchanged.");
    }
}
