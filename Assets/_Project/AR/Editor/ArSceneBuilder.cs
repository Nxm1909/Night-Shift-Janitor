using System;
using System.Linq;
using System.Text;
using NightShiftJanitor.AR.Gestures;
using Unity.InferenceEngine;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Management;

namespace NightShiftJanitor.AR.EditorTools
{
    /// <summary>
    /// Night Shift > AR > Build AR Scene + Android Settings.
    /// Creates Assets/_Project/AR/Scenes/ARMinigame.unity (AR Session, XR Origin, managers, minigame),
    /// enables ARCore for Android only, adds the AR background feature to the Mobile URP renderer and sets
    /// the Android player settings ARCore needs. The PC (Standalone) settings are not touched.
    /// </summary>
    public static class ArSceneBuilder
    {
        public const string ScenePath = "Assets/_Project/AR/Scenes/ARMinigame.unity";
        const string Models = "Assets/_Project/AR/Models/";
        const string PlanePrefabPath = "Assets/_Project/AR/Scenes/AR Plane.prefab";
        const string PrimitiveMaterialPath = "Assets/_Project/AR/Materials/ArPrimitive.mat";
        const string ZoneMaterialPath = "Assets/_Project/AR/Materials/ArZone.mat";
        const string MobileRenderer = "Assets/Settings/Mobile_Renderer.asset";
        const string SmillyModel = "Assets/_Project/Models/Entity/smily-horror-monster/source/shia lebeuofsf.fbx";
        public const string AndroidIdentifier = "com.nightshiftjanitor.ar";

        [MenuItem("Night Shift/AR/Build AR Scene + Android Settings")]
        public static void BuildMenu() => Debug.Log(Build());

        public static string Build()
        {
            var log = new StringBuilder();
            log.AppendLine(BuildScene());
            log.AppendLine(ConfigureXr());
            log.AppendLine(ConfigureRenderer());
            log.AppendLine(ConfigurePlayer());
            AssetDatabase.SaveAssets();
            return log.ToString();
        }

        static string BuildScene()
        {
            var previous = SceneManager.GetActiveScene();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            Selection.activeObject = null;
            try
            {
                EditorApplication.ExecuteMenuItem("GameObject/XR/AR Session");
                Selection.activeObject = null;
                EditorApplication.ExecuteMenuItem("GameObject/XR/XR Origin (Mobile AR)");
                Selection.activeObject = null;
                var origin = scene.GetRootGameObjects().Select(g => g.GetComponentInChildren<XROrigin>()).First(o => o != null);
                var camera = origin.Camera;
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = 50f;

                var planeManager = origin.gameObject.GetComponent<ARPlaneManager>() ?? origin.gameObject.AddComponent<ARPlaneManager>();
                planeManager.requestedDetectionMode = PlaneDetectionMode.Horizontal;
                planeManager.planePrefab = PlanePrefab();
                if (origin.gameObject.GetComponent<ARRaycastManager>() == null) origin.gameObject.AddComponent<ARRaycastManager>();
                if (!origin.gameObject.TryGetComponent<ARAnchorManager>(out var anchorManager))
                    anchorManager = origin.gameObject.AddComponent<ARAnchorManager>();

                var light = new GameObject("Directional Light").AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.1f;
                light.transform.rotation = Quaternion.Euler(55f, 35f, 0f);
                SceneManager.MoveGameObjectToScene(light.gameObject, scene);

                var events = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                SceneManager.MoveGameObjectToScene(events, scene);

                var uiObject = new GameObject("AR UI", typeof(RectTransform));
                SceneManager.MoveGameObjectToScene(uiObject, scene);
                var ui = uiObject.AddComponent<ArMinigameUI>();

                var game = new GameObject("AR Minigame");
                SceneManager.MoveGameObjectToScene(game, scene);
                var cameraManager = camera.GetComponent<ARCameraManager>();
                var scanner = game.AddComponent<QrScanner>();
                Set(scanner, "cameraManager", cameraManager);
                var hands = game.AddComponent<HandGestureTracker>();
                Set(hands, "cameraManager", cameraManager);
                Set(hands, "handDetector", Load<ModelAsset>(Models + "hand_detector.onnx"));
                Set(hands, "handLandmarker", Load<ModelAsset>(Models + "hand_landmarks_detector.onnx"));
                Set(hands, "handAnchors", Load<TextAsset>(Models + "hand_anchors.csv"));
                Set(hands, "gestureClassifier", Load<ModelAsset>(Models + "gesture_mlp.onnx"));
                hands.enabled = false;
                var controller = game.AddComponent<ArMinigameController>();
                Set(controller, "catalog", Load<ArAreaCatalog>(ArAreaBaker.CatalogPath));
                Set(controller, "raycastManager", origin.GetComponent<ARRaycastManager>());
                Set(controller, "planeManager", planeManager);
                Set(controller, "anchorManager", anchorManager);
                Set(controller, "primitiveMaterial", Load<Material>(PrimitiveMaterialPath));
                Set(controller, "zoneMaterial", Load<Material>(ZoneMaterialPath));
                // the game's own janitor and monsters
                Set(controller, "janitorModel", Load<GameObject>("Assets/_Project/Prefabs/Characters/CHR_MainChar.prefab"));
                Set(controller, "smilly.model", Load<GameObject>(SmillyModel));
                Set(controller, "smilly.loop", AssetDatabase.LoadAllAssetsAtPath(SmillyModel).OfType<AnimationClip>()
                    .FirstOrDefault(c => c.name == "Armature|ArmatureAction"));
                Set(controller, "snatcher.model", Load<GameObject>("Assets/_Project/Models/Snatcher/Snatcher_WeepingAngel.fbx"));
                Set(controller, "snatcher.loop", Load<AnimationClip>("Assets/_Project/Models/Snatcher/WA_Hunt_Loop.anim"));
                Set(controller, "marce.model", Load<GameObject>("Assets/_Project/Prefabs/Characters/young-marce-rage.prefab"));
                Set(controller, "cameraManager", cameraManager);
                Set(controller, "arCamera", camera);
                Set(controller, "scanner", scanner);
                Set(controller, "hands", hands);
                Set(controller, "ui", ui);

                EditorSceneManager.SaveScene(scene, ScenePath);
                return $"scene saved: {ScenePath}";
            }
            finally
            {
                if (previous.IsValid()) SceneManager.SetActiveScene(previous);
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        static GameObject PlanePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PlanePrefabPath);
            if (existing != null) return existing;
            EditorApplication.ExecuteMenuItem("GameObject/XR/AR Default Plane");
            var plane = Selection.activeGameObject;
            var prefab = PrefabUtility.SaveAsPrefabAsset(plane, PlanePrefabPath);
            UnityEngine.Object.DestroyImmediate(plane);
            Selection.activeObject = null;
            return prefab;
        }

        static string ConfigureXr()
        {
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget) || perTarget == null)
            {
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
            }
            if (!perTarget.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android))
                perTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
            var android = perTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
            android.InitManagerOnStart = true;
            bool assigned = XRPackageMetadataStore.AssignLoader(android.Manager, "UnityEngine.XR.ARCore.ARCoreLoader", BuildTargetGroup.Android);
            EditorUtility.SetDirty(perTarget);
            var standalone = perTarget.SettingsForBuildTarget(BuildTargetGroup.Standalone);
            string pc = standalone?.Manager == null || standalone.Manager.activeLoaders.Count == 0 ? "none (PC unaffected)"
                : string.Join(",", standalone.Manager.activeLoaders.Select(l => l.name));
            return $"XR: ARCore loader for Android assigned={assigned}; Standalone loaders: {pc}";
        }

        static string ConfigureRenderer()
        {
            var data = AssetDatabase.LoadAssetAtPath<ScriptableRendererData>(MobileRenderer);
            if (data == null) return "renderer: " + MobileRenderer + " not found";
            if (data.rendererFeatures.Any(f => f is ARBackgroundRendererFeature)) return "renderer: AR background feature already on Mobile_Renderer";
            var feature = ScriptableObject.CreateInstance<ARBackgroundRendererFeature>();
            feature.name = "ARBackgroundRendererFeature";
            AssetDatabase.AddObjectToAsset(feature, data);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);
            var so = new SerializedObject(data);
            var features = so.FindProperty("m_RendererFeatures");
            var map = so.FindProperty("m_RendererFeatureMap");
            features.arraySize++;
            features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
            map.arraySize++;
            map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(data);
            return "renderer: AR background feature added to Mobile_Renderer (Android quality level)";
        }

        static string ConfigurePlayer()
        {
            var android = NamedBuildTarget.Android;
            PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            if (PlayerSettings.Android.minSdkVersion < AndroidSdkVersions.AndroidApiLevel24)
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel24;
            PlayerSettings.Android.forceInternetPermission = true;   // MQTT sync with the PC (raw sockets)
            // M2Mqtt (shared with the Adafruit bridge) only compiles with SSL defined, as on Standalone.
            string defines = PlayerSettings.GetScriptingDefineSymbols(android);
            if (!(";" + defines + ";").Contains(";SSL;"))
                PlayerSettings.SetScriptingDefineSymbols(android, string.IsNullOrEmpty(defines) ? "SSL" : defines + ";SSL");
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
            PlayerSettings.SetApplicationIdentifier(android, AndroidIdentifier);
            // Only phones/tablets read this; the hand tracker assumes the camera image matches the screen.
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            return $"player (Android): IL2CPP, ARM64, minSdk {PlayerSettings.Android.minSdkVersion}, OpenGLES3, internet, id {AndroidIdentifier}, landscape";
        }

        static T Load<T>(string path) where T : UnityEngine.Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset == null) throw new InvalidOperationException("Missing " + path);
            return asset;
        }

        static void Set(UnityEngine.Object target, string field, UnityEngine.Object value)
        {
            var so = new SerializedObject(target);
            var property = so.FindProperty(field) ?? throw new InvalidOperationException($"{target.GetType().Name}.{field} not found");
            property.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
