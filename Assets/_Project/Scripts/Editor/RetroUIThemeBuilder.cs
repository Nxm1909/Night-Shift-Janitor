using System;
using System.Linq;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

/// <summary>Rebuildable typography and restrained CRT terminal styling for the game UI.</summary>
public static class RetroUIThemeBuilder
{
    const string FontRoot = "Assets/AddressableAssetsData/_Project/Fonts/";
    const string FontAssetPath = "Assets/Resources/UI/VT323 UI.asset";
    static readonly Color Ink = Color.white;
    static readonly Color Ash = Color.white;
    static readonly Color Blood = new Color32(190, 65, 57, 255);
    static readonly Color Surface = new Color32(18, 17, 16, 100);

    [MenuItem("Tools/Night Shift Janitor/Apply Retro PS1 UI")]
    public static void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Stop Play Mode before applying the UI theme.");
        Font source = AssetDatabase.LoadAssetAtPath<Font>(FontRoot + "VT323-Regular.ttf");
        System.IO.Directory.CreateDirectory("Assets/Resources/UI");
        AssetDatabase.Refresh();
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontAssetPath);
        if (font == null)
        {
            font = TMP_FontAsset.CreateFontAsset(source, 32, 4, GlyphRenderMode.SDFAA, 1024, 1024,
                AtlasPopulationMode.Dynamic, true);
            font.name = "VT323 UI";
            AssetDatabase.CreateAsset(font, FontAssetPath);
            AssetDatabase.AddObjectToAsset(font.material, font);
            foreach (Texture2D atlas in font.atlasTextures) AssetDatabase.AddObjectToAsset(atlas, font);
        }
        // Include Vietnamese and combining accents before shipping, rather than waiting for a locale switch.
        var chars = new StringBuilder();
        for (int c = 32; c <= 0x024F; c++) chars.Append((char)c);
        for (int c = 0x0300; c <= 0x036F; c++) chars.Append((char)c);
        for (int c = 0x1E00; c <= 0x1EFF; c++) chars.Append((char)c);
        chars.Append("\u2013\u2014\u2018\u2019\u201c\u201d\u2026\u2022");
        font.TryAddCharacters(chars.ToString(), out string missing);
        string vietnamese = "Mục tiêu: Căng thẳng Đèn pin ẮẰẲẴẶẤẦẨẪẬẾỀỂỄỆỐỒỔỖỘỚỜỞỠỢỨỪỬỮỰ ắằẳẵặấầẩẫậếềểễệốồổỗộớờởỡợứừửữự";
        if (vietnamese.Any(c => !char.IsWhiteSpace(c) && !font.HasCharacter(c)))
            throw new InvalidOperationException("VT323 atlas is missing Vietnamese glyphs.");
        font.isMultiAtlasTexturesEnabled = true;
        var fontData = new SerializedObject(font);
        var clearOnBuild = fontData.FindProperty("m_ClearDynamicDataOnBuild");
        if (clearOnBuild != null) { clearOnBuild.boolValue = false; fontData.ApplyModifiedPropertiesWithoutUndo(); }
        EditorUtility.SetDirty(font);
        var settings = new SerializedObject(TMP_Settings.instance);
        settings.FindProperty("m_defaultFontAsset").objectReferenceValue = font;
        settings.ApplyModifiedPropertiesWithoutUndo();

        HorrorMenuAssetBuilder.ImproveReadability();
        int count = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] {
            "Assets/_Project/Prefabs/UI", "Assets/AddressableAssetsData/_Project/Prefabs/UI" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try { count += Style(root, source, font); PrefabUtility.SaveAsPrefabAsset(root, path); }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        foreach (GameObject root in scene.GetRootGameObjects()) count += Style(root, source, font);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Retro UI] Styled {count} labels; Vietnamese glyph audit passed; atlas characters: {font.characterTable.Count}.");
    }

    static int Style(GameObject root, Font legacy, TMP_FontAsset font)
    {
        int count = 0;
        foreach (var cursor in root.GetComponentsInChildren<NightShiftJanitor.UI.RetroButtonFocus>(true)) UnityEngine.Object.DestroyImmediate(cursor);
        foreach (TextMeshProUGUI text in root.GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            text.font = font;
            text.fontSharedMaterial = font.material;
            text.fontStyle &= ~(FontStyles.Bold | FontStyles.Italic);
            text.color = TextColor(text.name, text.color);
            text.characterSpacing = 0;
            text.lineSpacing = 5;
            if (text.name == "txt_missonNameText" || text.name == "txt_shoptitle") text.fontSize = 48;
            text.extraPadding = true;
            text.text = text.text.Normalize(NormalizationForm.FormC);
            // Small inventory counts must remain readable; preserve authored sizes of larger headings.
            if (text.fontSize < 30) text.fontSize = 30;
            if (text.enableAutoSizing) text.fontSizeMin = Mathf.Min(text.fontSizeMax, Mathf.Max(30, text.fontSizeMin));
            EditorUtility.SetDirty(text);
            count++;
        }
        foreach (Text text in root.GetComponentsInChildren<Text>(true))
        {
            text.font = legacy;
            text.fontStyle = FontStyle.Normal;
            var stroke = text.GetComponent<Outline>() ?? text.gameObject.AddComponent<Outline>();
            stroke.effectColor = Color.black;
            stroke.effectDistance = new Vector2(1.5f, -1.5f);
            stroke.useGraphicAlpha = true;
            text.color = TextColor(text.name, text.color);
            text.lineSpacing = 1.05f;
            if (text.name == "Status" || text.name == "SaveAvailability" || text.name == "SensitivityRange" || text.name == "SensitivityNumber") { text.fontSize = 36; text.resizeTextForBestFit = false; }
            if (text.transform.parent != null && text.transform.parent.name == "SensitivityValue") { text.fontSize = 42; text.resizeTextForBestFit = false; }
            if (text.resizeTextForBestFit) text.resizeTextMinSize = Mathf.Min(text.resizeTextMaxSize, 24);
            EditorUtility.SetDirty(text);
            count++;
        }
        foreach (Button button in root.GetComponentsInChildren<Button>(true))
        {
            if (button.GetComponentInParent<NightShiftjanitor.UI.SlotUI>(true) != null) continue;
            // Mission accept/decline keep their authored green/red faces.
            if (button.name == "btn_accept" || button.name == "btn_decline") continue;
            var colors = button.colors;
            bool isMenu = root.GetComponent<NightShiftJanitor.UI.MenuScreenView>() != null ||
                button.GetComponentInParent<NightShiftJanitor.UI.MenuScreenView>(true) != null;
            if (!isMenu && button.targetGraphic is Image face)
            {
                face.sprite = null;
                face.color = Color.white;
                colors.normalColor = new Color32(36, 43, 36, 255);
                colors.disabledColor = new Color32(28, 30, 28, 160);
                Outline edge = face.GetComponent<Outline>() ?? face.gameObject.AddComponent<Outline>();
                edge.effectColor = new Color32(101, 111, 96, 255);
                edge.effectDistance = new Vector2(1, -1);
            }
            colors.highlightedColor = colors.selectedColor = new Color32(100, 34, 31, 255);
            colors.pressedColor = new Color32(61, 22, 21, 255);
            colors.fadeDuration = 0;
            button.colors = colors;

        }
        // Only opaque dialog surfaces: preserve image-based inventory icons and gameplay meters.
        foreach (Image image in root.GetComponentsInChildren<Image>(true))
        {
            if (image.name == "ItemIcon" && image.sprite == null) image.enabled = false;
            if (image.name == "MissionPanel") { image.color = Color.clear; var border = image.GetComponent<Outline>(); if (border != null) UnityEngine.Object.DestroyImmediate(border); }
            if (new[] { "PauseSurface", "DialogSurface", "SettingsSurface", "LoadSurface", "Dialogue Frame",
                "EndOfDay", "ContentPanel", "PausePanel" }.Contains(image.name))
            {
                image.sprite = null;
                image.color = Surface;
                Outline border = image.GetComponent<Outline>();
                if (border != null) UnityEngine.Object.DestroyImmediate(border);
            }
        }
        foreach (NightShiftJanitor.UI.StressHudUI stress in root.GetComponentsInChildren<NightShiftJanitor.UI.StressHudUI>(true))
        {
            var data = new SerializedObject(stress);
            data.FindProperty("lowStressColor").colorValue = Ink;
            data.FindProperty("highStressColor").colorValue = Blood;
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        foreach (Component mission in root.GetComponentsInChildren<MonoBehaviour>(true).Where(component =>
            component is NightShiftJanitor.UI.MissionPreview || component is NightShiftJanitor.UI.MissionHUD))
        {
            var data = new SerializedObject(mission);
            var holder = data.FindProperty("objectivesHolder").objectReferenceValue as Transform;
            if (holder == null) continue;
            var layout = holder.GetComponent<VerticalLayoutGroup>();
            if (layout == null) continue;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            layout.spacing = 12;
            EditorUtility.SetDirty(layout);
        }
        return count;
    }

    static Color TextColor(string name, Color original)
    {
        Color result = Color.white;
        result.a = original.a;
        return result;
    }
}
