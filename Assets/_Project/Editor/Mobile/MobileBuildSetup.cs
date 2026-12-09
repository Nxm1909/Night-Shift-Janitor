using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NightShiftJanitor.Core;
using NightShiftJanitor.Rendering;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.Management;

namespace NightShiftJanitor.Editor.Mobile
{
    /// <summary>
    /// One-click setup and build for the Android game (the AR minigame keeps its own profile and settings).
    /// Every step only adds mobile assets or Android-only overrides, so the PC build is unchanged.
    /// Tools > Night Shift Janitor > Mobile.
    /// </summary>
    public static class MobileBuildSetup
    {
        private const string MenuRoot = "Tools/Night Shift Janitor/Mobile/";
        private const string PcRenderer = "Assets/Settings/PC_Renderer.asset";
        private const string PcAsset = "Assets/Settings/PC_RPAsset.asset";
        public const string MobileRenderer = "Assets/Settings/Mobile_Game_Renderer.asset";
        public const string MobileAsset = "Assets/Settings/Mobile_Game_RPAsset.asset";
        private const string ArRenderer = "Assets/_Project/AR/Settings/AR_Renderer.asset";
        private const string ArProfile = "Assets/Settings/Build Profiles/Android AR.asset";
        public const string GameProfile = "Assets/Settings/Build Profiles/Android Game.asset";
        private const string GameScene = "Assets/Scenes/MainScene.unity";
        /// <summary>The AR minigame, loaded on top of the game when the shift's QR code is tapped (MobileArMinigame).</summary>
        private const string ArScene = "Assets/_Project/AR/Scenes/ARMinigame.unity";
        private const string ArCoreSettingsPath = "Assets/XR/Settings/ARCoreSettings.asset";
        public const string ApkPath = "Builds/Android/NightShiftJanitor.apk";
        private const string GamePackage = "com.nightshiftjanitor.game";
        private const string GameDefine = "NSJ_MOBILE";

        // ---- Touch simulation ------------------------------------------------------------------------------

        [MenuItem(MenuRoot + "Simulate Touch In Editor")]
        private static void ToggleSimulation()
        {
            bool on = !EditorPrefs.GetBool(MobilePlatform.SimulatePrefKey, false);
            EditorPrefs.SetBool(MobilePlatform.SimulatePrefKey, on);
            Debug.Log($"[Mobile] Touch HUD simulation in the Editor: {(on ? "ON" : "OFF")} (applies from the next Play).");
        }

        [MenuItem(MenuRoot + "Simulate Touch In Editor", true)]
        private static bool ToggleSimulationValidate()
        {
            Menu.SetChecked(MenuRoot + "Simulate Touch In Editor", EditorPrefs.GetBool(MobilePlatform.SimulatePrefKey, false));
            return true;
        }

        // ---- 1. Rendering ----------------------------------------------------------------------------------

        /// <summary>
        /// Mobile_Game_Renderer: a copy of the PC renderer (Forward+, same horror passes, SSAO).
        /// Mobile_Game_RPAsset: the PC settings (native scale, 4 cascades, PC shadow maps and soft shadows): this
        /// is the High tier; MobileGraphics lowers it at runtime for Balanced / Battery saver. Quality level
        /// "Mobile Game" (Android only) uses it; the MobileDetail layer is added for distance culling.
        /// </summary>
        [MenuItem(MenuRoot + "1 - Setup Rendering")]
        public static string SetupRendering()
        {
            var log = new List<string>();
            if (AssetDatabase.LoadAssetAtPath<UniversalRendererData>(MobileRenderer) == null)
            {
                if (!AssetDatabase.CopyAsset(PcRenderer, MobileRenderer)) throw new Exception("Could not copy " + PcRenderer);
                log.Add("created " + MobileRenderer);
            }
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(MobileRenderer);
            foreach (ScriptableRendererFeature feature in renderer.rendererFeatures)
            {
                if (feature == null) continue;
                // SSAO stays on in the asset (the High tier is the PC picture and its shader variants must be
                // built); MobileGraphics switches it off at runtime for the lower tiers.
                if (feature.GetType().Name == "ScreenSpaceAmbientOcclusion" && !feature.isActive)
                {
                    feature.SetActive(true);
                    log.Add("SSAO on in the mobile renderer (lower tiers turn it off at runtime)");
                }
            }
            var rendererSo = new SerializedObject(renderer);
            SetInt(rendererSo, "m_RenderingMode", 2);        // Forward+: the building has ~200 realtime lamps
            SetInt(rendererSo, "m_DepthPrimingMode", 0);     // no depth prepass on tile GPUs
            SetInt(rendererSo, "m_IntermediateTextureMode", 0);
            rendererSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(renderer);

            if (AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(MobileAsset) == null)
            {
                if (!AssetDatabase.CopyAsset(PcAsset, MobileAsset)) throw new Exception("Could not copy " + PcAsset);
                log.Add("created " + MobileAsset);
            }
            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(MobileAsset);
            var assetSo = new SerializedObject(asset);
            SerializedProperty list = assetSo.FindProperty("m_RendererDataList");
            // Renderer 1: the AR camera of the AR minigame (camera picture only, no horror passes); ArCameraTuning
            // picks it by name when the AR scene is loaded on top of the game.
            var arRenderer = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(ArRenderer);
            list.arraySize = arRenderer != null ? 2 : 1;
            list.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
            if (arRenderer != null) list.GetArrayElementAtIndex(1).objectReferenceValue = arRenderer;
            SetInt(assetSo, "m_DefaultRendererIndex", 0);
            SetBool(assetSo, "m_FsrOverrideSharpness", true);
            SetFloat(assetSo, "m_FsrSharpness", .85f);
            // The asset is the High tier = the PC picture; lower tiers scale it down at runtime.
            var pcSo = new SerializedObject(AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PcAsset));
            SetBool(assetSo, "m_EnableLODCrossFade", pcSo.FindProperty("m_EnableLODCrossFade").boolValue);
            SetInt(assetSo, "m_SoftShadowQuality", pcSo.FindProperty("m_SoftShadowQuality").intValue);
            SetInt(assetSo, "m_StoreActionsOptimization", 0);
            assetSo.ApplyModifiedPropertiesWithoutUndo();
            asset.msaaSampleCount = 1;
            asset.supportsHDR = true;
            asset.renderScale = 1f;
            asset.upscalingFilter = UpscalingFilterSelection.Auto;
            // No shader reads the opaque copy, and every depth user (fog, style, SSAO) requests
            // depth itself, so skip the per-frame full-screen copies on tile GPUs.
            asset.supportsCameraOpaqueTexture = false;
            asset.supportsCameraDepthTexture = false;
            asset.shadowDistance = 20f;
            asset.shadowCascadeCount = 4;
            asset.mainLightShadowmapResolution = 2048;
            asset.additionalLightsShadowmapResolution = 2048;
            var shadowSo = new SerializedObject(asset);
            SetBool(shadowSo, "m_AdditionalLightShadowsSupported", true);
            SetBool(shadowSo, "m_SoftShadowsSupported", true);
            shadowSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();

            log.Add(EnsureQualityLevel(asset));
            log.Add(EnsureDetailLayer());
            AssetDatabase.SaveAssets();
            return string.Join("\n", log);
        }

        private static string EnsureQualityLevel(UniversalRenderPipelineAsset asset)
        {
            UnityEngine.Object quality = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0];
            var so = new SerializedObject(quality);
            SerializedProperty levels = so.FindProperty("m_QualitySettings");
            int index = -1, pc = -1;
            for (int i = 0; i < levels.arraySize; i++)
            {
                string name = levels.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue;
                if (name == MobileGraphics.QualityLevelName) index = i;
                if (name == "PC") pc = i;
            }
            string result = "quality level updated";
            if (index < 0)
            {
                int source = pc >= 0 ? pc : levels.arraySize - 1;
                // Appending keeps the existing indices (and the per-platform defaults that point at them).
                levels.arraySize++;
                index = levels.arraySize - 1;
                CopyLevel(levels.GetArrayElementAtIndex(source), levels.GetArrayElementAtIndex(index));
                result = "quality level 'Mobile Game' added";
            }
            SerializedProperty level = levels.GetArrayElementAtIndex(index);
            level.FindPropertyRelative("name").stringValue = MobileGraphics.QualityLevelName;
            level.FindPropertyRelative("customRenderPipeline").objectReferenceValue = asset;
            level.FindPropertyRelative("vSyncCount").intValue = 0;
            level.FindPropertyRelative("antiAliasing").intValue = 0;
            level.FindPropertyRelative("anisotropicTextures").intValue = 1;      // per texture
            level.FindPropertyRelative("skinWeights").intValue = 4;              // like PC
            level.FindPropertyRelative("realtimeReflectionProbes").boolValue = false;
            level.FindPropertyRelative("lodBias").floatValue = 1f;
            level.FindPropertyRelative("maximumLODLevel").intValue = 0;
            level.FindPropertyRelative("enableLODCrossFade").boolValue = false;
            level.FindPropertyRelative("globalTextureMipmapLimit").intValue = 0;  // full-resolution textures
            // No mip streaming: textures that no renderer uses (full-screen effect noise, UI overlays) would stay at
            // their smallest mip and turn into blocks. The phones have the memory for full textures.
            level.FindPropertyRelative("streamingMipmapsActive").boolValue = false;
            level.FindPropertyRelative("streamingMipmapsAddAllCameras").boolValue = true;
            level.FindPropertyRelative("streamingMipmapsMemoryBudget").floatValue = 768f;
            level.FindPropertyRelative("streamingMipmapsMaxLevelReduction").intValue = 2;
            level.FindPropertyRelative("streamingMipmapsRenderersPerFrame").intValue = 512;
            level.FindPropertyRelative("particleRaycastBudget").intValue = 64;
            level.FindPropertyRelative("asyncUploadTimeSlice").intValue = 2;
            level.FindPropertyRelative("asyncUploadBufferSize").intValue = 16;
            // Android only: PC never picks it and its variants stay out of the PC build.
            SerializedProperty excluded = level.FindPropertyRelative("excludedTargetPlatforms");
            string[] platforms = { "Standalone", "WebGL", "iPhone", "Windows Store Apps", "PS4", "PS5", "XboxOne",
                "GameCoreScarlett", "GameCoreXboxOne", "Nintendo Switch", "tvOS", "Server", "Lumin", "Stadia" };
            excluded.arraySize = platforms.Length;
            for (int i = 0; i < platforms.Length; i++) excluded.GetArrayElementAtIndex(i).stringValue = platforms[i];
            so.ApplyModifiedPropertiesWithoutUndo();
            return result;
        }

        private static void CopyLevel(SerializedProperty from, SerializedProperty to)
        {
            SerializedProperty source = from.Copy(), end = from.GetEndProperty();
            if (!source.NextVisible(true)) return;
            do
            {
                SerializedProperty target = to.FindPropertyRelative(source.name);
                if (target == null || source.propertyType == SerializedPropertyType.Generic) continue;
                switch (source.propertyType)
                {
                    case SerializedPropertyType.Integer: target.intValue = source.intValue; break;
                    case SerializedPropertyType.Boolean: target.boolValue = source.boolValue; break;
                    case SerializedPropertyType.Float: target.floatValue = source.floatValue; break;
                    case SerializedPropertyType.String: target.stringValue = source.stringValue; break;
                    case SerializedPropertyType.Enum: target.enumValueIndex = source.enumValueIndex; break;
                    case SerializedPropertyType.ObjectReference: target.objectReferenceValue = source.objectReferenceValue; break;
                    case SerializedPropertyType.Vector3: target.vector3Value = source.vector3Value; break;
                }
            } while (source.NextVisible(false) && !SerializedProperty.EqualContents(source, end));
        }

        private static string EnsureDetailLayer()
        {
            if (LayerMask.NameToLayer(MobileGraphics.DetailLayerName) >= 0) return "layer MobileDetail present";
            var tags = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            SerializedProperty layers = tags.FindProperty("layers");
            for (int i = 9; i < layers.arraySize; i++)
            {
                SerializedProperty layer = layers.GetArrayElementAtIndex(i);
                if (!string.IsNullOrEmpty(layer.stringValue)) continue;
                layer.stringValue = MobileGraphics.DetailLayerName;
                tags.ApplyModifiedPropertiesWithoutUndo();
                return $"layer {i} = MobileDetail (distance-culled small props, mobile only)";
            }
            return "WARNING: no free layer for MobileDetail";
        }

        // ---- 2. Android import overrides -------------------------------------------------------------------

        /// <summary>
        /// Android-only texture and audio overrides: ASTC 6x6 for world textures, 4x4 for normal maps, UI and small
        /// textures, nothing above 2048, effect noise textures uncompressed. Small uncompressed pixel-art textures stay uncompressed
        /// so their pixels stay exact. Audio: Vorbis, streamed when long, decompressed when short.
        /// PC import settings are not touched.
        /// </summary>
        [MenuItem(MenuRoot + "2 - Android Texture And Audio Overrides")]
        public static string ApplyImportOverrides()
        {
            string[] folders = { "Assets/_Project", "Assets/ThirdParty", "Assets/Resources" };
            int textures = 0, audio = 0, skipped = 0;
            var changed = new List<string>();
            HashSet<string> closeUp = CollectCloseUpTextures();
            foreach (string guid in AssetDatabase.FindAssets("t:Texture", folders))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.Contains("/Editor/")) continue;
                if (AssetImporter.GetAtPath(path) is not TextureImporter importer) continue;
                if (ConfigureTexture(importer, path, closeUp.Contains(path))) changed.Add(path); else skipped++;
                textures++;
            }
            foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", folders))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetImporter.GetAtPath(path) is not AudioImporter importer) continue;
                if (ConfigureAudio(importer, path)) changed.Add(path);
                audio++;
            }
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string path in changed) AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            }
            finally { AssetDatabase.StopAssetEditing(); }
            return $"textures checked {textures}, audio checked {audio}, reimported {changed.Count} (unchanged {skipped}).";
        }

        /// <summary>
        /// Textures the player sees large on screen keep 2048 on Android: environment surfaces (renderers of 2 m and
        /// more in MainScene: walls, floors, doors, the elevator cabin), the pushed cart, characters (skinned meshes, Models/Entity), items held in front of the camera
        /// (Prefabs/HeldItems), the sky, and every UI / Resources texture. Everything else is a prop that never
        /// fills a phone screen, so 1024 is still sharper than the panel can show.
        /// </summary>
        public static HashSet<string> CollectCloseUpTextures()
        {
            var keep = new HashSet<string>();
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != GameScene) scene = EditorSceneManager.OpenScene(GameScene, OpenSceneMode.Additive);
            var materials = new HashSet<Material>();
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                Vector3 size = renderer.bounds.size;
                // Walls, floors, doors and the elevator cabin are built from pieces of 2-4 m that the player walks
                // right next to; the pushed cart fills the bottom of the screen.
                bool large = Mathf.Max(size.x, Mathf.Max(size.y, size.z)) >= 2f;
                bool pushedCart = renderer.GetComponentInParent<PushableCart>(true) != null;
                bool elevator = renderer.GetComponentInParent<NightShiftJanitor.Gameplay.TimeShift.Elevator>(true) != null;   // the player rides inside
                if (!large && !pushedCart && !elevator && renderer is not SkinnedMeshRenderer) continue;
                foreach (Material material in renderer.sharedMaterials) if (material != null) materials.Add(material);
            }
            if (RenderSettings.skybox != null) materials.Add(RenderSettings.skybox);
            foreach (Material material in materials)
            foreach (string dependency in AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(material), false))
                keep.Add(dependency);
            // Held items, characters, the sky, and the X10 building the title menu camera looks at up close.
            foreach (string folder in new[] { "Assets/_Project/Prefabs/HeldItems", "Assets/_Project/Models/Entity",
                         "Assets/_Project/Settings/TimeShiftSystem", "Assets/_Project/Prefabs/Buildings/Map_X10" })
            {
                if (!AssetDatabase.IsValidFolder(folder)) continue;
                foreach (string guid in AssetDatabase.FindAssets("t:Prefab t:Material t:Model t:Texture", new[] { folder }))
                foreach (string dependency in AssetDatabase.GetDependencies(AssetDatabase.GUIDToAssetPath(guid), true))
                    keep.Add(dependency);
            }
            return keep;
        }

        private static bool ConfigureTexture(TextureImporter importer, string path, bool closeUp)
        {
            importer.GetSourceTextureWidthAndHeight(out int width, out int height);
            int largest = Mathf.Max(width, height);
            TextureImporterPlatformSettings android = importer.GetPlatformTextureSettings("Android");
            bool uncompressedPixelArt = importer.textureCompression == TextureImporterCompression.Uncompressed && largest <= 512;
            bool hdr = path.EndsWith(".exr", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".hdr", StringComparison.OrdinalIgnoreCase);
            bool fine = importer.textureType == TextureImporterType.NormalMap || importer.textureType == TextureImporterType.Sprite ||
                        importer.textureType == TextureImporterType.GUI || importer.textureType == TextureImporterType.Cursor ||
                        largest <= 256;
            TextureImporterFormat format = hdr ? TextureImporterFormat.ASTC_HDR_6x6
                : fine ? TextureImporterFormat.ASTC_4x4 : TextureImporterFormat.ASTC_6x6;
            bool interfaceArt = importer.textureType is TextureImporterType.Sprite or TextureImporterType.GUI or TextureImporterType.Cursor ||
                                path.Contains("/Resources/") || path.Contains("/Textures/UI/");
            int maxSize = Mathf.Min(importer.maxTextureSize, closeUp || interfaceArt ? 2048 : 1024);

            // Noise/LUT-style data read by full-screen shaders (VHS dropouts compare noise against a threshold):
            // compression shifts the values and draws black blocks, so they stay exact (they are small).
            bool effectData = importer.textureType == TextureImporterType.Default && largest <= 512 &&
                              (path.Contains("/VHSEffectURP/") || path.Contains("/Resources/"));
            if (effectData)
            {
                format = TextureImporterFormat.RGBA32;
                uncompressedPixelArt = false;
            }

            bool dirty = false;
            if (uncompressedPixelArt)
            {
                if (android.overridden) { android.overridden = false; importer.SetPlatformTextureSettings(android); dirty = true; }
            }
            else if (!android.overridden || android.format != format || android.maxTextureSize != maxSize)
            {
                android.overridden = true;
                android.format = format;
                android.maxTextureSize = maxSize;
                android.compressionQuality = (int)TextureCompressionQuality.Normal;
                android.resizeAlgorithm = TextureResizeAlgorithm.Mitchell;
                importer.SetPlatformTextureSettings(android);
                dirty = true;
            }
            if (importer.streamingMipmaps)
            {
                importer.streamingMipmaps = false;   // undo the earlier streaming setup (see EnsureQualityLevel)
                dirty = true;
            }
            if (dirty) EditorUtility.SetDirty(importer);
            return dirty;
        }

        private static bool ConfigureAudio(AudioImporter importer, string path)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            float length = clip != null ? clip.length : 5f;
            AudioImporterSampleSettings settings = importer.GetOverrideSampleSettings("Android");
            AudioClipLoadType load = length > 12f ? AudioClipLoadType.Streaming
                : length < 2.5f ? AudioClipLoadType.DecompressOnLoad : AudioClipLoadType.CompressedInMemory;
            bool overridden = importer.ContainsSampleSettingsOverride("Android");
            if (overridden && settings.loadType == load && settings.compressionFormat == AudioCompressionFormat.Vorbis) return false;
            settings.loadType = load;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = .45f;   // Vorbis 0.45: transparent for SFX/voice on phone speakers and earbuds
            settings.sampleRateSetting = AudioSampleRateSetting.OptimizeSampleRate;
            settings.preloadAudioData = load != AudioClipLoadType.Streaming;
            importer.SetOverrideSampleSettings("Android", settings);
            EditorUtility.SetDirty(importer);
            return true;
        }

        // ---- 3. Build profile ------------------------------------------------------------------------------

        /// <summary>"Android Game": MainScene only, with the NSJ_MOBILE define (touch HUD, mobile graphics).</summary>
        [MenuItem(MenuRoot + "3 - Create Android Game Build Profile")]
        public static string CreateBuildProfile()
        {
            if (AssetDatabase.LoadAssetAtPath<BuildProfile>(GameProfile) == null && !AssetDatabase.CopyAsset(ArProfile, GameProfile))
                throw new Exception("Could not copy " + ArProfile);
            var profile = AssetDatabase.LoadAssetAtPath<BuildProfile>(GameProfile);
            profile.overrideGlobalScenes = true;
            profile.scenes = GameScenes();
            profile.scriptingDefines = new[] { GameDefine };
            var so = new SerializedObject(profile);
            SetBool(so, "m_HasScriptingDefines", true);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return "build profile ready: " + GameProfile;
        }

        // ---- 4. Occlusion culling --------------------------------------------------------------------------

        /// <summary>
        /// Bakes occlusion data for the building interior. Big opaque walls, floors and ceilings that nothing can
        /// move (the static-batching filter: no doors, elevator, scripts) are flagged as occluders only for the
        /// bake and put back afterwards, and the bake volume is a temporary Occlusion Area around the building, so
        /// MainScene only gains its occlusion-data reference. Every other renderer is culled against those walls
        /// at runtime (dynamic occlusion). Helps PC as well. Runs in the background; check the Console.
        /// </summary>
        [MenuItem(MenuRoot + "4 - Bake Occlusion Culling")]
        public static string BakeOcclusion()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != GameScene) return "open " + GameScene + " first";
            if (scene.isDirty) return "MainScene has unsaved changes: save or discard them first, then bake";
            if (EditorApplication.isPlaying) return "stop Play mode first";

            var occluders = new List<GameObject>();
            foreach (GameObject go in MobileStaticBatching.Collect(scene))
            {
                var renderer = go.GetComponent<Renderer>();
                Vector3 size = renderer.bounds.size;
                int bigSides = (size.x > 1.5f ? 1 : 0) + (size.y > 1.5f ? 1 : 0) + (size.z > 1.5f ? 1 : 0);
                if (bigSides < 2) continue;
                if (renderer.sharedMaterials.Any(m => m == null || m.renderQueue >= 2450)) continue;   // glass, cut-out
                occluders.Add(go);
            }
            var original = new Dictionary<GameObject, StaticEditorFlags>();
            foreach (GameObject go in occluders)
            {
                StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(go);
                original[go] = flags;
                // Occludee too: an occluder left dynamic is tested against itself (its bounds lie on its own
                // surface) and vanished, e.g. the floor when looking down. Static occludees are listed in the
                // occlusion data itself, so the flags can still be put back after the bake.
                GameObjectUtility.SetStaticEditorFlags(go, flags | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
            }

            Bounds building = IndoorBounds();
            var area = new GameObject("Temp Occlusion Area (mobile bake)");
            var occlusionArea = area.AddComponent<OcclusionArea>();
            area.transform.position = building.center;
            occlusionArea.center = Vector3.zero;
            occlusionArea.size = building.size + new Vector3(10f, 6f, 10f);

            StaticOcclusionCulling.smallestOccluder = 1.5f;
            StaticOcclusionCulling.smallestHole = .25f;
            StaticOcclusionCulling.backfaceThreshold = 100f;
            bool started = StaticOcclusionCulling.GenerateInBackground();
            Debug.Log($"[Mobile] Occlusion bake started: {occluders.Count} temporary occluders, volume {occlusionArea.size}.");

            double startedAt = EditorApplication.timeSinceStartup;
            void Finish()
            {
                // The background job may not report "running" on the very first update.
                if (StaticOcclusionCulling.isRunning || EditorApplication.timeSinceStartup < startedAt + 2.0) return;
                EditorApplication.update -= Finish;
                foreach (var pair in original)
                    if (pair.Key != null) GameObjectUtility.SetStaticEditorFlags(pair.Key, pair.Value);
                if (area != null) UnityEngine.Object.DestroyImmediate(area);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                SessionState.SetString("NSJ.Mobile.OcclusionResult", $"occlusion baked: {StaticOcclusionCulling.umbraDataSize / 1024} KB, {original.Count} occluders");
                Debug.Log("[Mobile] " + SessionState.GetString("NSJ.Mobile.OcclusionResult", ""));
            }
            SessionState.EraseString("NSJ.Mobile.OcclusionResult");
            if (!started)
            {
                Finish();
                return "occlusion bake could not start";
            }
            EditorApplication.update += Finish;
            return $"occlusion bake running in the background ({occluders.Count} occluders)";
        }

        private static Bounds IndoorBounds()
        {
            var controller = UnityEngine.Object.FindFirstObjectByType<NightShiftJanitor.Core.LightingModeController>(FindObjectsInactive.Include);
            if (controller != null)
            {
                SerializedProperty bounds = new SerializedObject(controller).FindProperty("indoorBounds");
                if (bounds != null) return bounds.boundsValue;
            }
            return new Bounds(new Vector3(-580f, 9f, -210f), new Vector3(120f, 30f, 112f));
        }

        // ---- Build -----------------------------------------------------------------------------------------

        /// <summary>
        /// Builds the game APK with the Android Game profile. Android player settings are set for the game only
        /// for the duration of the build (package, landscape, GLES 3, frame timing for the dynamic resolution,
        /// ARCore optional and not started at launch), then put back exactly as the AR app needs them. The ARCore
        /// loader stays in the build: MobileArMinigame starts ARCore only while the AR minigame is open.
        /// </summary>
        [MenuItem(MenuRoot + "Build Android Game APK")]
        public static string BuildApk()
        {
            var profile = AssetDatabase.LoadAssetAtPath<BuildProfile>(GameProfile);
            if (profile == null) CreateBuildProfile();
            profile = AssetDatabase.LoadAssetAtPath<BuildProfile>(GameProfile);
            NamedBuildTarget android = NamedBuildTarget.Android;

            string id = PlayerSettings.GetApplicationIdentifier(android);
            string product = PlayerSettings.productName;
            UIOrientation orientation = PlayerSettings.defaultInterfaceOrientation;
            bool portrait = PlayerSettings.allowedAutorotateToPortrait, portraitDown = PlayerSettings.allowedAutorotateToPortraitUpsideDown;
            bool landLeft = PlayerSettings.allowedAutorotateToLandscapeLeft, landRight = PlayerSettings.allowedAutorotateToLandscapeRight;
            bool autoApis = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android);
            GraphicsDeviceType[] apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            ScriptingImplementation backend = PlayerSettings.GetScriptingBackend(android);
            AndroidArchitecture architectures = PlayerSettings.Android.targetArchitectures;
            AndroidSdkVersions minSdk = PlayerSettings.Android.minSdkVersion;
            bool frameStats = PlayerSettings.enableFrameTimingStats;
            bool framePacing = PlayerSettings.Android.optimizedFramePacing;
            bool runInBackground = PlayerSettings.runInBackground;
            bool requireEs31 = PlayerSettings.openGLRequireES31;
            ManagedStrippingLevel stripping = PlayerSettings.GetManagedStrippingLevel(android);
            Il2CppCodeGeneration codeGeneration = PlayerSettings.GetIl2CppCodeGeneration(android);
            bool splash = PlayerSettings.SplashScreen.show;
            // XR/ARCore build steps drop their entries (XR settings, AR background shaders) when ARCore is off.
            UnityEngine.Object[] preloaded = PlayerSettings.GetPreloadedAssets();
            XRGeneralSettings xr = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Android);
            bool xrInit = xr != null && xr.InitManagerOnStart;
            bool arcore = xr != null && xr.Manager != null && xr.Manager.activeLoaders.Any(l => l != null && l.GetType().Name == "ARCoreLoader");
            const string ArCoreLoader = "UnityEngine.XR.ARCore.ARCoreLoader";
            var arCoreSettings = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(ArCoreSettingsPath);
            var requirement = arCoreSettings != null ? new SerializedObject(arCoreSettings).FindProperty("m_Requirement") : null;
            int arCoreRequirement = requirement != null ? requirement.intValue : 0;
            EditorBuildSettingsScene[] profileScenes = profile.scenes;
            bool profileOverride = profile.overrideGlobalScenes;

            try
            {
                profile.overrideGlobalScenes = true;
                profile.scenes = GameScenes();
                // ARCore optional (0 = required, 1 = optional): phones without ARCore still install and play the game
                SetArCoreRequirement(arCoreSettings, 1);
                PlayerSettings.SetApplicationIdentifier(android, GamePackage);
                PlayerSettings.productName = "Night Shift Janitor";
                PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
                PlayerSettings.allowedAutorotateToPortrait = PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
                PlayerSettings.allowedAutorotateToLandscapeLeft = PlayerSettings.allowedAutorotateToLandscapeRight = true;
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
                // OpenGL ES 3 first: on Mali (Immortalis-G925 / Mali-G720) the Vulkan driver corrupts a pass that reads the
                // camera colour and the depth texture together (Unity issue 23555) - the Darkness Fog drew dark specks
                // all over the picture. Vulkan stays listed so it can still be forced (adb ... -e unity -force-vulkan).
                // GLES 3 only: it fixed the Mali artefacts, and dropping Vulkan halves the shader data in the APK.
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
                // Size: Medium code stripping (the game's own assemblies are kept whole by Assets/_Project/link.xml),
                // size-optimised IL2CPP code, no splash screen. (Normals/tangents are already half precision through
                // the project's vertex compression; positions and UVs stay full float for the large campus meshes.)
                PlayerSettings.SetManagedStrippingLevel(android, ManagedStrippingLevel.Medium);
                PlayerSettings.SetIl2CppCodeGeneration(android, Il2CppCodeGeneration.OptimizeSize);
                PlayerSettings.SplashScreen.show = false;
                // ES 3.1+: with an ES 3.0 minimum URP drops to the low-end light budget (both target devices run ES 3.2).
                PlayerSettings.openGLRequireES31 = true;
                PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)Math.Max((int)minSdk, 26);
                PlayerSettings.enableFrameTimingStats = true;
                PlayerSettings.Android.optimizedFramePacing = true;
                PlayerSettings.runInBackground = false;
                if (xr != null)
                {
                    xr.InitManagerOnStart = false;
                    if (!arcore) XRPackageMetadataStore.AssignLoader(xr.Manager, ArCoreLoader, BuildTargetGroup.Android);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(ApkPath)!);
                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerWithProfileOptions
                {
                    buildProfile = profile,
                    locationPathName = ApkPath,
                    options = BuildOptions.CompressWithLz4HC,   // smaller data files, same load speed
                });
                BuildSummary summary = report.summary;
                return $"{summary.result}: {ApkPath} ({summary.totalSize / (1024f * 1024f):0.0} MB) in {summary.totalTime:mm\\:ss}, " +
                       $"{summary.totalErrors} errors, {summary.totalWarnings} warnings";
            }
            finally
            {
                PlayerSettings.SetApplicationIdentifier(android, id);
                PlayerSettings.productName = product;
                PlayerSettings.defaultInterfaceOrientation = orientation;
                PlayerSettings.allowedAutorotateToPortrait = portrait;
                PlayerSettings.allowedAutorotateToPortraitUpsideDown = portraitDown;
                PlayerSettings.allowedAutorotateToLandscapeLeft = landLeft;
                PlayerSettings.allowedAutorotateToLandscapeRight = landRight;
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, apis);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, autoApis);
                PlayerSettings.SetScriptingBackend(android, backend);
                PlayerSettings.Android.targetArchitectures = architectures;
                PlayerSettings.Android.minSdkVersion = minSdk;
                PlayerSettings.enableFrameTimingStats = frameStats;
                PlayerSettings.Android.optimizedFramePacing = framePacing;
                PlayerSettings.runInBackground = runInBackground;
                PlayerSettings.openGLRequireES31 = requireEs31;
                PlayerSettings.SetManagedStrippingLevel(android, stripping);
                PlayerSettings.SetIl2CppCodeGeneration(android, codeGeneration);
                PlayerSettings.SplashScreen.show = splash;
                PlayerSettings.SetPreloadedAssets(preloaded);
                if (xr != null)
                {
                    xr.InitManagerOnStart = xrInit;
                    if (!arcore) XRPackageMetadataStore.RemoveLoader(xr.Manager, ArCoreLoader, BuildTargetGroup.Android);
                    EditorUtility.SetDirty(xr);
                }
                SetArCoreRequirement(arCoreSettings, arCoreRequirement);
                profile.scenes = profileScenes;
                profile.overrideGlobalScenes = profileOverride;
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssets();
            }
        }

        // ---- Helpers ---------------------------------------------------------------------------------------

        private static EditorBuildSettingsScene[] GameScenes() => new[]
        {
            new EditorBuildSettingsScene(GameScene, true),
            new EditorBuildSettingsScene(ArScene, true),
        };

        private static void SetArCoreRequirement(UnityEngine.Object settings, int value)
        {
            if (settings == null) return;
            var so = new SerializedObject(settings);
            SerializedProperty property = so.FindProperty("m_Requirement");
            if (property == null || property.intValue == value) return;
            property.intValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(settings);
        }

        private static void SetInt(SerializedObject so, string name, int value)
        {
            SerializedProperty property = so.FindProperty(name);
            if (property != null) property.intValue = value;
        }

        private static void SetBool(SerializedObject so, string name, bool value)
        {
            SerializedProperty property = so.FindProperty(name);
            if (property != null) property.boolValue = value;
        }

        private static void SetFloat(SerializedObject so, string name, float value)
        {
            SerializedProperty property = so.FindProperty(name);
            if (property != null) property.floatValue = value;
        }
    }
}
