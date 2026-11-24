#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace NightShift.EditorTools
{
    /// <summary>
    /// Generic and portable Unity Editor tool to center pivots of 3D models/prefabs
    /// and reset BoxColliders to (0,0,0) with exact bounding size.
    /// Can be imported into any Unity project by placing it in an Editor/ folder.
    /// </summary>
    public class PrefabPivotFixer : EditorWindow
    {
        public enum PivotAlignment
        {
            Center,       // (Center.x, Center.y, Center.z)
            BottomCenter, // (Center.x, Min.y, Center.z) - Ideal for props resting on surfaces
            TopCenter     // (Center.x, Max.y, Center.z)
        }

        [SerializeField] private DefaultAsset targetFolder;
        [SerializeField] private string customFolderPath = "Assets/_Project/Prefabs/Environment/TrashItems";
        [SerializeField] private PivotAlignment alignment = PivotAlignment.Center;
        [SerializeField] private bool adjustBoxColliders = true;
        [SerializeField] private bool adjustSphereColliders = true;
        [SerializeField] private bool adjustCapsuleColliders = true;
        [SerializeField] private bool resetRootTransform = true;
        [SerializeField] private bool includeSubfolders = true;

        private Vector2 scrollPosition;

        [MenuItem("Tools/NightShift/Fix All Trash Pivots", priority = 0)]
        public static void FixTrashPivotsDirect()
        {
            // Auto-detect TrashItems folder in the current project
            string[] searchPaths = new string[]
            {
                "Assets/_Project/Prefabs/Environment/TrashItems",
                "Assets/Prefabs/TrashItems",
                "Assets/Prefabs/Trash",
                "Assets/TrashItems"
            };

            string foundPath = null;
            foreach (var path in searchPaths)
            {
                if (AssetDatabase.IsValidFolder(path))
                {
                    foundPath = path;
                    break;
                }
            }

            if (string.IsNullOrEmpty(foundPath))
            {
                // Find any folder containing "TrashItems" or "Trash"
                string[] guids = AssetDatabase.FindAssets("TrashItems t:Folder");
                if (guids.Length > 0)
                {
                    foundPath = AssetDatabase.GUIDToAssetPath(guids[0]);
                }
            }

            if (string.IsNullOrEmpty(foundPath))
            {
                bool openWindow = EditorUtility.DisplayDialog(
                    "Trash Folder Not Found",
                    "Could not automatically locate the TrashItems folder.\nWould you like to open the Prefab Pivot Fixer window to choose a custom folder?",
                    "Open Window", "Cancel");

                if (openWindow)
                {
                    ShowWindow();
                }
                return;
            }

            int count = ProcessFolder(foundPath, PivotAlignment.Center, true, true, true, true, true);
            EditorUtility.DisplayDialog(
                "Pivot Fix Complete",
                $"Successfully fixed pivots and colliders for {count} prefab(s) in:\n{foundPath}",
                "OK");
        }

        [MenuItem("Tools/3D Tools/Prefab Pivot & Collider Fixer", priority = 10)]
        [MenuItem("Window/3D Tools/Prefab Pivot Fixer", priority = 100)]
        public static void ShowWindow()
        {
            PrefabPivotFixer window = GetWindow<PrefabPivotFixer>("Prefab Pivot Fixer");
            window.minSize = new Vector2(420, 480);
            window.Show();
        }

        [MenuItem("Assets/Tools/Fix Prefab Pivots in this Folder", false, 20)]
        private static void FixFolderContextMenu()
        {
            Object selectedObj = Selection.activeObject;
            if (selectedObj == null) return;

            string folderPath = AssetDatabase.GetAssetPath(selectedObj);
            if (!AssetDatabase.IsValidFolder(folderPath)) return;

            int count = ProcessFolder(folderPath, PivotAlignment.Center, true, true, true, true, true);
            EditorUtility.DisplayDialog(
                "Pivot Fix Complete",
                $"Successfully fixed pivots and colliders for {count} prefab(s) in:\n{folderPath}",
                "OK");
        }

        [MenuItem("Assets/Tools/Fix Prefab Pivots in this Folder", true)]
        private static bool ValidateFixFolderContextMenu()
        {
            Object selectedObj = Selection.activeObject;
            if (selectedObj == null) return false;
            return AssetDatabase.IsValidFolder(AssetDatabase.GetAssetPath(selectedObj));
        }

        [MenuItem("Assets/Tools/Fix Selected Prefab Pivots", false, 21)]
        private static void FixSelectedPrefabsContextMenu()
        {
            List<string> prefabPaths = new List<string>();
            foreach (var obj in Selection.objects)
            {
                string path = AssetDatabase.GetAssetPath(obj);
                if (path.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase))
                {
                    prefabPaths.Add(path);
                }
            }

            if (prefabPaths.Count == 0)
            {
                EditorUtility.DisplayDialog("No Prefabs Selected", "Please select one or more .prefab assets in the Project window.", "OK");
                return;
            }

            int count = ProcessPrefabPaths(prefabPaths, PivotAlignment.Center, true, true, true, true);
            EditorUtility.DisplayDialog(
                "Pivot Fix Complete",
                $"Successfully fixed {count} selected prefab(s)!",
                "OK");
        }

        [MenuItem("Assets/Tools/Fix Selected Prefab Pivots", true)]
        private static bool ValidateFixSelectedPrefabsContextMenu()
        {
            foreach (var obj in Selection.objects)
            {
                string path = AssetDatabase.GetAssetPath(obj);
                if (path.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private void OnGUI()
        {
            scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);

            EditorGUILayout.Space(10);
            GUIStyle headerStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 14,
                alignment = TextAnchor.MiddleLeft
            };
            EditorGUILayout.LabelField("🎯 Universal Prefab Pivot & Collider Fixer", headerStyle);
            EditorGUILayout.LabelField("Automatically center 3D mesh pivots and colliders across any project.", EditorStyles.miniLabel);

            EditorGUILayout.Space(8);
            EditorGUILayout.HelpBox(
                "This tool solves offset pivots from multi-object 3D model exports (Blender/FBX).\n" +
                "It shifts the visual mesh so the Prefab's root is at the true geometric center and aligns colliders to (0,0,0).",
                MessageType.Info);

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("📁 Target Folder", EditorStyles.boldLabel);

            EditorGUI.BeginChangeCheck();
            targetFolder = (DefaultAsset)EditorGUILayout.ObjectField("Folder Asset", targetFolder, typeof(DefaultAsset), false);
            if (EditorGUI.EndChangeCheck() && targetFolder != null)
            {
                customFolderPath = AssetDatabase.GetAssetPath(targetFolder);
            }

            customFolderPath = EditorGUILayout.TextField("Folder Path", customFolderPath);
            includeSubfolders = EditorGUILayout.Toggle("Include Subfolders", includeSubfolders);

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("⚙️ Adjustment Settings", EditorStyles.boldLabel);

            alignment = (PivotAlignment)EditorGUILayout.EnumPopup("Pivot Alignment", alignment);
            adjustBoxColliders = EditorGUILayout.Toggle("Fit BoxColliders", adjustBoxColliders);
            adjustSphereColliders = EditorGUILayout.Toggle("Fit SphereColliders", adjustSphereColliders);
            adjustCapsuleColliders = EditorGUILayout.Toggle("Fit CapsuleColliders", adjustCapsuleColliders);
            resetRootTransform = EditorGUILayout.Toggle("Reset Root Transform (0,0,0)", resetRootTransform);

            EditorGUILayout.Space(16);

            // Action Button 1: Process Folder
            GUI.backgroundColor = new Color(0.35f, 0.75f, 1.0f);
            if (GUILayout.Button("🚀 Fix All Prefabs in Folder", GUILayout.Height(38)))
            {
                string folder = !string.IsNullOrEmpty(customFolderPath) ? customFolderPath : 
                    (targetFolder != null ? AssetDatabase.GetAssetPath(targetFolder) : "");

                if (string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder))
                {
                    EditorUtility.DisplayDialog("Invalid Folder", $"The folder path '{folder}' is not a valid project folder.", "OK");
                }
                else
                {
                    int count = ProcessFolder(folder, alignment, adjustBoxColliders, adjustSphereColliders, adjustCapsuleColliders, resetRootTransform, includeSubfolders);
                    EditorUtility.DisplayDialog("Success", $"Finished processing {count} prefab(s) in:\n{folder}", "OK");
                }
            }

            EditorGUILayout.Space(6);

            // Action Button 2: Process Selected
            GUI.backgroundColor = new Color(0.4f, 0.9f, 0.45f);
            if (GUILayout.Button("✨ Fix Selected Prefabs in Project Window", GUILayout.Height(30)))
            {
                FixSelectedPrefabsContextMenu();
            }

            GUI.backgroundColor = Color.white;
            EditorGUILayout.EndScrollView();
        }

        /// <summary>
        /// Scans a folder for .prefab assets and processes each one.
        /// </summary>
        public static int ProcessFolder(string folderPath, PivotAlignment align, bool box, bool sphere, bool capsule, bool resetRoot, bool recursive)
        {
            if (!AssetDatabase.IsValidFolder(folderPath))
            {
                Debug.LogError($"[PrefabPivotFixer] Folder does not exist: {folderPath}");
                return 0;
            }

            SearchOption searchOpt = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            string sysFolderPath = Application.dataPath + folderPath.Substring("Assets".Length);
            
            if (!Directory.Exists(sysFolderPath))
            {
                Debug.LogError($"[PrefabPivotFixer] Physical folder not found: {sysFolderPath}");
                return 0;
            }

            string[] fileEntries = Directory.GetFiles(sysFolderPath, "*.prefab", searchOpt);
            List<string> relativePaths = new List<string>();

            foreach (var file in fileEntries)
            {
                string rel = "Assets" + file.Substring(Application.dataPath.Length).Replace('\\', '/');
                relativePaths.Add(rel);
            }

            return ProcessPrefabPaths(relativePaths, align, box, sphere, capsule, resetRoot);
        }

        /// <summary>
        /// Processes an explicit list of prefab asset paths.
        /// </summary>
        public static int ProcessPrefabPaths(List<string> prefabPaths, PivotAlignment align, bool box, bool sphere, bool capsule, bool resetRoot)
        {
            if (prefabPaths == null || prefabPaths.Count == 0) return 0;

            int processedCount = 0;
            int total = prefabPaths.Count;

            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < total; i++)
                {
                    string path = prefabPaths[i];
                    EditorUtility.DisplayProgressBar("Centering Prefab Pivots", $"Processing ({i + 1}/{total}): {Path.GetFileName(path)}", (float)i / total);

                    bool modified = ProcessSinglePrefab(path, align, box, sphere, capsule, resetRoot);
                    if (modified)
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

            Debug.Log($"<color=#4CAF50><b>[PrefabPivotFixer]</b></color> Successfully processed <b>{processedCount}</b> / {total} prefabs.");
            return processedCount;
        }

        /// <summary>
        /// Core logic to recenter pivot and fit colliders on a single prefab asset.
        /// </summary>
        private static bool ProcessSinglePrefab(string prefabPath, PivotAlignment align, bool box, bool sphere, bool capsule, bool resetRoot)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            if (root == null) return false;

            bool wasModified = false;

            try
            {
                // 1. Check if MeshFilter/MeshRenderer is directly on the root object
                MeshFilter rootMf = root.GetComponent<MeshFilter>();
                MeshRenderer rootMr = root.GetComponent<MeshRenderer>();

                if (rootMf != null && rootMf.sharedMesh != null)
                {
                    // Restructure: Create "Visual" child and transfer the mesh filter & renderer
                    Mesh mesh = rootMf.sharedMesh;
                    Vector3 centerOffset = CalculateOffsetFromBounds(mesh.bounds, align);

                    GameObject visualChild = new GameObject("Visual");
                    visualChild.transform.SetParent(root.transform, false);
                    visualChild.transform.localPosition = -centerOffset;
                    visualChild.transform.localRotation = Quaternion.identity;
                    visualChild.transform.localScale = Vector3.one;

                    MeshFilter newMf = visualChild.AddComponent<MeshFilter>();
                    newMf.sharedMesh = mesh;

                    if (rootMr != null)
                    {
                        MeshRenderer newMr = visualChild.AddComponent<MeshRenderer>();
                        EditorUtility.CopySerialized(rootMr, newMr);
                        Object.DestroyImmediate(rootMr);
                    }

                    Object.DestroyImmediate(rootMf);
                    wasModified = true;

                    // Update colliders
                    UpdateColliders(root, mesh.bounds, Vector3.zero, box, sphere, capsule);
                }
                else
                {
                    // 2. Mesh is already in child object(s) or hierarchy
                    // Temporarily normalize root to measure local bounds cleanly
                    Vector3 origPos = root.transform.localPosition;
                    Quaternion origRot = root.transform.localRotation;
                    Vector3 origScale = root.transform.localScale;

                    root.transform.localPosition = Vector3.zero;
                    root.transform.localRotation = Quaternion.identity;
                    root.transform.localScale = Vector3.one;

                    Renderer[] allRenderers = root.GetComponentsInChildren<Renderer>(true);
                    if (allRenderers.Length > 0)
                    {
                        Bounds combinedBounds = new Bounds();
                        bool hasBounds = false;

                        foreach (var rend in allRenderers)
                        {
                            if (!hasBounds)
                            {
                                combinedBounds = rend.bounds;
                                hasBounds = true;
                            }
                            else
                            {
                                combinedBounds.Encapsulate(rend.bounds);
                            }
                        }

                        Vector3 shiftOffset = CalculateOffsetFromBounds(combinedBounds, align);

                        // Only shift if offset is not already zero
                        if (shiftOffset.sqrMagnitude > 1e-6f)
                        {
                            for (int c = 0; c < root.transform.childCount; c++)
                            {
                                Transform child = root.transform.GetChild(c);
                                child.localPosition -= shiftOffset;
                            }
                            wasModified = true;
                        }

                        // Update colliders
                        Bounds centeredBounds = new Bounds(combinedBounds.center - shiftOffset, combinedBounds.size);
                        UpdateColliders(root, centeredBounds, Vector3.zero, box, sphere, capsule);
                        wasModified = true;
                    }

                    if (!resetRoot)
                    {
                        root.transform.localPosition = origPos;
                        root.transform.localRotation = origRot;
                        root.transform.localScale = origScale;
                    }
                }

                if (resetRoot)
                {
                    root.transform.localPosition = Vector3.zero;
                    root.transform.localRotation = Quaternion.identity;
                    root.transform.localScale = Vector3.one;
                    wasModified = true;
                }

                if (wasModified)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[PrefabPivotFixer] Error processing prefab at '{prefabPath}': {ex.Message}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            return wasModified;
        }

        private static Vector3 CalculateOffsetFromBounds(Bounds bounds, PivotAlignment align)
        {
            switch (align)
            {
                case PivotAlignment.BottomCenter:
                    return new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                case PivotAlignment.TopCenter:
                    return new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
                case PivotAlignment.Center:
                default:
                    return bounds.center;
            }
        }

        private static void UpdateColliders(GameObject root, Bounds bounds, Vector3 targetCenter, bool box, bool sphere, bool capsule)
        {
            if (box)
            {
                BoxCollider boxCol = root.GetComponent<BoxCollider>();
                if (boxCol != null)
                {
                    boxCol.center = targetCenter;
                    boxCol.size = bounds.size;
                }
            }

            if (sphere)
            {
                SphereCollider sphereCol = root.GetComponent<SphereCollider>();
                if (sphereCol != null)
                {
                    sphereCol.center = targetCenter;
                    sphereCol.radius = Mathf.Max(bounds.extents.x, bounds.extents.y, bounds.extents.z);
                }
            }

            if (capsule)
            {
                CapsuleCollider capCol = root.GetComponent<CapsuleCollider>();
                if (capCol != null)
                {
                    capCol.center = targetCenter;
                    capCol.height = bounds.size.y;
                    capCol.radius = Mathf.Max(bounds.extents.x, bounds.extents.z);
                }
            }
        }
    }
}
#endif
