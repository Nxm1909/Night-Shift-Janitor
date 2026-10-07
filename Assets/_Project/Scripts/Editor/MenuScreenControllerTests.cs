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
using UnityEditor.SceneManagement;

public sealed class MenuScreenControllerTests
{
    [UnityTest]
    public IEnumerator Initialize_CreatesVietnameseMenusWithValidFonts() =>
        VerifyInPlayMode(0, "Trò chơi mới", "Tải trò chơi", "Cài đặt", "Thoát trò chơi");

    [UnityTest]
    public IEnumerator Initialize_CreatesEnglishMenusWithValidFonts() =>
        VerifyInPlayMode(1, "New Game", "Load Game", "Settings", "Quit Game");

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
        VerifyMenus(language, newGame, load, settings, quit);
    }

    private static void VerifyMenus(
        int language, string newGame, string load, string settings, string quit)
    {
        string[] keys = { "NSJ.Settings.Language", "NSJ.Settings.ResolutionWidth", "NSJ.Settings.ResolutionHeight" };
        bool[] existed = keys.Select(PlayerPrefs.HasKey).ToArray();
        int[] previous = keys.Select(key => PlayerPrefs.GetInt(key)).ToArray();
        float volume = AudioListener.volume;
        const string sensitivityKey = "NSJ.Settings.Sensitivity";
        bool hadSensitivity = PlayerPrefs.HasKey(sensitivityKey);
        float previousSensitivity = PlayerPrefs.GetFloat(sensitivityKey);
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
            Assert.DoesNotThrow(() => menu.Initialize(null));

            Transform main = root.GetComponentsInChildren<Transform>(true).Single(t => t.name == "MainPanel");
            Button[] buttons = main.GetComponentsInChildren<Button>(true);
            Assert.That(main.gameObject.activeSelf, Is.True);
            Assert.That(buttons.Select(b => b.GetComponentInChildren<Text>().text),
                Is.EquivalentTo(new[] { newGame, load, settings, quit }));

            buttons.Single(b => b.GetComponentInChildren<Text>().text == settings).onClick.Invoke();
            Assert.That(root.GetComponentsInChildren<Transform>(true)
                .Single(t => t.name == "SettingsPanel").gameObject.activeSelf, Is.True);
            VerifySensitivityControls(root);
            buttons.Single(b => b.GetComponentInChildren<Text>().text == load).onClick.Invoke();
            Assert.That(root.GetComponentsInChildren<Transform>(true)
                .Single(t => t.name == "LoadGamePanel").gameObject.activeSelf, Is.True);
            buttons.Single(b => b.GetComponentInChildren<Text>().text == quit).onClick.Invoke();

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
            for (int i = 0; i < keys.Length; i++)
                if (existed[i]) PlayerPrefs.SetInt(keys[i], previous[i]);
                else PlayerPrefs.DeleteKey(keys[i]);
            SaveManager.UseDefaultSaveService();
        }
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
