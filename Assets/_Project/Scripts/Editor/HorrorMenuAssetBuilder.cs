using System;
using System.IO;
using NightShiftJanitor.Gameplay.TimeShift;
using NightShiftJanitor.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.Video;

/// <summary>Creates the editable menu prefabs from the authored kit after an explicit local build request.</summary>
[InitializeOnLoad]
internal static class HorrorMenuAssetBuilder
{
    private const string TextureRoot = "Assets/_Project/Textures/UI/NightShiftJanitor";
    private const string PrefabRoot = "Assets/_Project/Prefabs/UI/Menu";
    private const string ScreenPrefabPath = PrefabRoot + "/MenuScreenUI.prefab";
    private const string WideButtonPath = PrefabRoot + "/MenuButton_Wide.prefab";
    private const string InsetButtonPath = PrefabRoot + "/MenuButton_Inset.prefab";
    private const string CompactButtonPath = PrefabRoot + "/MenuButton_Compact.prefab";
    private const string SaveCardPath = PrefabRoot + "/SaveSlotCard.prefab";
    private const string ScenePath = "Assets/Scenes/SampleScene.unity";
    private const string RequestPath = "Temp/horror-menu-ui-build.request";
    private const string MenuFontRegularPath = "Assets/AddressableAssetsData/_Project/Fonts/AmaticSC-Regular.ttf";
    private const string MenuFontBoldPath = "Assets/AddressableAssetsData/_Project/Fonts/AmaticSC-Bold.ttf";

    static HorrorMenuAssetBuilder()
    {
        EditorApplication.delayCall += BuildIfRequested;
        EditorApplication.playModeStateChanged += HandlePlayModeState;
    }

    [MenuItem("Tools/Night Shift Janitor/Build Horror Menu UI")]
    public static void BuildFromEditorMenu()
    {
        try
        {
            BuildAll();
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    [MenuItem("Tools/Night Shift Janitor/Improve Menu Readability")]
    public static void ImproveReadability()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Stop Play Mode before editing menu prefabs.");
        LoadMenuFonts(out Font font, out Font headingFont);
        foreach (string path in new[] { WideButtonPath, InsetButtonPath, CompactButtonPath, SaveCardPath, ScreenPrefabPath })
        {
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                StyleSettings(root, font);
                SetAllTextFonts(root, font);
                StyleUnifiedMenu(root, headingFont);
                StyleX10Main(root, headingFont);
                PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        Debug.Log("[HorrorMenuAssetBuilder] Updated menu typography and readable button surfaces.");
    }

    private static void BuildIfRequested()
    {
        if (!File.Exists(RequestPath)) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorApplication.delayCall += BuildIfRequested;
            return;
        }

        try
        {
            BuildAll();
            File.Delete(RequestPath);
            Debug.Log("[HorrorMenuAssetBuilder] Menu prefabs and SampleScene reference are ready.");
        }
        catch (Exception exception)
        {
            File.Delete(RequestPath);
            Debug.LogException(exception);
        }
    }

    private static void HandlePlayModeState(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredEditMode) EditorApplication.delayCall += BuildIfRequested;
    }

    private static void BuildAll()
    {
        EnsureFolders();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        LoadMenuFonts(out Font font, out Font headingFont);

        Sprite mainBackground = LoadSprite("Backgrounds/bg_main_corridor.png");
        Sprite loadBackground = LoadSprite("Backgrounds/bg_dark_paper.png");
        Sprite settingsBackground = LoadSprite("Backgrounds/bg_settings_dark.png");

        Button wideButton = SaveButtonPrefab(WideButtonPath, "MenuButton_Wide", font, headingFont,
            LoadSprite("Buttons/btn_a_normal.png"), LoadSprite("Buttons/btn_a_hover.png"),
            LoadSprite("Buttons/btn_a_pressed.png"), LoadSprite("Buttons/btn_a_disabled.png"),
            LoadSprite("Buttons/btn_focus_outline_wide.png"), new Color32(12, 12, 12, 255), new Vector2(460, 86));
        Button insetButton = SaveButtonPrefab(InsetButtonPath, "MenuButton_Inset", font, headingFont,
            LoadSprite("Buttons/btn_b_normal.png"), LoadSprite("Buttons/btn_b_hover.png"),
            LoadSprite("Buttons/btn_b_pressed.png"), LoadSprite("Buttons/btn_b_disabled.png"),
            LoadSprite("Buttons/btn_focus_outline_wide.png"), new Color32(232, 232, 226, 255), new Vector2(520, 76));
        Button compactButton = SaveButtonPrefab(CompactButtonPath, "MenuButton_Compact", font, headingFont,
            LoadSprite("Buttons/btn_c_normal.png"), LoadSprite("Buttons/btn_c_hover.png"),
            LoadSprite("Buttons/btn_c_pressed.png"), LoadSprite("Buttons/btn_c_disabled.png"),
            LoadSprite("Buttons/btn_focus_outline_compact.png"), new Color32(12, 12, 12, 255), new Vector2(400, 86));

        SaveSlotCardView saveCard = SaveSaveCardPrefab(font, headingFont);
        MenuScreenView screen = SaveMenuScreenPrefab(font, mainBackground, loadBackground, settingsBackground,
            wideButton, insetButton, compactButton, saveCard, headingFont);
        AssignSceneReference(screen);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    private static void EnsureFolders()
    {
        Directory.CreateDirectory(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Assets/_Project/Prefabs/UI/Menu"));
        AssetDatabase.Refresh();
    }

    private static void LoadMenuFonts(out Font regular, out Font bold)
    {
        regular = AssetDatabase.LoadAssetAtPath<Font>(MenuFontRegularPath);
        bold = AssetDatabase.LoadAssetAtPath<Font>(MenuFontBoldPath);
        if (regular == null || bold == null)
            throw new InvalidOperationException("Amatic SC regular and bold fonts must be imported before building menu prefabs.");
    }

    private static Sprite LoadSprite(string relativePath)
    {
        string path = TextureRoot + "/" + relativePath;
        Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (sprite == null) throw new InvalidOperationException("Required menu sprite was not imported: " + path);
        return sprite;
    }

    private static Button SaveButtonPrefab(string path, string name, Font font, Font headingFont, Sprite normal, Sprite hover,
        Sprite pressed, Sprite disabled, Sprite focus, Color labelColor, Vector2 size)
    {
        GameObject root = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
        RectTransform rect = (RectTransform)root.transform;
        rect.sizeDelta = size;

        Image hitTarget = root.GetComponent<Image>();
        hitTarget.color = Color.clear;
        hitTarget.raycastTarget = true;

        Image surface = AddImageChild(root.transform, "Surface", normal);
        surface.type = Image.Type.Sliced;
        surface.raycastTarget = false;
        Text label = AddTextChild(root.transform, "Label", "BUTTON", font, labelColor, 32, FontStyle.Bold,
            new Vector2(.08f, .06f), new Vector2(.92f, .94f), TextAnchor.MiddleCenter);
        if (headingFont != null) label.font = headingFont;
        label.fontStyle = FontStyle.Normal;

        Button button = root.GetComponent<Button>();
        button.targetGraphic = surface;
        button.transition = Selectable.Transition.SpriteSwap;
        button.navigation = new Navigation { mode = Navigation.Mode.Automatic };
        SpriteState state = button.spriteState;
        state.highlightedSprite = hover;
        state.pressedSprite = pressed;
        state.disabledSprite = disabled;
        state.selectedSprite = hover;
        button.spriteState = state;
        SetWhiteButtonColors(button);

        LayoutElement layout = root.GetComponent<LayoutElement>();
        layout.preferredWidth = size.x;
        layout.preferredHeight = size.y;

        Button asset = SavePrefab(root, path).GetComponent<Button>();
        UnityEngine.Object.DestroyImmediate(root);
        return asset;
    }

    private static SaveSlotCardView SaveSaveCardPrefab(Font font, Font headingFont)
    {
        GameObject root = new GameObject("SaveSlotCard", typeof(RectTransform), typeof(Image), typeof(Button), typeof(SaveSlotCardView));
        RectTransform rect = (RectTransform)root.transform;
        rect.sizeDelta = new Vector2(1612, 190);
        Image cardImage = root.GetComponent<Image>();
        cardImage.sprite = null;
        cardImage.type = Image.Type.Simple;
        cardImage.color = Color.white;

        Button button = root.GetComponent<Button>();
        button.targetGraphic = cardImage;
        button.transition = Selectable.Transition.ColorTint;
        ColorBlock cardColors = button.colors;
        cardColors.normalColor = new Color32(14, 21, 25, 245);
        cardColors.highlightedColor = new Color32(95, 16, 20, 255);
        cardColors.selectedColor = Color.white;
        cardColors.pressedColor = new Color32(55, 8, 10, 255);
        cardColors.disabledColor = new Color32(90, 94, 94, 255);
        cardColors.fadeDuration = 0f;
        button.colors = cardColors;

        Image selectedOverlay = AddImageChild(root.transform, "SelectedOverlay", null);
        RectTransform markerRect = (RectTransform)selectedOverlay.transform;
        markerRect.anchorMin = Vector2.zero;
        markerRect.anchorMax = new Vector2(0, 1);
        markerRect.pivot = new Vector2(0, .5f);
        markerRect.anchoredPosition = new Vector2(12, 0);
        markerRect.sizeDelta = new Vector2(5, 0);
        selectedOverlay.color = Color.clear;
        selectedOverlay.enabled = false;
        selectedOverlay.raycastTarget = false;
        Transform folderTab = root.transform.Find("FolderTab");
        if (folderTab != null) folderTab.gameObject.SetActive(false);

        Text title = AddTextChild(root.transform, "Title", string.Empty, font, new Color32(255, 255, 250, 255), 58,
            FontStyle.Bold, new Vector2(.045f, .56f), new Vector2(.18f, .91f), TextAnchor.MiddleLeft);
        Text badge = AddTextChild(root.transform, "Badge", string.Empty, font, new Color32(245, 247, 245, 255), 42,
            FontStyle.Bold, new Vector2(.19f, .56f), new Vector2(.95f, .91f), TextAnchor.MiddleLeft);
        Text details = AddTextChild(root.transform, "Details", string.Empty, font, new Color32(245, 247, 245, 255), 40,
            FontStyle.Normal, new Vector2(.045f, .13f), new Vector2(.95f, .56f), TextAnchor.MiddleLeft);

        SaveSlotCardView view = root.GetComponent<SaveSlotCardView>();
        SerializedObject serialized = new SerializedObject(view);
        SetObject(serialized, "button", button);
        SetObject(serialized, "cardImage", cardImage);
        SetObject(serialized, "selectedOverlay", selectedOverlay);
        SetObject(serialized, "titleText", title);
        SetObject(serialized, "detailText", details);
        SetObject(serialized, "badgeText", badge);
        serialized.ApplyModifiedPropertiesWithoutUndo();

        SetAllTextFonts(root, font);
        StyleSaveCard(root, headingFont);

        SaveSlotCardView asset = SavePrefab(root, SaveCardPath).GetComponent<SaveSlotCardView>();
        UnityEngine.Object.DestroyImmediate(root);
        return asset;
    }

    private static MenuScreenView SaveMenuScreenPrefab(Font font, Sprite mainBackground, Sprite loadBackground,
        Sprite settingsBackground, Button wideButton, Button insetButton, Button compactButton, SaveSlotCardView saveCard,
        Font headingFont)
    {
        GameObject helper = new GameObject("MenuPrefabGeneration");
        MenuScreenController controller = helper.AddComponent<MenuScreenController>();
        GameObject root = controller.BuildLayoutForPrefabGeneration();
        root.transform.SetParent(null, false);
        root.name = "MenuScreenUI";

        ConfigureBackground(root, mainBackground);
        ReplaceStaticButtons(root, wideButton, insetButton, compactButton, font);
        StylePanel(root, "LoadGamePanel", loadBackground);
        StylePanel(root, "SettingsPanel", settingsBackground);
        StylePanel(root, "GameOverMenu", LoadSprite("Backgrounds/bg_dark_paper.png"));
        StylePause(root);
        StyleSettings(root, font);
        SetAllTextFonts(root, font);
        StyleX10Main(root, headingFont);
        StyleUnifiedMenu(root, headingFont);

        MenuBackgroundPresenter presenter = root.transform.Find("BackgroundRoot").gameObject.AddComponent<MenuBackgroundPresenter>();
        VideoPlayer player = root.transform.Find("BackgroundRoot").gameObject.AddComponent<VideoPlayer>();
        player.playOnAwake = false;
        player.isLooping = true;
        player.source = VideoSource.VideoClip;
        player.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
        player.audioOutputMode = VideoAudioOutputMode.None;
        player.renderMode = VideoRenderMode.RenderTexture;
        Image fallback = root.transform.Find("BackgroundRoot/MainStill").GetComponent<Image>();
        RawImage video = root.transform.Find("BackgroundRoot/MainVideo").GetComponent<RawImage>();
        presenter.Configure(fallback, video, player, mainBackground, null, false, 10f);
        SerializedObject presenterSerialized = new SerializedObject(presenter);
        SetObject(presenterSerialized, "fallbackImage", fallback);
        SetObject(presenterSerialized, "videoImage", video);
        SetObject(presenterSerialized, "videoPlayer", player);
        SetObject(presenterSerialized, "fallbackSprite", mainBackground);
        SetObject(presenterSerialized, "videoClip", null);
        presenterSerialized.FindProperty("preferVideo").boolValue = false;
        presenterSerialized.FindProperty("prepareTimeoutSeconds").floatValue = 10f;
        presenterSerialized.ApplyModifiedPropertiesWithoutUndo();

        MenuScreenView view = root.AddComponent<MenuScreenView>();
        SerializedObject serialized = new SerializedObject(view);
        SetObject(serialized, "menuFont", headingFont);
        SetObject(serialized, "designRoot", root.transform.Find("DesignRoot") as RectTransform);
        SetObject(serialized, "backgroundPresenter", presenter);
        SetObject(serialized, "loadBackground", loadBackground);
        SetObject(serialized, "settingsBackground", settingsBackground);
        SetObject(serialized, "pauseSurface", LoadSprite("Pause/pause_panel_surface.png"));
        SetObject(serialized, "pauseFrame", LoadSprite("Pause/pause_panel_frame.png"));
        SetObject(serialized, "dialogSurface", LoadSprite("Pause/pause_panel_surface.png"));
        SerializedProperty tapes = serialized.FindProperty("pauseTape");
        tapes.arraySize = 4;
        tapes.GetArrayElementAtIndex(0).objectReferenceValue = LoadSprite("Pause/tape_top_left.png");
        tapes.GetArrayElementAtIndex(1).objectReferenceValue = LoadSprite("Pause/tape_top_right.png");
        tapes.GetArrayElementAtIndex(2).objectReferenceValue = LoadSprite("Pause/tape_bottom_left.png");
        tapes.GetArrayElementAtIndex(3).objectReferenceValue = LoadSprite("Pause/tape_bottom_right.png");
        SetObject(serialized, "wideButtonPrefab", wideButton);
        SetObject(serialized, "insetButtonPrefab", insetButton);
        SetObject(serialized, "compactButtonPrefab", compactButton);
        SetObject(serialized, "wideFocusOutline", LoadSprite("Buttons/btn_focus_outline_wide.png"));
        SetObject(serialized, "compactFocusOutline", LoadSprite("Buttons/btn_focus_outline_compact.png"));
        SetObject(serialized, "saveSlotTemplate", saveCard);
        SetButtonSprites(serialized, "wideButton", "Buttons/btn_a_");
        SetButtonSprites(serialized, "insetButton", "Buttons/btn_b_");
        SetButtonSprites(serialized, "compactButton", "Buttons/btn_c_");
        SetObject(serialized, "saveCardNormal", LoadSprite("SaveCards/save_card_normal.png"));
        SetObject(serialized, "saveCardHover", LoadSprite("SaveCards/save_card_hover.png"));
        SetObject(serialized, "saveCardSelected", LoadSprite("SaveCards/save_card_selected.png"));
        SetObject(serialized, "saveCardDisabled", LoadSprite("SaveCards/save_card_disabled.png"));
        SetObject(serialized, "saveCardFolderTab", LoadSprite("SaveCards/save_card_folder_tab.png"));
        SetObject(serialized, "sliderTrack", LoadSprite("Settings/slider_track.png"));
        SetObject(serialized, "sliderFill", LoadSprite("Settings/slider_fill.png"));
        SetObject(serialized, "sliderHandleNormal", LoadSprite("Settings/slider_handle_normal.png"));
        SetObject(serialized, "sliderHandleHover", LoadSprite("Settings/slider_handle_hover.png"));
        SetObject(serialized, "sliderHandlePressed", LoadSprite("Settings/slider_handle_pressed.png"));
        SetObject(serialized, "sliderTick", LoadSprite("Settings/slider_tick.png"));
        SetObject(serialized, "valueField", LoadSprite("Settings/value_field_bg.png"));
        SetObject(serialized, "dropdownNormal", LoadSprite("Settings/dropdown_normal.png"));
        SetObject(serialized, "dropdownHover", LoadSprite("Settings/dropdown_hover.png"));
        SetObject(serialized, "dropdownOpen", LoadSprite("Settings/dropdown_open.png"));
        SetObject(serialized, "dropdownDisabled", LoadSprite("Settings/dropdown_disabled.png"));
        SetObject(serialized, "dropdownArrowDown", LoadSprite("Settings/dropdown_arrow_down.png"));
        SetObject(serialized, "dropdownArrowUp", LoadSprite("Settings/dropdown_arrow_up.png"));
        SetObject(serialized, "dropdownList", LoadSprite("Settings/dropdown_list_panel.png"));
        SetObject(serialized, "dropdownItemHover", LoadSprite("Settings/dropdown_item_hover.png"));
        SetObject(serialized, "dropdownItemSelected", LoadSprite("Settings/dropdown_item_selected.png"));
        SetObject(serialized, "scrollbarTrack", LoadSprite("Settings/scrollbar_track.png"));
        SetObject(serialized, "scrollbarThumb", LoadSprite("Settings/scrollbar_thumb.png"));
        serialized.ApplyModifiedPropertiesWithoutUndo();

        SetPanelActiveStates(root);
        PrefabUtility.SaveAsPrefabAsset(root, ScreenPrefabPath);
        MenuScreenView asset = AssetDatabase.LoadAssetAtPath<MenuScreenView>(ScreenPrefabPath);
        UnityEngine.Object.DestroyImmediate(root);
        UnityEngine.Object.DestroyImmediate(helper);
        return asset;
    }

    private static void StyleX10Main(GameObject root, Font font)
    {
        if (font == null) throw new InvalidOperationException("Amatic SC bold font is missing.");
        Transform background = root.transform.Find("BackgroundRoot");
        if (background == null) return;
        foreach (string name in new[] { "RightPanel", "TornDivider", "TopAccent", "Atmosphere", "Tagline", "LeftPanel", "CCTVDecoration" })
        {
            Transform child = background.Find(name);
            if (child != null) child.gameObject.SetActive(false);
        }
        Transform main = root.transform.Find("DesignRoot/MainPanel");
        Transform logo = main.Find("LogoBlock");
        main.Find("Version").gameObject.SetActive(false);
        logo.Find("LogoUnderline").gameObject.SetActive(false);
        logo.Find("Subtitle").gameObject.SetActive(false);
        logo.GetComponent<Image>().color = Color.clear;
        RectTransform logoRect = (RectTransform)logo;
        logoRect.anchorMin = logoRect.anchorMax = new Vector2(0, 1);
        logoRect.pivot = new Vector2(0, 1);
        logoRect.anchoredPosition = new Vector2(60, -60);
        logoRect.sizeDelta = new Vector2(530, 230);
        Text title = logo.Find("Logo").GetComponent<Text>();
        title.font = font;
        title.fontSize = 160;
        title.fontStyle = FontStyle.Normal;
        title.color = new Color32(139, 16, 18, 255);
        title.alignment = TextAnchor.UpperLeft;
        title.resizeTextForBestFit = true;
        title.text = "NIGHT SHIFT\nJANITOR";
        title.rectTransform.anchorMin = Vector2.zero;
        title.rectTransform.anchorMax = Vector2.one;
        title.rectTransform.offsetMin = title.rectTransform.offsetMax = Vector2.zero;
        Transform group = main.Find("ButtonGroup");
        RectTransform groupRect = (RectTransform)group;
        groupRect.anchorMin = groupRect.anchorMax = new Vector2(0, 1);
        groupRect.pivot = new Vector2(0, 1);
        groupRect.anchoredPosition = new Vector2(60, -485);
        groupRect.sizeDelta = new Vector2(380, 280);
        group.GetComponent<Image>().color = Color.clear;
        string[] names = { "MainNewGame", "MainLoad", "MainSettings", "MainQuit" };
        for (int i = 0; i < names.Length; i++)
        {
            Button button = group.Find(names[i]).GetComponent<Button>();
            RectTransform rect = (RectTransform)button.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(0, -i * 72);
            rect.sizeDelta = new Vector2(380, 64);
            Image surface = button.transform.Find("Surface").GetComponent<Image>();
            surface.type = Image.Type.Simple;
            surface.color = Color.white;
            button.targetGraphic = surface;
            button.transition = Selectable.Transition.ColorTint;
            ColorBlock colors = button.colors;
            colors.normalColor = new Color(1, 1, 1, 0);
            colors.highlightedColor = colors.selectedColor = new Color32(139, 16, 18, 230);
            colors.pressedColor = new Color32(90, 8, 10, 255);
            colors.disabledColor = new Color(1, 1, 1, 0);
            colors.fadeDuration = 0f;
            button.colors = colors;
            Text label = button.GetComponentInChildren<Text>(true);
            label.font = font;
            label.fontSize = 60;
            label.fontStyle = FontStyle.Normal;
            label.color = Color.white;
            label.alignment = TextAnchor.MiddleLeft;
            label.resizeTextForBestFit = true;
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = new Vector2(12, 0);
            label.rectTransform.offsetMax = new Vector2(-12, 0);
        }
    }

    private static void ConfigureBackground(GameObject root, Sprite sprite)
    {
        Transform background = root.transform.Find("BackgroundRoot");
        Image baseImage = background.GetComponent<Image>();
        baseImage.color = Color.black;
        baseImage.raycastTarget = false;

        Image still = AddImageChild(background, "MainStill", sprite);
        still.preserveAspect = false;
        still.raycastTarget = false;
        still.transform.SetAsFirstSibling();
        AspectRatioFitter stillFitter = still.gameObject.AddComponent<AspectRatioFitter>();
        stillFitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        stillFitter.aspectRatio = 16f / 9f;

        GameObject videoObject = new GameObject("MainVideo", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
        videoObject.transform.SetParent(background, false);
        videoObject.transform.SetSiblingIndex(1);
        RectTransform videoRect = (RectTransform)videoObject.transform;
        videoRect.anchorMin = Vector2.zero;
        videoRect.anchorMax = Vector2.one;
        videoRect.offsetMin = videoRect.offsetMax = Vector2.zero;
        RawImage video = videoObject.GetComponent<RawImage>();
        video.raycastTarget = false;
        video.enabled = false;
        AspectRatioFitter videoFitter = videoObject.GetComponent<AspectRatioFitter>();
        videoFitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        videoFitter.aspectRatio = 16f / 9f;

        GameObject shadeObject = new GameObject("NightShade", typeof(RectTransform), typeof(Image));
        shadeObject.transform.SetParent(background, false);
        RectTransform shadeRect = (RectTransform)shadeObject.transform;
        shadeRect.anchorMin = Vector2.zero;
        shadeRect.anchorMax = Vector2.one;
        shadeRect.offsetMin = shadeRect.offsetMax = Vector2.zero;
        shadeObject.GetComponent<Image>().color = new Color(0f, 0f, 0f, .46f);
        shadeObject.GetComponent<Image>().raycastTarget = false;
        shadeObject.transform.SetAsLastSibling();

        Transform right = background.Find("RightPanel");
        Image rightImage = right.GetComponent<Image>();
        rightImage.color = new Color32(0, 0, 0, 40);
        rightImage.raycastTarget = false;

        GameObject left = new GameObject("LeftPanel", typeof(RectTransform), typeof(Image));
        left.transform.SetParent(background, false);
        RectTransform leftRect = (RectTransform)left.transform;
        leftRect.anchorMin = new Vector2(0, 0);
        leftRect.anchorMax = new Vector2(0, 1);
        leftRect.pivot = new Vector2(0, .5f);
        leftRect.anchoredPosition = Vector2.zero;
        leftRect.sizeDelta = new Vector2(640, 0);
        Image leftImage = left.GetComponent<Image>();
        leftImage.sprite = LoadSprite("Decoration/panel_main_left.png");
        leftImage.raycastTarget = false;

        Transform divider = background.Find("GoldRule");
        divider.name = "TornDivider";
        RectTransform dividerRect = (RectTransform)divider;
        dividerRect.sizeDelta = new Vector2(44, 0);
        Image dividerImage = divider.GetComponent<Image>();
        dividerImage.sprite = LoadSprite("Decoration/divider_torn_vertical.png");
        dividerImage.color = Color.white;
        dividerImage.raycastTarget = false;

        Image topRule = background.Find("TopAccent").GetComponent<Image>();
        topRule.sprite = LoadSprite("Decoration/divider_horizontal.png");
        topRule.color = new Color(1f, 1f, 1f, .65f);
        topRule.raycastTarget = false;

        Transform underline = root.transform.Find("DesignRoot/MainPanel/LogoBlock/LogoUnderline");
        if (underline != null)
        {
            Image underlineImage = underline.GetComponent<Image>();
            underlineImage.sprite = LoadSprite("Decoration/divider_horizontal.png");
            underlineImage.color = Color.white;
            underlineImage.raycastTarget = false;
        }

        GameObject camera = new GameObject("CCTVDecoration", typeof(RectTransform), typeof(Image));
        camera.transform.SetParent(background, false);
        RectTransform cameraRect = (RectTransform)camera.transform;
        cameraRect.anchorMin = cameraRect.anchorMax = new Vector2(1, 1);
        cameraRect.pivot = new Vector2(1, 1);
        cameraRect.anchoredPosition = new Vector2(-78, -22);
        cameraRect.sizeDelta = new Vector2(150, 120);
        Image cameraImage = camera.GetComponent<Image>();
        cameraImage.sprite = LoadSprite("Decoration/icon_cctv.png");
        cameraImage.preserveAspect = true;
        cameraImage.raycastTarget = false;

        RectTransform designRect = (RectTransform)root.transform.Find("DesignRoot");
        designRect.anchorMin = designRect.anchorMax = new Vector2(.5f, .5f);
        designRect.pivot = new Vector2(.5f, .5f);
        designRect.sizeDelta = new Vector2(1920, 1080);
        designRect.anchoredPosition = Vector2.zero;
    }

    private static void ReplaceStaticButtons(GameObject root, Button wide, Button inset, Button compact, Font font)
    {
        Button[] sourceButtons = root.GetComponentsInChildren<Button>(true);
        for (int i = 0; i < sourceButtons.Length; i++)
        {
            Button oldButton = sourceButtons[i];
            if (oldButton == null) continue;
            string name = oldButton.name;
            string labelText = oldButton.GetComponentInChildren<Text>(true)?.text ?? name;
            bool useWide = name.StartsWith("Main", StringComparison.Ordinal);
            bool useInset = name.StartsWith("Pause", StringComparison.Ordinal) || name.StartsWith("GameOver", StringComparison.Ordinal);
            Button prefab = useWide ? wide : useInset ? inset : compact;
            Color labelColor = useInset ? new Color32(232, 232, 226, 255) : new Color32(12, 12, 12, 255);
            Transform parent = oldButton.transform.parent;
            int sibling = oldButton.transform.GetSiblingIndex();
            RectTransform oldRect = (RectTransform)oldButton.transform;

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab.gameObject);
            instance.transform.SetParent(parent, false);
            instance.name = name;
            RectTransform newRect = (RectTransform)instance.transform;
            CopyRect(oldRect, newRect);
            instance.transform.SetSiblingIndex(sibling);
            Text label = instance.GetComponentInChildren<Text>(true);
            if (label != null)
            {
                label.text = labelText.ToUpperInvariant();
                label.font = font;
                label.color = labelColor;
                label.fontStyle = FontStyle.Bold;
                label.raycastTarget = false;
            }
            UnityEngine.Object.DestroyImmediate(oldButton.gameObject);
        }
    }

    private static void StylePanel(GameObject root, string path, Sprite background)
    {
        Transform panel = root.transform.Find("DesignRoot/" + path);
        if (panel == null) return;
        Image image = panel.GetComponent<Image>();
        image.sprite = null;
        image.type = Image.Type.Simple;
        image.color = new Color32(7, 11, 14, 220);
        image.raycastTarget = true;
    }

    private static void StyleUnifiedMenu(GameObject root, Font headingFont)
    {
        if (root == null) return;

        foreach (string path in new[] { "DesignRoot/LoadGamePanel", "DesignRoot/SettingsPanel", "DesignRoot/GameOverMenu" })
        {
            Transform panel = root.transform.Find(path);
            if (panel != null) StyleFlat(panel.GetComponent<Image>(), new Color32(7, 11, 14, 220));
        }

        Transform pause = root.transform.Find("PauseMenu");
        if (pause != null)
        {
            StyleFlat(pause.GetComponent<Image>(), new Color(0, 0, 0, .48f));
            Transform card = pause.Find("PausePanel");
            if (card != null) StyleFlat(card.GetComponent<Image>(), Color.clear);
            foreach (Transform child in pause.GetComponentsInChildren<Transform>(true))
                if (child.name.StartsWith("Tape", StringComparison.Ordinal) || child.name == "Frame")
                    child.gameObject.SetActive(false);
        }

        foreach (Text text in root.GetComponentsInChildren<Text>(true))
        {
            bool heading = text.name == "Header" || text.name.EndsWith("Title", StringComparison.Ordinal) ||
                text.name.EndsWith("Label", StringComparison.Ordinal) || text.name.EndsWith("Section", StringComparison.Ordinal) ||
                (text.transform.parent != null && text.transform.parent.GetComponent<Button>() != null);
            if (headingFont != null) text.font = headingFont;
            text.fontStyle = FontStyle.Normal;
            if (!heading) continue;
            text.color = text.name == "DialogTitle" ? new Color32(176, 31, 35, 255) : new Color32(245, 245, 239, 255);
            if (text.name == "Header") text.fontSize = 112;
            else if (text.name.EndsWith("Title", StringComparison.Ordinal)) text.fontSize = 88;
            else if (text.name.EndsWith("Label", StringComparison.Ordinal)) text.fontSize = 48;
            else if (text.name.EndsWith("Section", StringComparison.Ordinal)) text.fontSize = 56;
            text.raycastTarget = false;
        }

        foreach (Button button in root.GetComponentsInChildren<Button>(true))
        {
            if (button.name.StartsWith("SettingsTab", StringComparison.Ordinal))
            {
                StyleSettingsTab(button, headingFont);
                continue;
            }
            if (button.name.StartsWith("Main", StringComparison.Ordinal)) continue;
            if (button.GetComponent<SaveSlotCardView>() != null)
            {
                StyleSaveCard(button.gameObject, headingFont);
                continue;
            }
            StyleMenuButton(button, headingFont);
        }

        foreach (Slider slider in root.GetComponentsInChildren<Slider>(true))
        {
            StyleFlat(slider.GetComponent<Image>(), new Color32(31, 42, 47, 255));
            if (slider.fillRect != null) StyleFlat(slider.fillRect.GetComponent<Image>(), new Color32(139, 16, 18, 255));
            if (slider.targetGraphic is Image handle) StyleFlat(handle, new Color32(218, 222, 218, 255));
        }

        foreach (Dropdown dropdown in root.GetComponentsInChildren<Dropdown>(true))
        {
            StyleFlat(dropdown.GetComponent<Image>(), Color.white);
            StyleRedTint(dropdown);
            Transform template = dropdown.transform.Find("Template");
            if (template != null) StyleFlat(template.GetComponent<Image>(), new Color32(10, 16, 20, 255));
            Transform item = template != null ? template.Find("Viewport/Content/Item") : null;
            if (item != null && item.GetComponent<Toggle>() is Toggle option) StyleRedTint(option);
        }
    }

    private static void StyleSaveCard(GameObject root, Font headingFont)
    {
        Image card = root.GetComponent<Image>();
        StyleFlat(card, Color.white);
        if (root.transform.Find("ReadingSurface")?.GetComponent<Image>() is Image reading) reading.enabled = false;
        if (root.transform.Find("FolderTab") is Transform tab) tab.gameObject.SetActive(false);
        if (root.transform.Find("SelectedOverlay")?.GetComponent<Image>() is Image marker)
        {
            marker.sprite = null;
            marker.type = Image.Type.Simple;
            marker.color = Color.clear;
            RectTransform rect = marker.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0, .5f);
            rect.anchoredPosition = new Vector2(12, 0);
            rect.sizeDelta = new Vector2(5, 0);
        }
        if (root.transform.Find("Title")?.GetComponent<Text>() is Text title)
        {
            if (headingFont != null) title.font = headingFont;
            title.color = new Color32(255, 255, 250, 255);
            title.fontSize = 58;
        }
        if (root.transform.Find("Badge")?.GetComponent<Text>() is Text badge)
        {
            if (headingFont != null) badge.font = headingFont;
            badge.color = new Color32(245, 247, 245, 255);
            badge.fontSize = 42;
        }
        if (root.transform.Find("Details")?.GetComponent<Text>() is Text details)
        {
            if (headingFont != null) details.font = headingFont;
            details.color = new Color32(245, 247, 245, 255);
            details.fontSize = 40;
        }
        if (root.GetComponent<Button>() is Button button)
        {
            button.transition = Selectable.Transition.ColorTint;
            ColorBlock colors = button.colors;
            colors.normalColor = new Color32(26, 35, 41, 250);
            colors.highlightedColor = Color.white;
            colors.selectedColor = Color.white;
            colors.pressedColor = new Color32(55, 8, 10, 255);
            colors.disabledColor = new Color32(90, 94, 94, 255);
            colors.fadeDuration = 0f;
            button.colors = colors;
        }
    }

    private static void StyleSettingsTab(Button button, Font headingFont)
    {
        if (button == null) return;
        Image surface = button.transform.Find("Surface")?.GetComponent<Image>() ?? button.targetGraphic as Image;
        if (surface != null)
        {
            surface.sprite = null;
            surface.color = Color.clear;
            surface.raycastTarget = false;
            button.targetGraphic = surface;
        }
        button.transition = Selectable.Transition.None;
        Text label = button.GetComponentInChildren<Text>(true);
        if (label == null) return;
        if (headingFont != null) label.font = headingFont;
        label.fontStyle = FontStyle.Normal;
        label.fontSize = 56;
        label.alignment = TextAnchor.MiddleCenter;
        label.color = new Color32(210, 210, 208, 255);
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.rectTransform.offsetMin = new Vector2(2, 0);
        label.rectTransform.offsetMax = new Vector2(-2, 0);
    }

    private static Transform FindChild(Transform parent, string childName)
    {
        Transform[] children = parent.GetComponentsInChildren<Transform>(true);
        for (int i = 1; i < children.Length; i++)
            if (children[i].name == childName) return children[i];
        return null;
    }

    private static void StyleMenuButton(Button button, Font headingFont)
    {
        if (button == null) return;
        Image surface = button.transform.Find("Surface")?.GetComponent<Image>() ?? (button.targetGraphic as Image);
        StyleFlat(surface, Color.white);
        button.targetGraphic = surface;
        button.transition = Selectable.Transition.ColorTint;
        ColorBlock colors = button.colors;
        colors.normalColor = new Color(1, 1, 1, 0);
        colors.highlightedColor = colors.selectedColor = new Color32(139, 16, 18, 230);
        colors.pressedColor = new Color32(90, 8, 10, 255);
        colors.disabledColor = new Color(1, 1, 1, 0);
        colors.fadeDuration = 0f;
        button.colors = colors;
        Text label = button.GetComponentInChildren<Text>(true);
        if (label == null) return;
        if (headingFont != null) label.font = headingFont;
        label.color = new Color32(245, 245, 239, 255);
        label.fontSize = 56;
        label.fontStyle = FontStyle.Normal;
        label.alignment = TextAnchor.MiddleLeft;
        RectTransform rect = label.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(18, 0);
        rect.offsetMax = new Vector2(-14, 0);
    }

    private static void StyleRedTint(Selectable selectable)
    {
        if (selectable == null) return;
        selectable.transition = Selectable.Transition.ColorTint;
        ColorBlock colors = selectable.colors;
        colors.normalColor = new Color32(16, 24, 28, 255);
        colors.highlightedColor = colors.selectedColor = new Color32(139, 16, 18, 255);
        colors.pressedColor = new Color32(90, 8, 10, 255);
        colors.disabledColor = new Color32(70, 75, 78, 255);
        colors.fadeDuration = 0f;
        selectable.colors = colors;
    }

    private static void StyleFlat(Image image, Color color)
    {
        if (image == null) return;
        image.sprite = null;
        image.overrideSprite = null;
        image.type = Image.Type.Simple;
        image.color = color;
    }

    private static void StylePause(GameObject root)
    {
        Transform pause = root.transform.Find("PauseMenu");
        Image overlay = pause.GetComponent<Image>();
        overlay.sprite = null;
        overlay.color = new Color(0, 0, 0, .48f);
        overlay.raycastTarget = true;

        Transform card = pause.Find("PausePanel");
        Image surface = card.GetComponent<Image>();
        surface.sprite = null;
        surface.type = Image.Type.Simple;
        surface.color = Color.clear;
        surface.raycastTarget = true;
    }

    private static void AddTape(Transform parent, string name, Sprite sprite, Vector2 anchor, Vector2 pivot,
        Vector2 position, Vector2 size)
    {
        GameObject tape = AddImageObject(parent, name, sprite, anchor, anchor, position, size);
        RectTransform rect = (RectTransform)tape.transform;
        rect.pivot = pivot;
        tape.GetComponent<Image>().preserveAspect = true;
        tape.GetComponent<Image>().raycastTarget = false;
        tape.transform.SetAsLastSibling();
    }

    private static void StyleSettings(GameObject root, Font font)
    {
        Transform settings = root.transform.Find("DesignRoot/SettingsPanel");
        if (settings == null) return;

        Transform value = FindChild(settings, "SensitivityValue");
        if (value != null) StyleFlat(value.GetComponent<Image>(), new Color32(16, 24, 28, 255));

        Slider[] sliders = settings.GetComponentsInChildren<Slider>(true);
        for (int i = 0; i < sliders.Length; i++)
        {
            Slider slider = sliders[i];
            StyleFlat(slider.GetComponent<Image>(), new Color32(31, 42, 47, 255));
            Image fill = slider.fillRect != null ? slider.fillRect.GetComponent<Image>() : null;
            if (fill != null)
            {
                StyleFlat(fill, new Color32(139, 16, 18, 255));
                fill.raycastTarget = false;
            }
            Image handle = slider.targetGraphic as Image;
            if (handle != null) StyleFlat(handle, new Color32(218, 222, 218, 255));
            Transform[] children = slider.GetComponentsInChildren<Transform>(true);
            for (int child = 0; child < children.Length; child++)
                if (children[child].name == "Tick") children[child].gameObject.SetActive(false);
        }

        Dropdown[] dropdowns = settings.GetComponentsInChildren<Dropdown>(true);
        for (int i = 0; i < dropdowns.Length; i++)
        {
            Dropdown dropdown = dropdowns[i];
            Image rootImage = dropdown.GetComponent<Image>();
            StyleFlat(rootImage, new Color32(16, 24, 28, 255));
            dropdown.targetGraphic = rootImage;
            StyleRedTint(dropdown);

            Transform arrow = dropdown.transform.Find("Arrow");
            if (arrow != null)
            {
                Image arrowImage = arrow.GetComponent<Image>();
                arrowImage.sprite = LoadSprite("Settings/dropdown_arrow_down.png");
                arrowImage.preserveAspect = true;
                arrowImage.raycastTarget = false;
            }

            Transform template = dropdown.transform.Find("Template");
            if (template == null) continue;
            StyleFlat(template.GetComponent<Image>(), new Color32(10, 16, 20, 255));
            template.GetComponent<Image>().raycastTarget = true;
            Transform item = template.Find("Viewport/Content/Item");
            if (item != null)
            {
                Image row = item.GetComponent<Image>();
                row.sprite = null;
                row.color = Color.white;
                row.raycastTarget = true;
                Toggle toggle = item.GetComponent<Toggle>();
                toggle.targetGraphic = row;
                StyleRedTint(toggle);
                SetTextFonts(item.gameObject, font);
            }

            Transform scrollbar = template.Find("Scrollbar");
            if (scrollbar != null)
            {
                StyleSliced(scrollbar.GetComponent<Image>(), LoadSprite("Settings/scrollbar_track.png"));
                Transform handle = scrollbar.Find("Sliding Area/Handle");
                if (handle != null) StyleSliced(handle.GetComponent<Image>(), LoadSprite("Settings/scrollbar_thumb.png"));
            }
        }
    }

    private static void AddSliderTicks(Transform slider, Sprite sprite)
    {
        const int count = 14;
        for (int i = 0; i < count; i++)
        {
            float x = (i + 1f) / (count + 1f);
            GameObject tick = new GameObject("Tick", typeof(RectTransform), typeof(Image));
            tick.transform.SetParent(slider, false);
            RectTransform rect = (RectTransform)tick.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(x, .5f);
            rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = new Vector2(4, 48);
            Image image = tick.GetComponent<Image>();
            image.sprite = sprite;
            image.preserveAspect = true;
            image.raycastTarget = false;
        }
    }

    private static void SetPanelActiveStates(GameObject root)
    {
        root.transform.Find("BackgroundRoot").gameObject.SetActive(true);
        root.transform.Find("DesignRoot/MainPanel").gameObject.SetActive(true);
        root.transform.Find("DesignRoot/LoadGamePanel").gameObject.SetActive(false);
        root.transform.Find("DesignRoot/SettingsPanel").gameObject.SetActive(false);
        root.transform.Find("PauseMenu").gameObject.SetActive(false);
        root.transform.Find("DesignRoot/GameOverMenu").gameObject.SetActive(false);
    }

    private static void SetAllTextFonts(GameObject root, Font font)
    {
        root.transform.Find("BackgroundRoot/MainStill")?.SetAsFirstSibling();
        root.transform.Find("BackgroundRoot/MainVideo")?.SetSiblingIndex(1);
        foreach (Image image in root.GetComponentsInChildren<Image>(true))
            if (image.sprite != null && image.sprite.border != Vector4.zero)
            {
                image.type = Image.Type.Sliced;
                image.pixelsPerUnitMultiplier = 4f;
            }
        Text[] texts = root.GetComponentsInChildren<Text>(true);
        for (int i = 0; i < texts.Length; i++)
        {
            texts[i].font = font;
            texts[i].raycastTarget = false;
            Text text = texts[i];
            text.color = text.color.grayscale < .25f ? new Color32(16, 16, 16, 255) : new Color32(245, 245, 239, 255);
            text.fontSize = Mathf.Max(text.fontSize, 26);
            text.fontStyle = FontStyle.Normal;
            if (text.name == "Header" || text.name == "GameOverTitle") text.fontSize = 48;
            if (text.name == "Subtitle") text.fontSize = 32;
            if (text.name == "Tagline" || text.name == "Atmosphere")
            {
                Shadow shadow = text.GetComponent<Shadow>();
                if (shadow == null) shadow = text.gameObject.AddComponent<Shadow>();
                shadow.effectColor = Color.black;
                shadow.effectDistance = new Vector2(2f, -2f);
                shadow.useGraphicAlpha = true;
            }
            if (text.name == "Version" || text.name == "SensitivityRange")
            {
                text.fontSize = 22;
                text.color = new Color32(210, 210, 208, 255);
            }
            if (text.name == "SaveAvailability" || text.name == "Status") text.fontSize = 24;
            if (text.transform.parent != null && text.transform.parent.GetComponent<Button>() != null)
                text.fontSize = 32;
        }

        foreach (Button button in root.GetComponentsInChildren<Button>(true))
        {
            Transform child = button.transform.Find("Surface");
            if (child == null) continue;
            Image surface = child.GetComponent<Image>();
            surface.overrideSprite = null;
            surface.color = Color.white;
            surface.type = Image.Type.Sliced;
            surface.pixelsPerUnitMultiplier = 4f;
            button.targetGraphic = surface;
            SpriteState state = button.spriteState;
            state.selectedSprite = state.highlightedSprite;
            button.spriteState = state;
            Transform overlay = button.transform.Find("StateOverlay");
            if (overlay != null) overlay.gameObject.SetActive(false);
            Text label = button.GetComponentInChildren<Text>(true);
            if (label != null)
                label.color = surface.sprite != null && surface.sprite.name.StartsWith("btn_b_", StringComparison.Ordinal)
                    ? new Color32(245, 245, 239, 255) : new Color32(16, 16, 16, 255);
        }

        foreach (Dropdown dropdown in root.GetComponentsInChildren<Dropdown>(true))
        {
            Image backing = dropdown.transform.Find("CaptionBacking")?.GetComponent<Image>();
            if (backing == null)
                backing = AddImageChild(dropdown.transform, "CaptionBacking", null,
                    new Vector2(.025f, .12f), new Vector2(.87f, .88f));
            backing.color = new Color(0f, 0f, 0f, .86f);
            backing.transform.SetAsFirstSibling();
        }

        if (root.GetComponent<SaveSlotCardView>() != null)
        {
            Image backing = root.transform.Find("ReadingSurface")?.GetComponent<Image>();
            if (backing == null)
                backing = AddImageChild(root.transform, "ReadingSurface", null,
                    new Vector2(.035f, .10f), new Vector2(.965f, .90f));
            backing.color = new Color32(242, 242, 237, 242);
            backing.transform.SetSiblingIndex(2);
            root.transform.Find("Title").GetComponent<Text>().fontSize = 58;
            root.transform.Find("Badge").GetComponent<Text>().fontSize = 42;
            root.transform.Find("Details").GetComponent<Text>().fontSize = 40;
        }
    }

    private static void SetTextFonts(GameObject root, Font font)
    {
        Text[] texts = root.GetComponentsInChildren<Text>(true);
        for (int i = 0; i < texts.Length; i++) texts[i].font = font;
    }

    private static void StyleSliced(Image image, Sprite sprite)
    {
        if (image == null) return;
        image.sprite = sprite;
        image.type = sprite != null && sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
        image.pixelsPerUnitMultiplier = 4f;
        image.color = Color.white;
    }

    private static Image AddImageChild(Transform parent, string name, Sprite sprite,
        Vector2? anchorMin = null, Vector2? anchorMax = null, Vector2? position = null, Vector2? size = null)
    {
        GameObject child = new GameObject(name, typeof(RectTransform), typeof(Image));
        child.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)child.transform;
        rect.anchorMin = anchorMin ?? Vector2.zero;
        rect.anchorMax = anchorMax ?? Vector2.one;
        rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = position ?? Vector2.zero;
        rect.sizeDelta = size ?? Vector2.zero;
        Image image = child.GetComponent<Image>();
        image.sprite = sprite;
        image.color = Color.white;
        image.raycastTarget = false;
        return image;
    }

    private static GameObject AddImageObject(Transform parent, string name, Sprite sprite,
        Vector2 anchorMin, Vector2 anchorMax, Vector2 position, Vector2 size)
    {
        GameObject imageObject = new GameObject(name, typeof(RectTransform), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)imageObject.transform;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        Image image = imageObject.GetComponent<Image>();
        image.sprite = sprite;
        image.color = Color.white;
        image.raycastTarget = false;
        return imageObject;
    }

    private static Text AddTextChild(Transform parent, string name, string value, Font font, Color color,
        int size, FontStyle style, Vector2 anchorMin, Vector2 anchorMax, TextAnchor alignment)
    {
        GameObject child = new GameObject(name, typeof(RectTransform), typeof(Text));
        child.transform.SetParent(parent, false);
        RectTransform rect = (RectTransform)child.transform;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        Text text = child.GetComponent<Text>();
        text.font = font;
        text.text = value;
        text.fontSize = size;
        text.fontStyle = style;
        text.color = color;
        text.alignment = alignment;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;
        return text;
    }

    private static void CopyRect(RectTransform from, RectTransform to)
    {
        to.anchorMin = from.anchorMin;
        to.anchorMax = from.anchorMax;
        to.pivot = from.pivot;
        to.anchoredPosition = from.anchoredPosition;
        to.sizeDelta = from.sizeDelta;
        to.localRotation = from.localRotation;
        to.localScale = from.localScale;
        to.offsetMin = from.offsetMin;
        to.offsetMax = from.offsetMax;
    }

    private static void SetWhiteButtonColors(Selectable selectable)
    {
        ColorBlock colors = selectable.colors;
        colors.normalColor = colors.highlightedColor = colors.selectedColor = Color.white;
        colors.pressedColor = colors.disabledColor = Color.white;
        colors.fadeDuration = .08f;
        selectable.colors = colors;
    }

    private static void SetButtonSprites(SerializedObject serialized, string groupName, string pathPrefix)
    {
        SerializedProperty group = serialized.FindProperty(groupName);
        if (group == null) throw new InvalidOperationException("Missing view property: " + groupName);
        group.FindPropertyRelative("normal").objectReferenceValue = LoadSprite(pathPrefix + "normal.png");
        group.FindPropertyRelative("hover").objectReferenceValue = LoadSprite(pathPrefix + "hover.png");
        group.FindPropertyRelative("pressed").objectReferenceValue = LoadSprite(pathPrefix + "pressed.png");
        group.FindPropertyRelative("disabled").objectReferenceValue = LoadSprite(pathPrefix + "disabled.png");
    }

    private static void SetObject(SerializedObject serialized, string propertyName, UnityEngine.Object value)
    {
        SerializedProperty property = serialized.FindProperty(propertyName);
        if (property == null) throw new InvalidOperationException("Missing serialized property: " + propertyName);
        property.objectReferenceValue = value;
    }

    private static GameObject SavePrefab(GameObject root, string path)
    {
        PrefabUtility.SaveAsPrefabAsset(root, path);
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (asset == null) throw new InvalidOperationException("Unity did not create prefab: " + path);
        return asset;
    }

    private static void AssignSceneReference(MenuScreenView prefab)
    {
        if (prefab == null) throw new InvalidOperationException("MenuScreenUI prefab is missing after save.");
        bool openedHere = false;
        Scene scene = default;
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene loaded = SceneManager.GetSceneAt(i);
            if (loaded.path == ScenePath)
            {
                scene = loaded;
                break;
            }
        }

        if (!scene.IsValid())
        {
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            openedHere = true;
        }

        try
        {
            if (scene.isDirty)
            {
                Debug.LogWarning("[HorrorMenuAssetBuilder] SampleScene has unsaved edits; its prefab reference was left unchanged.");
                return;
            }

            DayBootstrapper[] bootstrappers = GetComponentsInScene<DayBootstrapper>(scene);
            if (bootstrappers.Length != 1)
                throw new InvalidOperationException("SampleScene must contain exactly one DayBootstrapper; found " + bootstrappers.Length + ".");

            SerializedObject serialized = new SerializedObject(bootstrappers[0]);
            SerializedProperty property = serialized.FindProperty("menuViewPrefab");
            if (property == null) throw new InvalidOperationException("DayBootstrapper.menuViewPrefab is missing.");
            if (property.objectReferenceValue == prefab) return;
            property.objectReferenceValue = prefab;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("Unity could not save the SampleScene menu prefab reference.");
        }
        finally
        {
            if (openedHere) EditorSceneManager.CloseScene(scene, true);
        }
    }

    private static T[] GetComponentsInScene<T>(Scene scene) where T : Component
    {
        System.Collections.Generic.List<T> components = new System.Collections.Generic.List<T>();
        GameObject[] roots = scene.GetRootGameObjects();
        for (int i = 0; i < roots.Length; i++) components.AddRange(roots[i].GetComponentsInChildren<T>(true));
        return components.ToArray();
    }
}

internal sealed class HorrorMenuTextureImporter : AssetPostprocessor
{
    private void OnPreprocessTexture()
    {
        if (!assetPath.StartsWith(HorrorMenuAssetBuilderTexturePath.Root, StringComparison.Ordinal)) return;
        TextureImporter importer = (TextureImporter)assetImporter;
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = 100f;
        importer.alphaIsTransparency = true;
        importer.isReadable = false;
        importer.mipmapEnabled = false;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Bilinear;
        importer.npotScale = TextureImporterNPOTScale.None;
        importer.maxTextureSize = 4096;
        bool largeAtmosphere = assetPath.Contains("/Backgrounds/") || assetPath.Contains("/Overlays/");
        importer.textureCompression = largeAtmosphere ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Uncompressed;
        importer.compressionQuality = 100;
        importer.spriteBorder = BorderFor(Path.GetFileNameWithoutExtension(assetPath));
        TextureImporterSettings settings = new TextureImporterSettings();
        importer.ReadTextureSettings(settings);
        settings.spriteMeshType = SpriteMeshType.FullRect;
        importer.SetTextureSettings(settings);
    }

    private static Vector4 BorderFor(string name)
    {
        if (name.StartsWith("btn_a_", StringComparison.Ordinal)) return new Vector4(96, 48, 96, 48);
        if (name.StartsWith("btn_b_", StringComparison.Ordinal)) return new Vector4(64, 36, 64, 36);
        if (name.StartsWith("btn_c_", StringComparison.Ordinal)) return new Vector4(80, 48, 80, 48);
        if (name.StartsWith("btn_focus_outline_wide", StringComparison.Ordinal)) return new Vector4(96, 48, 96, 48);
        if (name.StartsWith("btn_focus_outline_compact", StringComparison.Ordinal)) return new Vector4(80, 48, 80, 48);
        if (name.StartsWith("save_card_", StringComparison.Ordinal) && name != "save_card_folder_tab") return new Vector4(120, 60, 120, 60);
        if (name.StartsWith("dropdown_", StringComparison.Ordinal) && !name.Contains("arrow") && !name.Contains("item")) return new Vector4(64, 32, 64, 32);
        if (name == "pause_panel_surface" || name == "pause_panel_frame") return new Vector4(140, 140, 140, 140);
        if (name == "value_field_bg") return new Vector4(28, 24, 28, 24);
        if (name == "slider_track" || name == "slider_fill") return new Vector4(16, 24, 16, 24);
        if (name.StartsWith("scrollbar_", StringComparison.Ordinal)) return new Vector4(10, 10, 10, 10);
        return Vector4.zero;
    }
}

internal static class HorrorMenuAssetBuilderTexturePath
{
    public const string Root = "Assets/_Project/Textures/UI/NightShiftJanitor/";
}
