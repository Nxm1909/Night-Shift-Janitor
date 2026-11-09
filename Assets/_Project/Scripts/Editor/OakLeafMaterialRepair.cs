using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class OakLeafMaterialRepair
{
    const string Root = "Assets/AddressableAssetsData/_Project/Prefabs/Environment/oak-tree/";
    public static void Apply()
    {
        const string texturePath = Root + "OakLeavesRGBA.png";
        const string materialPath = Root + "Oak Leaves Cutout.mat";
        if (!File.Exists(texturePath)) PackOpacity(texturePath);
        var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            var source = AssetDatabase.LoadAllAssetsAtPath(Root + "oaktree.obj").OfType<Material>().First(m => m.name == "branches_projection");
            material = new Material(source) { name = "Oak Leaves Cutout" };
            AssetDatabase.CreateAsset(material, materialPath);
        }
        material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath));
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Surface", 0);
        material.SetFloat("_AlphaClip", 1);
        material.SetFloat("_Cutoff", .45f);
        material.SetFloat("_Cull", 0);
        material.SetFloat("_ZWrite", 1);
        material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
        material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
        material.SetFloat("_Smoothness", .12f);
        material.SetFloat("_Metallic", 0);
        material.EnableKeyword("_ALPHATEST_ON");
        material.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        material.SetOverrideTag("RenderType", "TransparentCutout");
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
        EditorUtility.SetDirty(material);
        foreach (var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects()) Replace(root, material);
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Root.TrimEnd('/') }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = PrefabUtility.LoadPrefabContents(path);
            try { Replace(prefab, material); PrefabUtility.SaveAsPrefabAsset(prefab, path); }
            finally { PrefabUtility.UnloadPrefabContents(prefab); }
        }
    }

    static void Replace(GameObject root, Material material)
    {
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            var materials = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < materials.Length; i++)
                if (materials[i] != null && (materials[i].name == "branches_projection" || materials[i].name == "Oak Leaves Cutout"))
                { materials[i] = material; changed = true; }
            if (changed) { renderer.sharedMaterials = materials; EditorUtility.SetDirty(renderer); }
        }
    }

    static void PackOpacity(string path)
    {
        var colorImporter = (TextureImporter)AssetImporter.GetAtPath(Root + "leaf_mask.jpg");
        var alphaImporter = (TextureImporter)AssetImporter.GetAtPath(Root + "leaf_alpha.jpg");
        bool colorReadable = colorImporter.isReadable, alphaReadable = alphaImporter.isReadable;
        try
        {
            colorImporter.isReadable = alphaImporter.isReadable = true;
            colorImporter.SaveAndReimport(); alphaImporter.SaveAndReimport();
            var color = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "leaf_mask.jpg");
            var alpha = AssetDatabase.LoadAssetAtPath<Texture2D>(Root + "leaf_alpha.jpg");
            var pixels = color.GetPixels32(); var mask = alpha.GetPixels32();
            for (int y = 0; y < color.height; y++) for (int x = 0; x < color.width; x++)
                pixels[y * color.width + x].a = mask[(y * alpha.height / color.height) * alpha.width + x * alpha.width / color.width].r;
            var packed = new Texture2D(color.width, color.height, TextureFormat.RGBA32, false);
            packed.SetPixels32(pixels); packed.Apply();
            File.WriteAllBytes(path, packed.EncodeToPNG());
            Object.DestroyImmediate(packed);
        }
        finally
        {
            colorImporter.isReadable = colorReadable; alphaImporter.isReadable = alphaReadable;
            colorImporter.SaveAndReimport(); alphaImporter.SaveAndReimport();
        }
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = true;
        importer.maxTextureSize = 2048;
        importer.SaveAndReimport();
    }
}
