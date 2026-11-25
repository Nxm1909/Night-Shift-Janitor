using System;
using System.Collections;
using System.Linq;
using System.Globalization;
using NightShiftJanitor.Core;
using NightShiftJanitor.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.TestTools;
using UnityEditor;
using UnityEditor.SceneManagement;

public sealed class MenuScreenControllerTests
{
    [Test]
    public void LiveBackground_HidesOpaqueBackgroundAndRestoresFallback()
    {
        var root = new GameObject("Background", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(MenuBackgroundPresenter));
        try
        {
            var background = root.GetComponent<Image>();
            var presenter = root.GetComponent<MenuBackgroundPresenter>();
            presenter.SetLiveBackground(true);
            Assert.That(background.enabled, Is.False);
            presenter.SetLiveBackground(false);
            Assert.That(background.enabled, Is.True);
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    [Test]
    public void AuthoredButtons_HaveAVisibleNormalSprite()
    {
        foreach (string path in new[] { "Assets/_Project/Prefabs/UI/Menu/MenuScreenUI.prefab", "Assets/_Project/Prefabs/UI/Menu/SaveSlotCard.prefab" })
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.That(prefab, Is.Not.Null, path);
            foreach (Button button in prefab.GetComponentsInChildren<Button>(true))
            {
                Image normal = button.targetGraphic as Image;
                Assert.That(normal, Is.Not.Null, button.name);
                Assert.That(normal.sprite, Is.Not.Null, button.name + " must not render a blank white Normal overlay.");
                Assert.That(normal.gameObject.activeSelf, Is.True, button.name);
            }
        }
    }

    [UnityTest]
    public IEnumerator Initialize_CreatesVietnameseMenusWithValidFonts() =>
        VerifyInPlayMode(0, "Trò chơi mới", "Tải trò chơi", "Cài đặt", "Thoát trò chơi");

    [UnityTest]
    public IEnumerator Initialize_CreatesEnglishMenusWithValidFonts() =>
        VerifyInPlayMode(1, "New Game", "Load Game", "Settings", "Quit Game");

    [UnityTest]
    public IEnumerator MenuActorsTriggerOncePerMusicGlitch()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var root = new GameObject("Menu music cue test");
        root.AddComponent<AudioListener>();
        root.AddComponent<Camera>();
        var music = root.AddComponent<AudioSource>();
        var timeline = root.AddComponent<MenuMusicTimeline>();
        var atmosphere = root.AddComponent<MenuAtmosphereController>();
        var clip = AudioClip.Create("Cue clock", 120 * 22050, 1, 22050, false);
        music.clip = clip;
        timeline.Configure(music, null);
        atmosphere.SetMusicTimeline(timeline);
        var lastActor = typeof(MenuAtmosphereController).GetField("_lastActor",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        try
        {
            Assert.That(timeline.StartTimeline(), Is.True);
            atmosphere.SetMenuVisible(true);
            yield return null;
            music.timeSamples = 12 * clip.frequency;
            yield return null;
            yield return null;
            Assert.That(lastActor.GetValue(atmosphere), Is.Null);

            music.timeSamples = 31 * clip.frequency;
            yield return null;
            yield return null;
            var first = lastActor.GetValue(atmosphere);
            Assert.That(first, Is.Not.Null);

            music.timeSamples = Mathf.RoundToInt(31.4f * clip.frequency);
            yield return null;
            yield return null;
            Assert.That(lastActor.GetValue(atmosphere), Is.EqualTo(first));

            music.timeSamples = 37 * clip.frequency;
            yield return null;
            yield return null;
            Assert.That(lastActor.GetValue(atmosphere), Is.Not.EqualTo(first));
        }
        finally
        {
            atmosphere.SetMenuVisible(false);
            timeline.StopTimeline();
            UnityEngine.Object.Destroy(root);
            UnityEngine.Object.Destroy(clip);
        }
    }

    [UnityTearDown]
    public IEnumerator LeavePlayMode()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    private static IEnumerator VerifyInPlayMode(
        int language, string newGame, string load, string settings, string quit)
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        yield return null;
        yield return null;
        float deadline = Time.realtimeSinceStartup + 20f;
        // EnterPlayMode can resume before SubsystemRegistration has reset static tasks.
        while (!NightShiftJanitor.Localization.GameLocalization.InitializeAsync().IsCompleted && Time.realtimeSinceStartup < deadline)
            yield return null;
        Assert.That(NightShiftJanitor.Localization.GameLocalization.InitializeAsync().IsCompletedSuccessfully, Is.True);
        NightShiftJanitor.Localization.GameLocalization.SetLanguage(language);
        yield return VerifyMenus(language, newGame, load, settings, quit);
    }

    private static IEnumerator VerifyMenus(
        int language, string newGame, string load, string settings, string quit)
    {
        string[] keys = { "NSJ.Settings.Language", "NSJ.Settings.ResolutionWidth", "NSJ.Settings.ResolutionHeight" };
        bool[] existed = keys.Select(PlayerPrefs.HasKey).ToArray();
        int[] previous = keys.Select(key => PlayerPrefs.GetInt(key)).ToArray();
        float volume = AudioListener.volume;
        const string sensitivityKey = "NSJ.Settings.Sensitivity";
        bool hadSensitivity = PlayerPrefs.HasKey(sensitivityKey);
        float previousSensitivity = PlayerPrefs.GetFloat(sensitivityKey);
        bool hadVolume = PlayerPrefs.HasKey("NSJ.Settings.Volume");
        float previousVolume = PlayerPrefs.GetFloat("NSJ.Settings.Volume");
        GameObject root = null;
        SaveManager.SetSaveService(new EmptySaveService());
        try
        {
            PlayerPrefs.SetInt(keys[0], language);
            PlayerPrefs.SetInt(keys[1], 0);
            PlayerPrefs.SetInt(keys[2], 0);
            PlayerPrefs.SetFloat(sensitivityKey, 1f);
            root = new GameObject("MenuRegressionTest");
            MenuScreenController menu = root.AddComponent<MenuScreenController>();
            MenuScreenView prefab = AssetDatabase.LoadAssetAtPath<MenuScreenView>("Assets/_Project/Prefabs/UI/Menu/MenuScreenUI.prefab");
            Assert.That(prefab, Is.Not.Null, "The authored horror menu prefab must be available to regression tests.");
            menu.ConfigureViewPrefab(prefab);
            Assert.DoesNotThrow(() => menu.Initialize(null));

            Transform main = root.GetComponentsInChildren<Transform>(true).Single(t => t.name == "MainPanel");
            Button[] buttons = main.GetComponentsInChildren<Button>(true);
            Assert.That(main.gameObject.activeSelf, Is.True);
            Assert.That(buttons.Select(b => b.GetComponentInChildren<Text>().text),
                Is.EquivalentTo(new[] { newGame, load, settings, quit }.Select(label => label.ToUpperInvariant())));

            buttons.Single(b => b.GetComponentInChildren<Text>().text == settings.ToUpperInvariant()).onClick.Invoke();
            yield return null; // uGUI Dropdown initializes its fade runner in Start, not Awake.
            Assert.That(root.GetComponentsInChildren<Transform>(true)
                .Single(t => t.name == "SettingsPanel").gameObject.activeSelf, Is.True);
            VerifySensitivityControls(root);
            VerifySettingsFunctions(menu, language);
            if (!Application.isBatchMode)
                yield return VerifyResolutionConfirmation(menu, language);
            main = FindMenuElement(menu, "MainPanel");
            buttons = main.GetComponentsInChildren<Button>(true);
            buttons.Single(b => b.GetComponentInChildren<Text>().text == load.ToUpperInvariant()).onClick.Invoke();
            Assert.That(FindMenuElement(menu, "LoadGamePanel").gameObject.activeSelf, Is.True);
            buttons.Single(b => b.GetComponentInChildren<Text>().text == quit.ToUpperInvariant()).onClick.Invoke();

            Text[] labels = root.GetComponentsInChildren<Text>(true);
            Assert.That(labels.Length, Is.GreaterThan(20));
            foreach (Text label in labels)
                Assert.That(label.font, Is.Not.Null, label.name + " must have a valid font.");
        }
        finally
        {
            if (root != null) UnityEngine.Object.DestroyImmediate(root);
            AudioListener.volume = volume;
            if (hadSensitivity) PlayerPrefs.SetFloat(sensitivityKey, previousSensitivity);
            else PlayerPrefs.DeleteKey(sensitivityKey);
            if (hadVolume) PlayerPrefs.SetFloat("NSJ.Settings.Volume", previousVolume);
            else PlayerPrefs.DeleteKey("NSJ.Settings.Volume");
            for (int i = 0; i < keys.Length; i++)
                if (existed[i]) PlayerPrefs.SetInt(keys[i], previous[i]);
                else PlayerPrefs.DeleteKey(keys[i]);
            PlayerPrefs.Save();
            SaveManager.UseDefaultSaveService();
        }
    }

    private static GameObject CurrentCanvas(MenuScreenController menu) =>
        (GameObject)typeof(MenuScreenController).GetField("_canvasRoot", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(menu);

    private static Transform FindMenuElement(MenuScreenController menu, string name)
    {
        Transform canvas = CurrentCanvas(menu).transform;
        return canvas.Find(name) ?? canvas.Find("DesignRoot/" + name);
    }

    private static IEnumerator VerifyResolutionConfirmation(MenuScreenController menu, int language)
    {
        int originalWidth = Screen.width, originalHeight = Screen.height;
        int width = originalWidth == 1280 && originalHeight == 720 ? 800 : 1280;
        int height = width == 800 ? 600 : 720;
        try
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Call(menu, "OpenSettings", false);
                Transform panel = FindMenuElement(menu, "SettingsPanel");
                var resolution = panel.GetComponentsInChildren<Dropdown>(true).Single(d => d.options.Count > 2);
                resolution.value = resolution.options.FindIndex(o => o.text == width + " × " + height);
                Assert.That(resolution.value, Is.GreaterThanOrEqualTo(0));
                panel.GetComponentsInChildren<Button>().Single(b => b.GetComponentInChildren<Text>().text == (language == 1 ? "APPLY" : "ÁP DỤNG")).onClick.Invoke();
                float deadline = Time.realtimeSinceStartup + 5f;
                while (CurrentCanvas(menu).transform.Find("ConfirmationDialog") == null && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.That(Screen.width, Is.EqualTo(width));
                Assert.That(Screen.height, Is.EqualTo(height));
                Transform dialog = CurrentCanvas(menu).transform.Find("ConfirmationDialog");
                Assert.That(dialog, Is.Not.Null, "Resolution must show Keep/Revert confirmation.");
                string action = attempt == 0 ? (language == 1 ? "REVERT" : "HOÀN TÁC") : (language == 1 ? "KEEP" : "GIỮ");
                dialog.GetComponentsInChildren<Button>().Single(b => b.GetComponentInChildren<Text>().text == action).onClick.Invoke();
                if (attempt == 0)
                {
                    deadline = Time.realtimeSinceStartup + 5f;
                    while (Screen.width != originalWidth && Time.realtimeSinceStartup < deadline) yield return null;
                    Assert.That(Screen.width, Is.EqualTo(originalWidth));
                    Assert.That(Screen.height, Is.EqualTo(originalHeight));
                    Call(menu, "DiscardSettings");
                }
                else
                {
                    Assert.That(PlayerPrefs.GetInt("NSJ.Settings.ResolutionWidth"), Is.EqualTo(width));
                    Assert.That(PlayerPrefs.GetInt("NSJ.Settings.ResolutionHeight"), Is.EqualTo(height));
                }
                yield return null;
            }
        }
        finally
        {
            typeof(MenuScreenController).Assembly.GetType("NightShiftJanitor.UI.SettingsResolution").GetMethod("Set")
                .Invoke(null, new object[] { originalWidth, originalHeight });
        }
        yield return null;
    }

    private static void Call(MenuScreenController menu, string method, params object[] args) =>
        typeof(MenuScreenController).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(menu, args);

    private static void VerifySettingsFunctions(MenuScreenController menu, int language)
    {
        Transform panel = FindMenuElement(menu, "SettingsPanel");
        var dropdowns = panel.GetComponentsInChildren<Dropdown>(true);
        Assert.That(dropdowns.Single(d => d.options.Count == 2).options.Select(o => o.text), Is.EqualTo(new[] { "Tiếng Việt", "English" }));
        Assert.That(dropdowns.Max(d => d.options.Count), Is.GreaterThan(1));
        foreach (var dropdown in dropdowns)
        {
            dropdown.Show();
            Transform list = dropdown.transform.Find("Dropdown List");
            Assert.That(list, Is.Not.Null);
            var rows = list.GetComponentsInChildren<Toggle>();
            Assert.That(rows.Length, Is.EqualTo(dropdown.options.Count));
            foreach (var row in rows)
            {
                Assert.That(row.GetComponent<RectTransform>().rect.height, Is.EqualTo(42f).Within(.1f));
                Assert.That(row.GetComponent<Image>().color.r, Is.LessThan(.3f), "Dropdown background must remain dark.");
                Assert.That(row.GetComponentInChildren<Text>().text, Is.Not.Empty);
            }
            Assert.That(dropdown.itemImage, Is.Null, "Option images must not overwrite row backgrounds.");
            dropdown.Hide();
        }
        var volume = panel.Find("VolumeSlider").GetComponent<Slider>();
        volume.value = 0;
        Assert.That(AudioListener.volume, Is.Zero);
        volume.value = 23;
        Assert.That(AudioListener.volume, Is.EqualTo(.23f).Within(.001f));
        panel.GetComponentsInChildren<Button>().Single(b => b.GetComponentInChildren<Text>().text == (language == 1 ? "APPLY" : "ÁP DỤNG")).onClick.Invoke();
        Assert.That(PlayerPrefs.GetFloat("NSJ.Settings.Volume"), Is.EqualTo(23f));
        Assert.That(PlayerPrefs.GetFloat("NSJ.Settings.Sensitivity"), Is.EqualTo(1.375f).Within(.001f));
        Call(menu, "OpenSettings", false);
        panel = FindMenuElement(menu, "SettingsPanel");
        panel.GetComponentsInChildren<Button>().Single(b => b.GetComponentInChildren<Text>().text == (language == 1 ? "DEFAULTS" : "MẶC ĐỊNH")).onClick.Invoke();
        panel = FindMenuElement(menu, "SettingsPanel");
        Assert.That(panel.Find("SensitivitySlider").GetComponent<Slider>().value, Is.EqualTo(1f));
        Assert.That(AudioListener.volume, Is.EqualTo(1f));
        Assert.That(NightShiftJanitor.Localization.GameLocalization.Language, Is.EqualTo(language));
        Assert.That(panel.Find("GraphicsLabel").GetComponent<Text>().text, Does.Contain(language == 1 ? "Buy for $200" : "Mua với 200 đô"));
        Call(menu, "DiscardSettings");
        Assert.That(AudioListener.volume, Is.EqualTo(.23f).Within(.001f));
    }

    private static void VerifySensitivityControls(GameObject root)
    {
        Transform settings = root.GetComponentsInChildren<Transform>(true).Single(t => t.name == "SettingsPanel");
        Slider slider = settings.Find("SensitivitySlider").GetComponent<Slider>();
        InputField input = settings.Find("SensitivityValue").GetComponent<InputField>();
        GameObject player = new GameObject("SensitivityPreviewPlayer");
        player.transform.SetParent(root.transform);
        PlayerLook look = player.AddComponent<PlayerLook>();
        Assert.That(slider.wholeNumbers, Is.False);
        Assert.That(slider.minValue, Is.EqualTo(0.01f));
        Assert.That(slider.maxValue, Is.EqualTo(10f));
        foreach (float value in new[] { 0.01f, 1.375f, 10f })
        {
            slider.value = value;
            Assert.That(slider.value, Is.EqualTo(value).Within(0.00001f));
            Assert.That(look.SensitivityMultiplier, Is.EqualTo(value).Within(0.00001f));
            Assert.That(float.Parse(input.text, CultureInfo.InvariantCulture), Is.EqualTo(value).Within(0.00001f));
        }
        string[] edits = { "7.25", "1,25", "99", "0", "NaN", "Infinity", "invalid", "" };
        float[] expected = { 7.25f, 1.25f, 10f, 0.01f, 0.01f, 0.01f, 0.01f, 0.01f };
        for (int i = 0; i < edits.Length; i++)
        {
            input.SetTextWithoutNotify(edits[i]);
            input.onEndEdit.Invoke(edits[i]);
            Assert.That(slider.value, Is.EqualTo(expected[i]).Within(0.00001f), edits[i]);
            Assert.That(look.SensitivityMultiplier, Is.EqualTo(expected[i]).Within(0.00001f), edits[i]);
            Assert.That(float.Parse(input.text, CultureInfo.InvariantCulture), Is.EqualTo(expected[i]).Within(0.00001f));
        }
        slider.value = 1.375f;
        look.ProcessLook(Vector2.right);
        Assert.That(look.transform.localEulerAngles.y, Is.EqualTo(20.625f).Within(0.001f),
            "Sensitivity must still multiply the authored base, without accumulating repeated previews.");
        Assert.That(PlayerPrefs.GetFloat("NSJ.Settings.Sensitivity"), Is.EqualTo(1f),
            "Preview must not commit settings before Apply.");
    }

    private sealed class EmptySaveService : ISaveService
    {
        public string[] ListSaveIds() => Array.Empty<string>();
        public bool Exists(string saveId) => false;
        public long GetLastWriteTimeUtcTicks(string saveId) => 0;
        public string Load(string saveId) => throw new InvalidOperationException("No saves in this test.");
        public void Save(string saveId, string json) => throw new InvalidOperationException("This test must not save.");
        public void Delete(string saveId) => throw new InvalidOperationException("This test must not delete saves.");
    }
}
