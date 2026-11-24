#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace UniversalEditorTools
{
    public class PrefabBatchComponentTool : EditorWindow
    {
        public enum TargetSource
        {
            Folder,
            CurrentSelection
        }

        public enum AddTargetLocation
        {
            Root,                  // Gán vào Object cha cao nhất (cho các script Gameplay, Inventory...)
            FirstMeshModelObject,  // Tự động tìm Object con đầu tiên chứa Mesh/Renderer
            AllMeshObjects         // Gán vào tất cả các Object con có chứa Mesh/Renderer
        }

        public enum ColliderTypeToAdd
        {
            None,
            MeshCollider,
            BoxCollider,
            SphereCollider,
            CapsuleCollider
        }

        [Header("Target Selection")]
        [SerializeField] private TargetSource targetSource;
        [SerializeField] private DefaultAsset sourceFolder;
        [SerializeField] private bool includeSubfolders = true;

        [Header("Clone / Duplicate Option")]
        [SerializeField] private bool duplicateFirst = true;
        [SerializeField] private string targetFolderNameSuffix = "_Held";

        [Header("Remove Component Settings")]
        [SerializeField] private bool removeAllColliders = true;
        [SerializeField] private bool removeAllRigidbodies = true;
        [SerializeField] private MonoScript customScriptToRemove;
        [SerializeField] private bool removeInChildren = true;

        [Header("Smart Add Component Settings")]
        [SerializeField] private AddTargetLocation addTarget = AddTargetLocation.FirstMeshModelObject;
        [SerializeField] private ColliderTypeToAdd quickColliderToAdd = ColliderTypeToAdd.None;
        [SerializeField] private bool meshColliderConvex = false;
        [SerializeField] private int builtInComponentIndex;
        [SerializeField] private MonoScript customScriptToAdd;

        private Vector2 scrollPos;
        private Type[] builtInComponentTypes;
        private string[] builtInComponentNames;

        [MenuItem("Tools/Prefab Tools/Batch Component Modifier", priority = 30)]
        public static void ShowWindow()
        {
            PrefabBatchComponentTool window = GetWindow<PrefabBatchComponentTool>("Batch Component Tool");
            window.minSize = new Vector2(440, 640);
            window.Show();
        }

        private void OnEnable()
        {
            builtInComponentTypes = TypeCache.GetTypesDerivedFrom<Component>()
                .Where(type => type.IsPublic
                    && !type.IsAbstract
                    && !type.IsGenericType
                    && type != typeof(Transform)
                    && type != typeof(RectTransform)
                    && type.Assembly.GetName().Name.StartsWith("UnityEngine", StringComparison.Ordinal)
                    && !Attribute.IsDefined(type, typeof(ObsoleteAttribute)))
                .OrderBy(type => type.FullName)
                .Prepend(null)
                .ToArray();

            builtInComponentNames = builtInComponentTypes
                .Select(type => type == null ? "None" : type.FullName)
                .ToArray();

            builtInComponentIndex = Mathf.Clamp(builtInComponentIndex, 0, builtInComponentTypes.Length - 1);
        }

        private void OnGUI()
        {
            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("🛠️ Prefab Batch Component Tool (Smart Mesh)", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Công cụ gỡ/thêm Component hàng loạt thông minh.\n" +
                "Tự động tìm đúng Object con chứa Mesh để gán MeshCollider và tự lấy sharedMesh chuẩn xác.",
                MessageType.Info);

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("📁 1. Chọn Đối Tượng", EditorStyles.boldLabel);
            targetSource = (TargetSource)EditorGUILayout.EnumPopup("Nguồn xử lý", targetSource);

            if (targetSource == TargetSource.Folder)
            {
                sourceFolder = (DefaultAsset)EditorGUILayout.ObjectField("Thư mục nguồn", sourceFolder, typeof(DefaultAsset), false);
                includeSubfolders = EditorGUILayout.Toggle("Quét cả thư mục con", includeSubfolders);

                EditorGUILayout.Space(6);
                duplicateFirst = EditorGUILayout.Toggle(new GUIContent("Nhân bản sang folder mới?", "Tự tạo folder mới rồi mới sửa, giữ nguyên Prefab gốc"), duplicateFirst);
                if (duplicateFirst)
                {
                    targetFolderNameSuffix = EditorGUILayout.TextField("Đuôi tên Folder mới", targetFolderNameSuffix);
                }
            }
            else
            {
                EditorGUILayout.HelpBox(
                    $"Sẽ xử lý {Selection.gameObjects.Length} GameObject đang chọn trong Project hoặc Hierarchy.",
                    MessageType.Info);
            }

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("🗑️ 2. Loại Bỏ Component (Remove)", EditorStyles.boldLabel);
            removeInChildren = EditorGUILayout.Toggle("Gỡ cả trong Object con", removeInChildren);

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            removeAllColliders = EditorGUILayout.ToggleLeft(" 💥 Gỡ sạch toàn bộ Colliders", removeAllColliders);
            removeAllRigidbodies = EditorGUILayout.ToggleLeft(" 🪨 Gỡ sạch toàn bộ Rigidbody", removeAllRigidbodies);
            customScriptToRemove = (MonoScript)EditorGUILayout.ObjectField("Gỡ Script cụ thể:", customScriptToRemove, typeof(MonoScript), false);
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("➕ 3. Thêm Component Thông Minh (Smart Add)", EditorStyles.boldLabel);
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);

            addTarget = (AddTargetLocation)EditorGUILayout.EnumPopup("Vị trí gán vào:", addTarget);
            if (addTarget != AddTargetLocation.Root)
            {
                EditorGUILayout.HelpBox("🔍 Tool sẽ tự động dò tìm Object con nào chứa MeshFilter / Renderer để gán vào đó!", MessageType.None);
            }

            EditorGUILayout.Space(4);
            quickColliderToAdd = (ColliderTypeToAdd)EditorGUILayout.EnumPopup("Thêm nhanh Collider:", quickColliderToAdd);
            if (quickColliderToAdd == ColliderTypeToAdd.MeshCollider)
            {
                meshColliderConvex = EditorGUILayout.Toggle("  ↳ Convex (cho Rigidbody)", meshColliderConvex);
            }

            EditorGUILayout.Space(4);
            builtInComponentIndex = EditorGUILayout.Popup("Thêm Built-in Component:", builtInComponentIndex, builtInComponentNames);

            EditorGUILayout.Space(4);
            customScriptToAdd = (MonoScript)EditorGUILayout.ObjectField("Thêm Script tùy chọn:", customScriptToAdd, typeof(MonoScript), false);
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(16);

            GUI.enabled = targetSource == TargetSource.Folder
                ? sourceFolder != null
                : Selection.gameObjects.Length > 0;
            GUI.backgroundColor = new Color(0.35f, 0.85f, 1f);
            if (GUILayout.Button("🚀 Thực Hiện Chỉnh Sửa Hàng Loạt", GUILayout.Height(38)))
            {
                ExecuteBatchProcess();
            }

            GUI.enabled = true;
            GUI.backgroundColor = Color.white;

            EditorGUILayout.EndScrollView();
        }

        private void ExecuteBatchProcess()
        {
            Type customRemoveType = customScriptToRemove != null ? customScriptToRemove.GetClass() : null;
            Type addScriptType = customScriptToAdd != null ? customScriptToAdd.GetClass() : null;
            Type builtInType = builtInComponentTypes[builtInComponentIndex];

            if (targetSource == TargetSource.CurrentSelection)
            {
                ExecuteSelectionProcess(customRemoveType, addScriptType, builtInType);
                return;
            }

            string sourcePath = AssetDatabase.GetAssetPath(sourceFolder);
            if (!AssetDatabase.IsValidFolder(sourcePath))
            {
                EditorUtility.DisplayDialog("Lỗi", "Vui lòng chọn một thư mục hợp lệ!", "OK");
                return;
            }

            string targetPath = sourcePath;
            if (duplicateFirst)
            {
                targetPath = sourcePath + targetFolderNameSuffix;
                if (!AssetDatabase.IsValidFolder(targetPath))
                {
                    AssetDatabase.CopyAsset(sourcePath, targetPath);
                    AssetDatabase.Refresh();
                }
            }

            string[] guids = AssetDatabase.FindAssets("t:Prefab", new[] { targetPath });
            string[] prefabPaths = guids
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => includeSubfolders || Path.GetDirectoryName(path)?.Replace('\\', '/') == targetPath)
                .ToArray();
            if (prefabPaths.Length == 0)
            {
                EditorUtility.DisplayDialog("Thông báo", "Không tìm thấy Prefab nào!", "OK");
                return;
            }

            int processedCount = 0;
            AssetDatabase.StartAssetEditing();

            try
            {
                for (int i = 0; i < prefabPaths.Length; i++)
                {
                    string path = prefabPaths[i];
                    EditorUtility.DisplayProgressBar("Đang xử lý Prefab", $"({i + 1}/{prefabPaths.Length}): {Path.GetFileName(path)}", (float)i / prefabPaths.Length);

                    if (ProcessSinglePrefab(path, customRemoveType, addScriptType, builtInType))
                    {
                        processedCount++;
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.StopAssetEditing();
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
            }

            EditorUtility.DisplayDialog("Hoàn tất", $"Đã xử lý thành công {processedCount} Prefab tại:\n{targetPath}", "OK");
        }

        private void ExecuteSelectionProcess(Type customRemoveType, Type addScriptType, Type builtInType)
        {
            List<string> prefabPaths = new();
            List<GameObject> sceneObjects = new();

            foreach (GameObject selectedObject in Selection.gameObjects)
            {
                string path = AssetDatabase.GetAssetPath(selectedObject);
                if (!string.IsNullOrEmpty(path) && path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                {
                    prefabPaths.Add(path);
                }
                else if (selectedObject.scene.IsValid())
                {
                    sceneObjects.Add(selectedObject);
                }
            }

            prefabPaths = prefabPaths.Distinct().ToList();
            sceneObjects = sceneObjects.Distinct().ToList();

            if (prefabPaths.Count == 0 && sceneObjects.Count == 0)
            {
                EditorUtility.DisplayDialog("Thông báo", "Selection không chứa Prefab asset hoặc GameObject trong Hierarchy.", "OK");
                return;
            }

            int processedCount = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string prefabPath in prefabPaths)
                {
                    if (ProcessSinglePrefab(prefabPath, customRemoveType, addScriptType, builtInType))
                    {
                        processedCount++;
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            Undo.SetCurrentGroupName("Batch Modify Selected GameObjects");
            foreach (GameObject sceneObject in sceneObjects)
            {
                if (ProcessRoot(sceneObject, customRemoveType, addScriptType, builtInType, true))
                {
                    processedCount++;
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorUtility.DisplayDialog("Hoàn tất", $"Đã xử lý thành công {processedCount} đối tượng được chọn.", "OK");
        }

        private bool ProcessSinglePrefab(string prefabPath, Type customRemoveType, Type addScriptType, Type builtInType)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            if (root == null) return false;

            try
            {
                bool modified = ProcessRoot(root, customRemoveType, addScriptType, builtInType, false);
                if (modified)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                }

                return modified;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private bool ProcessRoot(GameObject root, Type customRemoveType, Type addScriptType, Type builtInType, bool useUndo)
        {
            bool modified = false;

            if (removeAllColliders)
            {
                Component[] colliders = removeInChildren
                    ? root.GetComponentsInChildren<Collider>(true)
                    : root.GetComponents<Collider>();
                modified |= RemoveComponents(colliders, useUndo);
            }

            if (removeAllRigidbodies)
            {
                Component[] rigidbodies = removeInChildren
                    ? root.GetComponentsInChildren<Rigidbody>(true)
                    : root.GetComponents<Rigidbody>();
                modified |= RemoveComponents(rigidbodies, useUndo);
            }

            if (customRemoveType != null)
            {
                Component[] components = removeInChildren
                    ? root.GetComponentsInChildren(customRemoveType, true)
                    : root.GetComponents(customRemoveType);
                modified |= RemoveComponents(components, useUndo);
            }

            GameObject[] targetObjects = GetTargetObjects(root);
            foreach (GameObject targetObject in targetObjects)
            {
                modified |= AddQuickCollider(targetObject, useUndo);
                modified |= AddComponentIfMissing(targetObject, builtInType, useUndo);
                modified |= AddComponentIfMissing(targetObject, addScriptType, useUndo);
            }

            if (modified && useUndo)
            {
                EditorUtility.SetDirty(root);
            }

            return modified;
        }

        private GameObject[] GetTargetObjects(GameObject root)
        {
            if (addTarget == AddTargetLocation.Root)
            {
                return new[] { root };
            }

            MeshFilter[] meshFilters = root.GetComponentsInChildren<MeshFilter>(true);
            if (addTarget == AddTargetLocation.AllMeshObjects && meshFilters.Length > 0)
            {
                return meshFilters.Select(meshFilter => meshFilter.gameObject).Distinct().ToArray();
            }

            if (meshFilters.Length > 0)
            {
                return new[] { meshFilters[0].gameObject };
            }

            Renderer renderer = root.GetComponentInChildren<Renderer>(true);
            return new[] { renderer != null ? renderer.gameObject : root };
        }

        private bool AddQuickCollider(GameObject targetObject, bool useUndo)
        {
            Type colliderType = quickColliderToAdd switch
            {
                ColliderTypeToAdd.MeshCollider => typeof(MeshCollider),
                ColliderTypeToAdd.BoxCollider => typeof(BoxCollider),
                ColliderTypeToAdd.SphereCollider => typeof(SphereCollider),
                ColliderTypeToAdd.CapsuleCollider => typeof(CapsuleCollider),
                _ => null
            };

            if (colliderType == null || targetObject.GetComponent(colliderType) != null)
            {
                return false;
            }

            Component component = AddComponent(targetObject, colliderType, useUndo);
            if (component is MeshCollider meshCollider)
            {
                MeshFilter meshFilter = targetObject.GetComponent<MeshFilter>();
                if (meshFilter != null)
                {
                    meshCollider.sharedMesh = meshFilter.sharedMesh;
                }
                meshCollider.convex = meshColliderConvex;
            }

            return component != null;
        }

        private static bool AddComponentIfMissing(GameObject targetObject, Type componentType, bool useUndo)
        {
            if (componentType == null || !typeof(Component).IsAssignableFrom(componentType) || targetObject.GetComponent(componentType) != null)
            {
                return false;
            }

            return AddComponent(targetObject, componentType, useUndo) != null;
        }

        private static Component AddComponent(GameObject targetObject, Type componentType, bool useUndo)
        {
            try
            {
                return useUndo
                    ? Undo.AddComponent(targetObject, componentType)
                    : targetObject.AddComponent(componentType);
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"Không thể thêm {componentType.FullName} vào {targetObject.name}: {exception.Message}", targetObject);
                return null;
            }
        }

        private static bool RemoveComponents(IEnumerable<Component> components, bool useUndo)
        {
            bool modified = false;
            foreach (Component component in components)
            {
                if (useUndo)
                {
                    Undo.DestroyObjectImmediate(component);
                }
                else
                {
                    DestroyImmediate(component);
                }
                modified = true;
            }

            return modified;
        }
    }
}
#endif
