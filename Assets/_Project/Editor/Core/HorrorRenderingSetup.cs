using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using NightShiftJanitor.Rendering;

namespace NightShiftJanitor.EditorTools
{
    /// <summary>Repeatable setup; all renderer/material assets are authored through Unity.</summary>
    public static class HorrorRenderingSetup
    {
        public const string FogMaterialPath = "Assets/_Project/Materials/ShaderMat/HorrorFog.mat";
        public const string StyleMaterialPath = "Assets/_Project/Materials/ShaderMat/HorrorStyle.mat";
        public static readonly string[] RendererPaths =
        {
            "Assets/Settings/PC_Renderer.asset",
            "Assets/Settings/Mobile_Renderer.asset"
        };

        [MenuItem("Tools/Night Shift Janitor/Rendering/Install Horror Atmosphere")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Install rendering assets outside Play mode.");

            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/_Project/Shaders/HorrorAtmosphere.shader");
            if (shader == null || ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("HorrorAtmosphere shader is missing or has compilation errors.");

            EnsureFolder("Assets/_Project/Materials/ShaderMat");
            Material fog = GetMaterial(FogMaterialPath, shader);
            Material style = GetMaterial(StyleMaterialPath, shader);
            foreach (string path in RendererPaths)
            {
                UniversalRendererData renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                if (renderer == null) throw new InvalidOperationException("Missing renderer: " + path);
                Undo.RecordObject(renderer, "Install horror atmosphere");
                InstallFeature<HorrorFogRendererFeature>(renderer, fog, "Horror Distance Fog");
                InstallFeature<HorrorStyleRendererFeature>(renderer, style, "Horror Visual Style");
                // Serialize the subasset IDs so URP can recover feature references after reimport.
                SerializedObject serialized = new SerializedObject(renderer);
                SerializedProperty map = serialized.FindProperty("m_RendererFeatureMap");
                map.arraySize = renderer.rendererFeatures.Count;
                for (int i = 0; i < renderer.rendererFeatures.Count; i++)
                {
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(renderer.rendererFeatures[i], out string _, out long id);
                    map.GetArrayElementAtIndex(i).longValue = id;
                }
                serialized.ApplyModifiedPropertiesWithoutUndo();
                renderer.SetDirty();
                EditorUtility.SetDirty(renderer);
            }
            AssetDatabase.SaveAssets();
        }

        public const string DarknessFogMaterialPath = "Assets/_Project/Materials/ShaderMat/DarknessFog.mat";

        /// <summary>The indoor darkness fog (DarknessFogRendererFeature) on every gameplay renderer.</summary>
        [MenuItem("Tools/Night Shift Janitor/Rendering/Install Darkness Fog")]
        public static void InstallDarknessFog()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Install rendering assets outside Play mode.");
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/_Project/Shaders/DarknessFog.shader");
            if (shader == null || ShaderUtil.ShaderHasError(shader))
                throw new InvalidOperationException("DarknessFog shader is missing or has compilation errors.");
            EnsureFolder("Assets/_Project/Materials/ShaderMat");
            Material material = GetMaterial(DarknessFogMaterialPath, shader);
            foreach (string path in RendererPaths)
            {
                UniversalRendererData renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                if (renderer == null) throw new InvalidOperationException("Missing renderer: " + path);
                Undo.RecordObject(renderer, "Install darkness fog");
                InstallFeature<DarknessFogRendererFeature>(renderer, material, "Darkness Fog");
                SerializedObject serialized = new SerializedObject(renderer);
                SerializedProperty map = serialized.FindProperty("m_RendererFeatureMap");
                map.arraySize = renderer.rendererFeatures.Count;
                for (int i = 0; i < renderer.rendererFeatures.Count; i++)
                {
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(renderer.rendererFeatures[i], out string _, out long id);
                    map.GetArrayElementAtIndex(i).longValue = id;
                }
                serialized.ApplyModifiedPropertiesWithoutUndo();
                renderer.SetDirty();
                EditorUtility.SetDirty(renderer);
            }
            AssetDatabase.SaveAssets();
        }

        private static void InstallFeature<T>(UniversalRendererData renderer, Material material, string name)
            where T : FullScreenPassRendererFeature
        {
            T feature = renderer.rendererFeatures.OfType<T>().SingleOrDefault();
            if (feature == null)
            {
                feature = ScriptableObject.CreateInstance<T>();
                feature.name = name;
                AssetDatabase.AddObjectToAsset(feature, renderer);
                renderer.rendererFeatures.Add(feature);
            }
            Undo.RecordObject(feature, "Configure horror atmosphere");
            feature.passMaterial = material;
            feature.SetActive(true);
            feature.Create();
            EditorUtility.SetDirty(feature);
        }

        [MenuItem("Tools/Night Shift Janitor/Rendering/Apply Pixel Distance Horror Preset")]
        public static void ApplyPixelDistancePreset()
        {
            Install();
            foreach (string path in RendererPaths)
            {
                var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
                var style = renderer.rendererFeatures.OfType<HorrorStyleRendererFeature>().Single();
                Undo.RecordObject(style, "Pixel distance horror preset");
                var settings = new SerializedObject(style);
                SetFloat(settings, "strength", 1f);
                SetFloat(settings, "virtualHeight", 360f);
                SetFloat(settings, "softness", 0f);
                SetFloat(settings, "farBlurStart", 6f);
                SetFloat(settings, "farBlurEnd", 28f);
                SetFloat(settings, "farBlurRadius", 3f);
                SetFloat(settings, "farBlurStrength", 1f);
                settings.FindProperty("shadowBands").intValue = 8;
                SetFloat(settings, "shadowThreshold", 0.35f);
                SetFloat(settings, "shadowStylization", 0.45f);
                settings.ApplyModifiedProperties();
                style.Create();
                EditorUtility.SetDirty(style);

                var fog = renderer.rendererFeatures.OfType<HorrorFogRendererFeature>().Single();
                Undo.RecordObject(fog, "Stronger distance fog");
                settings = new SerializedObject(fog);
                SetFloat(settings, "densityMultiplier", 1.7f);
                SetFloat(settings, "minimumDensity", 0.024f);
                SetFloat(settings, "clearNearDistance", 5f);
                SetFloat(settings, "maximumOpacity", 0.75f);
                settings.ApplyModifiedProperties();
                EditorUtility.SetDirty(fog);
                renderer.SetDirty();
            }
            // Sharp shadow edges survive pixel sampling better than a soft PCF penumbra.
            foreach (string path in new[] { "Assets/Settings/PC_RPAsset.asset", "Assets/Settings/Mobile_RPAsset.asset" })
            {
                var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
                if (pipeline == null) continue;
                Undo.RecordObject(pipeline, "Pixel horror hard shadows");
                var settings = new SerializedObject(pipeline);
                settings.FindProperty("m_SoftShadowsSupported").boolValue = false;
                settings.ApplyModifiedProperties();
                EditorUtility.SetDirty(pipeline);
            }
            AssetDatabase.SaveAssets();
        }

        private static void SetFloat(SerializedObject settings, string name, float value)
        {
            settings.FindProperty(name).floatValue = value;
        }

        private static Material GetMaterial(string path, Shader shader)
        {
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            else if (material.shader != shader)
                throw new InvalidOperationException("Existing material uses another shader: " + path);
            return material;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }

        public static object Inspect()
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/_Project/Shaders/HorrorAtmosphere.shader");
            return new
            {
                shaderErrors = shader != null ? ShaderUtil.GetShaderMessages(shader).Select(m => m.message).ToArray() : new[] { "Missing shader" },
                renderers = RendererPaths.Select(path => new
                {
                    path,
                    features = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path).rendererFeatures
                        .OfType<FullScreenPassRendererFeature>()
                        .Select(f => new { f.name, active = f.isActive, point = f.injectionPoint.ToString(), f.passIndex,
                            requirements = f.requirements.ToString(), material = AssetDatabase.GetAssetPath(f.passMaterial) }).ToArray()
                }).ToArray()
            };
        }
    }
}
