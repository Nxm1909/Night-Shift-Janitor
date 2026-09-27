#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

namespace UniversalEditorTools
{
    public class ModelToIconGenerator : EditorWindow
    {
        [Header("Target")]
        [SerializeField] private GameObject singlePrefab;
        [SerializeField] private DefaultAsset targetFolder;

        [Header("Icon Settings")]
        [SerializeField] private int iconResolution = 256;
        [SerializeField] private Vector3 cameraEulerAngles = new Vector3(30f, -45f, 0f);
        [SerializeField] private Vector2 modelOffset = Vector2.zero; // Căn chỉnh dịch tâm X, Y
        [SerializeField] [Range(0.5f, 2.5f)] private float padding = 1.15f;
        [SerializeField] [Range(10f, 90f)] private float fieldOfView = 30f;

        [Header("Lighting")]
        [SerializeField] private Vector3 lightEulerAngles = new Vector3(45f, -30f, 0f);
        [SerializeField] [Range(0.2f, 3f)] private float lightIntensity = 1.3f;

        [Header("Output")]
        [SerializeField] private string outputFolder = "Assets/_Project/Textures/Icons";

        private RenderTexture previewRT;
        private Vector2 scrollPos;
        private bool previewNeedsUpdate = true;
        private GameObject lastPreviewedPrefab;

        [MenuItem("Tools/3D Tools/3D Model To Icon Generator", priority = 20)]
        public static void ShowWindow()
        {
            ModelToIconGenerator window = GetWindow<ModelToIconGenerator>("Model To Icon");
            window.minSize = new Vector2(420, 620);
            window.Show();
        }

        private void OnEnable()
        {
            previewNeedsUpdate = true;
        }

        private void OnDisable()
        {
            CleanupPreviewTexture();
        }

        private void CleanupPreviewTexture()
        {
            if (previewRT != null)
            {
                previewRT.Release();
                DestroyImmediate(previewRT);
                previewRT = null;
            }
        }

        private void OnGUI()
        {
            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("📸 3D Model To Icon Generator (Live Preview)", EditorStyles.boldLabel);

            // ==========================================
            // KHUNG LIVE PREVIEW (WYSIWYG)
            // ==========================================
            DrawLivePreviewBox();

            EditorGUILayout.Space(10);
            EditorGUI.BeginChangeCheck();

            // ==========================================
            // 1. CHỌN MODEL / FOLDER
            // ==========================================
            EditorGUILayout.LabelField("📁 1. Chọn Đối Tượng Chụp", EditorStyles.boldLabel);
            singlePrefab = (GameObject)EditorGUILayout.ObjectField("Prefab Mục Tiêu", singlePrefab, typeof(GameObject), false);
            targetFolder = (DefaultAsset)EditorGUILayout.ObjectField("Thư Mục Chụp Hàng Loạt", targetFolder, typeof(DefaultAsset), false);

            EditorGUILayout.Space(8);

            // ==========================================
            // 2. TÙY CHỈNH CAMERA & GÓC CHỤP (CẬP NHẬT PREVIEW NGAY)
            // ==========================================
            EditorGUILayout.LabelField("⚙️ 2. Tùy Chỉnh Góc Nhìn & Thông Số", EditorStyles.boldLabel);

            // Các nút preset góc chụp nhanh
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel("Góc chụp mẫu");
            if (GUILayout.Button("Isometric (30, -45)", EditorStyles.miniButtonLeft))
            {
                cameraEulerAngles = new Vector3(30f, -45f, 0f);
            }
            if (GUILayout.Button("Trực diện (0, 0)", EditorStyles.miniButtonMid))
            {
                cameraEulerAngles = new Vector3(0f, 0f, 0f);
            }
            if (GUILayout.Button("Từ trên (60, -45)", EditorStyles.miniButtonRight))
            {
                cameraEulerAngles = new Vector3(60f, -45f, 0f);
            }
            EditorGUILayout.EndHorizontal();

            cameraEulerAngles = EditorGUILayout.Vector3Field("Góc xoay Camera", cameraEulerAngles);
            padding = EditorGUILayout.Slider("Khoảng cách / Lề (Padding)", padding, 0.5f, 2.5f);
            modelOffset = EditorGUILayout.Vector2Field("Dịch chuyển tâm (Offset X/Y)", modelOffset);
            fieldOfView = EditorGUILayout.Slider("Field Of View (FOV)", fieldOfView, 10f, 90f);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("💡 Ánh Sáng (Lighting)", EditorStyles.miniBoldLabel);
            lightEulerAngles = EditorGUILayout.Vector3Field("Góc xoay Đèn", lightEulerAngles);
            lightIntensity = EditorGUILayout.Slider("Cường độ sáng", lightIntensity, 0.2f, 3f);

            EditorGUILayout.Space(6);
            iconResolution = EditorGUILayout.IntPopup("Độ phân giải xuất file", iconResolution, 
                new string[] { "128 x 128", "256 x 256", "512 x 512" }, 
                new int[] { 128, 256, 512 });

            outputFolder = EditorGUILayout.TextField("Thư mục lưu ảnh", outputFolder);

            // Nếu bất kỳ slider hay thông số nào thay đổi -> Đánh dấu cập nhật Preview ngay
            if (EditorGUI.EndChangeCheck())
            {
                previewNeedsUpdate = true;
            }

            EditorGUILayout.Space(14);

            // ==========================================
            // 3. NÚT CHỤP XUẤT ẢNH
            // ==========================================
            GameObject activePrefab = GetActivePrefabForPreview();

            GUI.enabled = activePrefab != null;
            GUI.backgroundColor = new Color(0.35f, 0.85f, 1f);
            if (GUILayout.Button("📸 Chụp & Lưu Icon Này", GUILayout.Height(36)))
            {
                EnsureDirectory(outputFolder);
                CapturePrefab(activePrefab, outputFolder, iconResolution, cameraEulerAngles, padding, modelOffset, fieldOfView, lightEulerAngles, lightIntensity);
                AssetDatabase.Refresh();
                EditorUtility.DisplayDialog("Hoàn tất", $"Đã lưu icon: Icon_{activePrefab.name}.png vào:\n{outputFolder}", "OK");
            }

            EditorGUILayout.Space(6);

            GUI.enabled = targetFolder != null;
            GUI.backgroundColor = new Color(0.4f, 0.95f, 0.45f);
            if (GUILayout.Button("🚀 Quét & Chụp Hàng Loạt (Áp dụng góc nhìn trên)", GUILayout.Height(36)))
            {
                BatchCaptureFolder();
            }

            GUI.enabled = true;
            GUI.backgroundColor = Color.white;

            EditorGUILayout.EndScrollView();

            // Nếu cần cập nhật preview, vẽ lại ngay
            if (previewNeedsUpdate || activePrefab != lastPreviewedPrefab)
            {
                UpdatePreview(activePrefab);
                Repaint();
            }
        }

        private void DrawLivePreviewBox()
        {
            Rect boxRect = EditorGUILayout.GetControlRect(false, 210);
            float size = Mathf.Min(boxRect.width, 200);
            Rect previewRect = new Rect(boxRect.x + (boxRect.width - size) * 0.5f, boxRect.y + 5, size, size);

            // Vẽ viền và nền bàn cờ (thể hiện ảnh trong suốt transparent)
            GUI.Box(previewRect, GUIContent.none, EditorStyles.helpBox);

            GameObject targetModel = GetActivePrefabForPreview();
            if (targetModel == null)
            {
                GUIStyle labelStyle = new GUIStyle(EditorStyles.centeredGreyMiniLabel)
                {
                    fontSize = 12,
                    alignment = TextAnchor.MiddleCenter
                };
                GUI.Label(previewRect, "👉 Hãy kéo Prefab vào ô bên dưới\nđể xem trước Live Preview", labelStyle);
                return;
            }

            if (previewRT != null)
            {
                // Vẽ ảnh preview với nền bàn cờ trong suốt của Unity
                EditorGUI.DrawTextureTransparent(previewRect, previewRT, ScaleMode.ScaleToFit);
            }

            // Nhãn hiển thị tên model đang preview
            GUIStyle tagStyle = new GUIStyle(EditorStyles.miniLabel)
            {
                normal = { textColor = new Color(1f, 1f, 1f, 0.8f) },
                alignment = TextAnchor.LowerRight
            };
            GUI.Label(new Rect(previewRect.x, previewRect.yMax - 18, previewRect.width - 6, 16), $"{targetModel.name} ({iconResolution}x{iconResolution})", tagStyle);
        }

        private GameObject GetActivePrefabForPreview()
        {
            if (singlePrefab != null) return singlePrefab;

            // Nếu không chọn singlePrefab, tự động lấy model đầu tiên trong folder để preview
            if (targetFolder != null)
            {
                string folderPath = AssetDatabase.GetAssetPath(targetFolder);
                string[] guids = AssetDatabase.FindAssets("t:Prefab", new string[] { folderPath });
                if (guids.Length > 0)
                {
                    string firstPath = AssetDatabase.GUIDToAssetPath(guids[0]);
                    return AssetDatabase.LoadAssetAtPath<GameObject>(firstPath);
                }
            }

            return null;
        }

        private void UpdatePreview(GameObject prefab)
        {
            previewNeedsUpdate = false;
            lastPreviewedPrefab = prefab;

            if (prefab == null) return;

            if (previewRT == null)
            {
                previewRT = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGB32);
                previewRT.antiAliasing = 4;
            }

            RenderToTexture(prefab, previewRT, cameraEulerAngles, padding, modelOffset, fieldOfView, lightEulerAngles, lightIntensity);
        }

        private void BatchCaptureFolder()
        {
            string folderPath = AssetDatabase.GetAssetPath(targetFolder);
            string[] guids = AssetDatabase.FindAssets("t:Prefab", new string[] { folderPath });

            if (guids.Length == 0)
            {
                EditorUtility.DisplayDialog("Không tìm thấy", "Không có Prefab nào trong thư mục đã chọn!", "OK");
                return;
            }

            EnsureDirectory(outputFolder);
            AssetDatabase.StartAssetEditing();

            try
            {
                for (int i = 0; i < guids.Length; i++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                    GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab != null)
                    {
                        EditorUtility.DisplayProgressBar("Đang tạo Icon", $"Chụp ({i + 1}/{guids.Length}): {prefab.name}", (float)i / guids.Length);
                        CapturePrefab(prefab, outputFolder, iconResolution, cameraEulerAngles, padding, modelOffset, fieldOfView, lightEulerAngles, lightIntensity);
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

            EditorUtility.DisplayDialog("Thành công", $"Đã chụp và tạo {guids.Length} icon thành công vào:\n{outputFolder}", "OK");
        }

        public static void CapturePrefab(GameObject prefab, string saveDir, int resolution, Vector3 angles, float pad, Vector2 offset, float fov, Vector3 lightAngles, float lightInt)
        {
            if (prefab == null) return;

            RenderTexture rt = new RenderTexture(resolution, resolution, 24, RenderTextureFormat.ARGB32);
            rt.antiAliasing = 4;

            RenderToTexture(prefab, rt, angles, pad, offset, fov, lightAngles, lightInt);

            // Đọc pixel và lưu file PNG
            RenderTexture.active = rt;
            Texture2D tex = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, resolution, resolution), 0, 0);
            tex.Apply();

            byte[] bytes = tex.EncodeToPNG();
            string fileName = $"Icon_{prefab.name}.png";
            string fullPath = Path.Combine(saveDir, fileName).Replace('\\', '/');
            File.WriteAllBytes(fullPath, bytes);

            // Dọn dẹp
            RenderTexture.active = null;
            rt.Release();
            DestroyImmediate(rt);
            DestroyImmediate(tex);

            // Cấu hình thành Sprite (2D and UI)
            AssetDatabase.ImportAsset(fullPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(fullPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();
            }
        }

        private static void RenderToTexture(GameObject prefab, RenderTexture targetRT, Vector3 angles, float pad, Vector2 offset, float fov, Vector3 lightAngles, float lightInt)
        {
            Vector3 stagePos = new Vector3(8000f, 8000f, 8000f);

            // 1. Tạo Camera
            GameObject camObj = new GameObject("Icon_Preview_Camera");
            Camera cam = camObj.AddComponent<Camera>();
            camObj.transform.position = stagePos;
            camObj.transform.rotation = Quaternion.Euler(angles);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0, 0, 0, 0); // Trong suốt
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 2000f;
            cam.fieldOfView = fov;

            // 2. Tạo Đèn
            GameObject lightObj = new GameObject("Icon_Preview_Light");
            Light light = lightObj.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = Color.white;
            light.intensity = lightInt;
            lightObj.transform.rotation = Quaternion.Euler(lightAngles);

            // 3. Tạo Instance Model
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.transform.position = stagePos;
            instance.transform.rotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;

            // 4. Tính toán căn giữa và khoảng cách
            Bounds bounds = CalculateBounds(instance);
            float maxExtent = Mathf.Max(bounds.extents.x, bounds.extents.y, bounds.extents.z);
            if (maxExtent < 0.001f) maxExtent = 0.5f;

            float distance = (maxExtent * pad) / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);

            // Tính vị trí camera có kèm theo độ lệch Offset (nếu người dùng muốn căn dịch trái/phải/lên/xuống)
            Vector3 center = bounds.center;
            Vector3 offsetWorld = (camObj.transform.right * offset.x) + (camObj.transform.up * offset.y);
            camObj.transform.position = center + offsetWorld - (camObj.transform.forward * distance);

            // 5. Render
            cam.targetTexture = targetRT;
            cam.Render();

            // 6. Dọn dẹp các GameObject tạm
            cam.targetTexture = null;
            DestroyImmediate(instance);
            DestroyImmediate(camObj);
            DestroyImmediate(lightObj);
        }

        private static Bounds CalculateBounds(GameObject obj)
        {
            Renderer[] renderers = obj.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(obj.transform.position, Vector3.one);

            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                b.Encapsulate(renderers[i].bounds);
            }
            return b;
        }

        private static void EnsureDirectory(string relativePath)
        {
            string fullDir = Application.dataPath + relativePath.Substring("Assets".Length);
            if (!Directory.Exists(fullDir))
            {
                Directory.CreateDirectory(fullDir);
            }
        }
    }
}
#endif
