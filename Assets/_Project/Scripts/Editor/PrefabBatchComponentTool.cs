#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace UniversalEditorTools
{
    public class PrefabBatchComponentTool : EditorWindow
    {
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
        [SerializeField] private MonoScript customScriptToAdd;

        private Vector2 scrollPos;

        [MenuItem("Tools/Prefab Tools/Batch Component Modifier", priority = 30)]
        public static void ShowWindow()
        {
            PrefabBatchComponentTool window = GetWindow<PrefabBatchComponentTool>("Batch Component Tool");
            window.minSize = new Vector2(440, 640);
            window.Show();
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
            EditorGUILayout.LabelField("📁 1. Chọn Thư Mục Prefab", EditorStyles.boldLabel);
            sourceFolder = (DefaultAsset)EditorGUILayout.ObjectField("Thư mục nguồn", sourceFolder, typeof(DefaultAsset), false);
            includeSubfolders = EditorGUILayout.Toggle("Quét cả thư mục con", includeSubfolders);

            EditorGUILayout.Space(6);
            duplicateFirst = EditorGUILayout.Toggle(new GUIContent("Nhân bản sang folder mới?", "Tự tạo folder mới rồi mới sửa, giữ nguyên Prefab gốc"), duplicateFirst);
            if (duplicateFirst)
            {
                targetFolderNameSuffix = EditorGUILayout.TextField("Đuôi tên Folder mới", targetFolderNameSuffix);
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
            customScriptToAdd = (MonoScript)EditorGUILayout.ObjectField("Thêm Script tùy chọn:", customScriptToAdd, typeof(MonoScript), false);
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(16);

            GUI.enabled = sourceFolder != null;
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

            string[] guids = AssetDatabase.FindAssets("t:Prefab", new string[] { targetPath });
            if (guids.Length == 0)
            {
                EditorUtility.DisplayDialog("Thông báo", "Không tìm thấy Prefab nào!", "OK");
                return;
            }

            Type customRemoveType = customScriptToRemove != null ? customScriptToRemove.GetClass() : null;
            Type addScriptType = customScriptToAdd != null ? customScriptToAdd.GetClass() : null;

            int processedCount = 0;
            AssetDatabase.StartAssetEditing();

            try
            {
                for (int i = 0; i < guids.Length; i++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                    EditorUtility.DisplayProgressBar("Đang xử lý Prefab", $"({i + 1}/{guids.Length}): {Path.GetFileName(path)}", (float)i / guids.Length);

                    if (ProcessSinglePrefab(path, removeAllColliders, removeAllRigidbodies, customRemoveType, addTarget, quickColliderToAdd, meshColliderConvex, addScriptType, removeInChildren))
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

        private static bool ProcessSinglePrefab(string prefabPath, bool removeColliders, bool removeRBs, Type customRemoveType,
            AddTargetLocation targetLoc, ColliderTypeToAdd colToAdd, bool convex, Type scriptToAdd, bool inChildren)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            if (root == null) return false;

            bool modified = false;

            try
            {
                // 1. GỠ COMPONENT
                if (removeColliders)
                {
                    Collider[] cols = inChildren ? root.GetComponentsInChildren<Collider>(true) : root.GetComponents<Collider>();
                    foreach (var c in cols) { DestroyImmediate(c); modified = true; }
                }

                if (removeRBs)
                {
                    Rigidbody[] rbs = inChildren ? root.GetComponentsInChildren<Rigidbody>(true) : root.GetComponents<Rigidbody>();
                    foreach (var rb in rbs) { DestroyImmediate(rb); modified = true; }
                }

                if (customRemoveType != null)
                {
                    Component[] comps = inChildren ? root.GetComponentsInChildren(customRemoveType, true) : root.GetComponents(customRemoveType);
                    foreach (var comp in comps) { DestroyImmediate(comp); modified = true; }
                }

                // 2. TÌM ĐỐI TƯỢNG ĐÍCH ĐỂ THÊM COMPONENT
                GameObject[] targetObjects;
                if (targetLoc == AddTargetLocation.Root)
                {
                    targetObjects = new GameObject[] { root };
                }
                else if (targetLoc == AddTargetLocation.FirstMeshModelObject)
                {
                    // Tự động tìm Object con đầu tiên có MeshFilter hoặc Renderer
                    MeshFilter mf = root.GetComponentInChildren<MeshFilter>(true);
                    if (mf != null)
                    {
                        targetObjects = new GameObject[] { mf.gameObject };
                    }
                    else
                    {
                        Renderer rend = root.GetComponentInChildren<Renderer>(true);
                        targetObjects = rend != null ? new GameObject[] { rend.gameObject } : new GameObject[] { root };
                    }
                }
                else // AllMeshObjects
                {
                    MeshFilter[] mfs = root.GetComponentsInChildren<MeshFilter>(true);
                    if (mfs.Length > 0)
                    {
                        targetObjects = new GameObject[mfs.Length];
                        for (int k = 0; k < mfs.Length; k++) targetObjects[k] = mfs[k].gameObject;
                    }
                    else
                    {
                        targetObjects = new GameObject[] { root };
                    }
                }

                // 3. THÊM COLLIDER THÔNG MINH
                if (colToAdd != ColliderTypeToAdd.None)
                {
                    foreach (var targetObj in targetObjects)
                    {
                        if (colToAdd == ColliderTypeToAdd.MeshCollider)
                        {
                            MeshFilter mf = targetObj.GetComponent<MeshFilter>();
                            MeshCollider mc = targetObj.GetComponent<MeshCollider>();
                            if (mc == null) mc = targetObj.AddComponent<MeshCollider>();

                            // GÁN TỰ ĐỘNG SHARED MESH TỪ MESHFILTER
                            if (mf != null && mf.sharedMesh != null)
                            {
                                mc.sharedMesh = mf.sharedMesh;
                            }
                            mc.convex = convex;
                            modified = true;
                        }
                        else if (colToAdd == ColliderTypeToAdd.BoxCollider)
                        {
                            if (targetObj.GetComponent<BoxCollider>() == null)
                            {
                                targetObj.AddComponent<BoxCollider>();
                                modified = true;
                            }
                        }
                        else if (colToAdd == ColliderTypeToAdd.SphereCollider)
                        {
                            if (targetObj.GetComponent<SphereCollider>() == null)
                            {
                                targetObj.AddComponent<SphereCollider>();
                                modified = true;
                            }
                        }
                        else if (colToAdd == ColliderTypeToAdd.CapsuleCollider)
                        {
                            if (targetObj.GetComponent<CapsuleCollider>() == null)
                            {
                                targetObj.AddComponent<CapsuleCollider>();
                                modified = true;
                            }
                        }
                    }
                }

                // 4. THÊM SCRIPT TÙY CHỌN
                if (scriptToAdd != null)
                {
                    foreach (var targetObj in targetObjects)
                    {
                        if (targetObj.GetComponent(scriptToAdd) == null)
                        {
                            targetObj.AddComponent(scriptToAdd);
                            modified = true;
                        }
                    }
                }

                if (modified)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            return modified;
        }
    }
}
#endif
