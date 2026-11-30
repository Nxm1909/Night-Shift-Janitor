using System;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using NightShiftJanitor.UI;
using NightShiftJanitor.Rendering;

public static class HorrorPresentationRefinement
{
    const string MenuPath = "Assets/_Project/Prefabs/UI/Menu/MenuScreenUI.prefab";

    [MenuItem("Tools/Night Shift Janitor/Refine Horror Presentation")]
    public static void Apply()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode first.");
        RetroUIThemeBuilder.Apply();
        Sprite glass = MakeWornGlass();
        var font = Resources.Load<TMP_FontAsset>("UI/Departure Mono Viet");
        font.material.SetColor("_OutlineColor", Color.black);
        font.material.SetFloat("_OutlineWidth", .025f);
        font.material.SetFloat("_FaceDilate", .08f);
        font.material.EnableKeyword("OUTLINE_ON");
        EditorUtility.SetDirty(font.material);
        GameObject menu = PrefabUtility.LoadPrefabContents(MenuPath);
        try
        {
            var display = menu.GetComponentsInChildren<Transform>(true).First(t => t.name == "DisplayPage");
            var sliders = display.GetComponentsInChildren<Slider>(true);
            var brightness = sliders.FirstOrDefault(s => s.name == "BrightnessSlider") ??
                sliders.OrderBy(s => ((RectTransform)s.transform).anchorMin.y).First();
            brightness.name = "BrightnessSlider";
            brightness.interactable = true;
            foreach (Text text in menu.GetComponentsInChildren<Text>(true))
            {
                text.color = Color.white;
                if (text.fontSize < 36) { text.fontSize = 36; text.resizeTextForBestFit = false; }
                if (text.transform.parent != null && text.transform.parent.name == "SensitivityValue")
                { text.fontSize = 42; text.resizeTextForBestFit = false; }
                if (text.name == "Header" && text.transform.parent != null && text.transform.parent.name == "PausePanel")
                { text.fontSize = 88; text.resizeTextForBestFit = false; }
            }
            foreach (Image panel in menu.GetComponentsInChildren<Image>(true))
            {
                bool settings = panel.GetComponentsInParent<Transform>(true).Any(t => t.name == "SettingsPanel");
                if (panel.name == "SettingsPanel") { panel.sprite = null; panel.color = new Color32(12, 17, 22, 255); }
                else if (panel.name == "ReadingSurface" && settings) { panel.sprite = null; panel.color = new Color32(24, 32, 40, 255); }
                else if (panel.name == "ReadingSurface" && panel.GetComponentsInParent<Transform>(true).Any(t => t.name == "PausePanel")) panel.color = Color.clear;
                else if (panel.name == "PausePanel") RetroShopLayoutBuilder.Frame(panel.rectTransform, new Color32(12, 16, 21, 205));
                else if (panel.name == "LoadGamePanel") { panel.sprite = glass; panel.type = Image.Type.Simple; panel.color = Color.white; }
            }
            var graphicsLabel = display.Find("GraphicsLabel");
            if (graphicsLabel != null) graphicsLabel.gameObject.SetActive(false);
            foreach (var slider in display.GetComponentsInChildren<Slider>(true))
                if (slider != brightness) slider.gameObject.SetActive(false);
            var brightnessLabel = display.Find("BrightnessLabel") as RectTransform;
            if (brightnessLabel != null)
            { brightnessLabel.anchorMin = new Vector2(0, .23f); brightnessLabel.anchorMax = new Vector2(.46f, .38f); }
            var brightnessRect = (RectTransform)brightness.transform;
            brightnessRect.anchorMin = new Vector2(.48f, .23f); brightnessRect.anchorMax = new Vector2(.98f, .35f);
            var logo = menu.transform.Find("DesignRoot/MainPanel/LogoBlock") as RectTransform;
            logo.sizeDelta = new Vector2(780, 360);
            var title = logo.Find("Logo").GetComponent<Text>();
            title.fontSize = 160;
            title.resizeTextForBestFit = false;
            title.color = new Color32(191, 30, 27, 255);
            PrefabUtility.SaveAsPrefabAsset(menu, MenuPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(menu); }

        Sprite paper = MakeNotebook();
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (StressHudUI stress in root.GetComponentsInChildren<StressHudUI>(true))
            {
                var data = new SerializedObject(stress);
                var brain = stress.transform.Find("BrainRoot") as RectTransform;
                var fill = brain != null ? brain.Find("BrainFill")?.GetComponent<Image>() : null;
                var label = data.FindProperty("stressText").objectReferenceValue as TMP_Text;
                if (brain == null || fill == null || label == null) continue;
                data.FindProperty("brainRoot").objectReferenceValue = brain;
                data.FindProperty("brainFill").objectReferenceValue = fill;
                data.ApplyModifiedPropertiesWithoutUndo();
                label.rectTransform.SetParent(fill.transform, false);
                label.rectTransform.anchorMin = Vector2.zero;
                label.rectTransform.anchorMax = Vector2.one;
                label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
                label.alignment = TextAlignmentOptions.Center;
                label.fontSize = 44;
                label.enableAutoSizing = false;
                label.margin = Vector4.zero;
            }
            foreach (Image image in root.GetComponentsInChildren<Image>(true))
            {
                if (image.name == "MissionPanel")
                {
                    image.color = Color.clear;
                    image.raycastTarget = false;
                    foreach (var border in image.GetComponents<Outline>()) UnityEngine.Object.DestroyImmediate(border);
                }
                if (image.name == "HotBar_Panel")
                    foreach (var border in image.GetComponents<Outline>()) UnityEngine.Object.DestroyImmediate(border);
                if (image.name == "PreviewPanel")
                {
                    image.sprite = paper;
                    image.type = Image.Type.Simple;
                    image.color = Color.white;
                    foreach (var border in image.GetComponents<Outline>()) UnityEngine.Object.DestroyImmediate(border);
                    foreach (Button button in image.GetComponentsInChildren<Button>(true))
                    {
                        // Accept/decline keep their authored green/red faces.
                        if (button.name == "btn_accept" || button.name == "btn_decline") continue;
                        var colors = button.colors;
                        colors.normalColor = new Color32(110, 99, 84, 255);
                        colors.highlightedColor = colors.selectedColor = new Color32(151, 136, 114, 255);
                        colors.pressedColor = new Color32(82, 74, 63, 255);
                        button.colors = colors;
                    }
                    foreach (var preview in UnityEngine.Object.FindObjectsByType<MissionPreview>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    {
                        var data = new SerializedObject(preview);
                        if (data.FindProperty("previewPanel").objectReferenceValue != image.gameObject) continue;
                        var holder = (RectTransform)((Transform)data.FindProperty("objectivesHolder").objectReferenceValue);
                        holder.SetParent(image.transform, false);
                        holder.anchorMin = Vector2.zero; holder.anchorMax = Vector2.one;
                        holder.offsetMin = holder.offsetMax = Vector2.zero;
                        var layout = holder.GetComponent<VerticalLayoutGroup>(); if (layout != null) layout.enabled = false;
                        var ruled = holder.GetComponent<NotebookTaskLayout>() ?? holder.gameObject.AddComponent<NotebookTaskLayout>();
                        var ruledData = new SerializedObject(ruled);
                        ruledData.FindProperty("page").objectReferenceValue = image.rectTransform;
                        ruledData.ApplyModifiedPropertiesWithoutUndo();
                    }
                    var title = image.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(t => t.name == "txt_missonNameText");
                    if (title != null)
                    {
                        title.rectTransform.anchorMin = title.rectTransform.anchorMax = new Vector2(.5f, 1);
                        title.rectTransform.pivot = new Vector2(.5f, 1);
                        title.rectTransform.anchoredPosition = new Vector2(0, -78);
                        title.rectTransform.sizeDelta = new Vector2(600, 60);
                    }
                }
                if (image.name == "Dialogue Frame") { image.sprite = glass; image.color = Color.white; }
            }
            foreach (TextMeshProUGUI text in root.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                text.color = Color.white;
                if (text.fontSize < 30 && text.name != "Quantity_Text") text.fontSize = 30;
                if (text.name == "Key_Text") text.fontSize = 48;
                if (text.name == "Quantity_Text") text.fontSize = 38;
                if (text.name == "DayLabel") text.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 150);
                if (text.name == "ClockText") text.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 110);
            }
            foreach (Transform fixture in root.GetComponentsInChildren<Transform>(true))
            {
                if (!fixture.name.StartsWith("CeilingLight")) continue;
                Light light = fixture.GetComponentInChildren<Light>(true);
                if (light == null) continue;
                bool classroom = fixture.GetComponentsInParent<Transform>(true).Any(t => t.name.Contains("ClassRoom"));
                light.type = LightType.Point;
                light.range = classroom ? 10 : 14;
                light.intensity = classroom ? 4 : 8.5f;
                light.shadows = LightShadows.Soft;
                var visual = fixture.GetComponent<CeilingFixtureVisual>() ?? fixture.gameObject.AddComponent<CeilingFixtureVisual>();
                var visualData = new SerializedObject(visual);
                visualData.FindProperty("source").objectReferenceValue = light;
                foreach (var owner in UnityEngine.Object.FindObjectsByType<NightShiftJanitor.Gameplay.LightSwitchInteract>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    var groups = new SerializedObject(owner).FindProperty("controlledLightGroups");
                    for (int i = 0; i < groups.arraySize; i++)
                    {
                        var group = groups.GetArrayElementAtIndex(i).objectReferenceValue as GameObject;
                        if (group != null && fixture.IsChildOf(group.transform))
                            visualData.FindProperty("owner").objectReferenceValue = owner;
                    }
                }
                visualData.ApplyModifiedPropertiesWithoutUndo();
            }
        }
        var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>("Assets/Settings/PC_Renderer.asset");
        foreach (var feature in renderer.rendererFeatures)
            if (feature is HorrorFogRendererFeature)
            {
                feature.SetActive(false);
                var data = new SerializedObject(feature);
                data.FindProperty("densityMultiplier").floatValue = 2;
                data.FindProperty("minimumDensity").floatValue = .005f;
                data.FindProperty("clearNearDistance").floatValue = 3;
                data.FindProperty("maximumOpacity").floatValue = .85f;
                data.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(feature);
            }
        RetroShopLayoutBuilder.Apply();
        OakLeafMaterialRepair.Apply();
        EditorUtility.SetDirty(renderer);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
    }

    static Sprite MakeWornGlass()
    {
        const string path = "Assets/Resources/UI/Worn Glass.png";
        const int size = 256;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
        {
            uint hash = (uint)x * 73856093u ^ (uint)y * 19349663u;
            int edge = Mathf.Min(x, y, size - 1 - x, size - 1 - y);
            int grain = (int)(hash % 17);
            int wear = edge < 8 ? 50 - edge * 4 : 0;
            bool scratch = hash % 479 == 0;
            pixels[y * size + x] = new Color32((byte)(scratch ? 119 : 30), (byte)(scratch ? 113 : 28),
                (byte)(scratch ? 101 : 24), (byte)(55 + grain + wear));
        }
        texture.SetPixels32(pixels); texture.Apply();
        System.IO.File.WriteAllBytes(path, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.filterMode = FilterMode.Point;
        importer.alphaIsTransparency = true;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    static Sprite MakeNotebook()
    {
        const string path = "Assets/_Project/Textures/UI/NightShiftJanitor/Backgrounds/shift_notebook.png";
        const int w = 512, h = 768;
        var texture = new Texture2D(w, h, TextureFormat.RGBA32, false);
        var pixels = new Color32[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            int noise = (int)((x * 73856093u ^ y * 19349663u) % 9) - 4;
            bool page = x >= 10 && x < w - 10 && y >= 8 && y < h - 35;
            int edge = Mathf.Min(x - 10, w - 11 - x, y - 8, h - 36 - y);
            int shade = edge < 4 ? -15 : 0;
            if (page && y <= 592 && (592 - y) % 44 == 0) shade -= 16;
            if (page && x == 48) shade -= 12;
            pixels[y * w + x] = page ? new Color32((byte)(103 + noise + shade), (byte)(93 + noise + shade), (byte)(77 + noise + shade), 255) : new Color32(0, 0, 0, 0);
            for (int ring = 0; ring < 9; ring++)
            {
                float dx = (x - (43 + ring * 53)) / 9f;
                float dy = (y - (h - 39)) / 27f;
                float distance = dx * dx + dy * dy;
                if (distance > .56f && distance < 1.12f)
                    pixels[y * w + x] = dx < -.2f ? new Color32(174, 176, 165, 255) : new Color32(49, 50, 47, 255);
            }
        }
        texture.SetPixels32(pixels); texture.Apply();
        System.IO.File.WriteAllBytes(path, texture.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.alphaIsTransparency = true;
        importer.filterMode = FilterMode.Point;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }
}
