using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NightShiftJanitor.Core;
using NightShiftJanitor.EditorTools;
using NightShiftJanitor.Gameplay;
using NightShiftJanitor.Localization;
using NightShiftJanitor.UI;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.Localization;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Localization.Components;
using UnityEngine.Localization.Settings;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed class LocalizationTests
{
    private bool hadPreference;
    private int oldLanguage;
    private bool remembered;

    [Test]
    public void Tables_HaveBothLocalesAndNoMissingTranslations()
    {
        var collection = LocalizationEditorSettings.GetStringTableCollections().Single(c => c.TableCollectionName == GameLocalization.TableName);
        Assert.That(collection.StringTables.Select(t => t.LocaleIdentifier.Code), Is.EquivalentTo(new[] { "vi", "en" }));
        Assert.That(collection.SharedData.Entries.Count, Is.GreaterThan(100));
        Assert.That(LocalizationSetup.ValidateTables(), Does.StartWith("COMPLETE:"));
        Assert.That(LocalizationSetup.ReadTranslations().Keys.Select(GameLocalization.Key).Distinct().Count(),
            Is.EqualTo(LocalizationSetup.ReadTranslations().Count), "Source-key hash collision.");
    }

    [Test]
    public void StartupSelector_ReadsSavedPreference()
    {
        RememberPreference();
        try
        {
            foreach (int language in new[] { 0, 1, 0 })
            {
                PlayerPrefs.SetInt(GameLocalization.PreferenceKey, language);
                Assert.That(new SavedGameLocaleSelector().GetStartupLocale(LocalizationSettings.AvailableLocales).Identifier.Code,
                    Is.EqualTo(language == 1 ? "en" : "vi"));
            }
        }
        finally { RestorePreference(); }
    }

    [UnityTest]
    public IEnumerator Settings_SwitchBothWays_ApplyDiscard_UpdatesGameplayAndPreservesIds()
    {
        RememberPreference();
        PlayerPrefs.SetInt(GameLocalization.PreferenceKey, 0);
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        yield return new EnterPlayMode();
        // EnterPlayMode can resume before runtime reset hooks/scene Start finish.
        // Do not retain an initialization task from the transitioning domain.
        yield return null;
        yield return null;
        var initialization = GameLocalization.InitializeAsync();
        float deadline = Time.realtimeSinceStartup + 20f;
        while (!initialization.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(initialization.IsCompleted, Is.True, "Localization initialization exceeded 20 seconds.");
        Assert.That(initialization.IsFaulted, Is.False, initialization.Exception?.ToString());
        GameLocalization.SetLanguage(0);
        yield return null;
        var menu = UnityEngine.Object.FindFirstObjectByType<MenuScreenController>();
        var mission = UnityEngine.Object.FindFirstObjectByType<MissionSystem>();
        var preview = UnityEngine.Object.FindFirstObjectByType<MissionPreview>();
        Assert.That(menu, Is.Not.Null);
        var items = AssetDatabase.FindAssets("t:ItemDataSO", new[] { "Assets/_Project/Settings/Items" })
            .Select(guid => AssetDatabase.LoadAssetAtPath<ItemDataSO>(AssetDatabase.GUIDToAssetPath(guid))).ToArray();
        string[] ids = items.Select(item => item.ItemId).ToArray();
        string missionId = mission.CurrentMission.missionId;
        bool accepted = mission.IsAccepted;
        var shop = UnityEngine.Object.FindFirstObjectByType<ShopUIController>(FindObjectsInactive.Include);
        var selectedItem = items.OfType<BuyableItemDataSO>().First(item => item.ItemName == "Đèn pin");
        Invoke(shop, "OnUpdateDetailFrame", selectedItem);
        var summary = UnityEngine.Object.FindFirstObjectByType<EndOfDayPanel>(FindObjectsInactive.Include);
        Invoke(summary, "Show");
        preview.Open();
        Invoke(menu, "OpenSettings", false);
        Dropdown languageDropdown = Field<Dropdown>(menu, "_languageDropdown");
        languageDropdown.value = 1;
        yield return null;
        yield return null;
        Assert.That(GameLocalization.Language, Is.EqualTo(1));
        Assert.That(PlayerPrefs.GetInt(GameLocalization.PreferenceKey), Is.Zero, "Preview must not persist.");
        Assert.That(menu.GetComponentsInChildren<Text>(true).Any(text => text.text == "APPLY"), Is.True);
        Assert.That(items.Any(item => item.ItemName == "Broom"), Is.True);
        Assert.That(Field<TMP_Text>(shop, "txt_itemName").text, Is.EqualTo("Flashlight"));
        Assert.That(Field<TMP_Text>(shop, "txt_itemPrice").text, Is.EqualTo(HudStyle.Money(selectedItem.Price)));
        Assert.That(Field<TMP_Text>(summary, "stressText").text, Does.StartWith("Stress:"));
        Assert.That(GameLocalization.Text("Nhặt 3 lon nước"), Is.EqualTo("Pick up 3 cans"));
        Assert.That(GameLocalization.Text("Nhặt 3 lon nước bỏ vào thùng rác"),
            Is.EqualTo("Pick up 3 cans and put them in the trash bin"));
        Assert.That(preview.GetComponentsInChildren<TMP_Text>(true).Any(text => text.text == "Pick up 3 pieces of trash and put them in the trash bin"), Is.True);
        Assert.That(UnityEngine.Object.FindObjectsByType<LightSwitchInteract>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Any(light => light.InteractionPrompt.Contains("Press E")), Is.True);
        Invoke(menu, "DiscardSettings");
        yield return null;
        Assert.That(GameLocalization.Language, Is.Zero);
        Assert.That(items.Any(item => item.ItemName == "Chổi quét"), Is.True);
        Assert.That(Field<TMP_Text>(shop, "txt_itemName").text, Is.EqualTo("Đèn pin"));
        Assert.That(Field<TMP_Text>(summary, "stressText").text, Does.StartWith("Căng thẳng:"));
        Invoke(menu, "OpenSettings", false);
        Field<Dropdown>(menu, "_languageDropdown").value = 1;
        yield return null;
        Invoke(menu, "CommitSettings");
        Assert.That(PlayerPrefs.GetInt(GameLocalization.PreferenceKey), Is.EqualTo(1));
        Assert.That(new SavedGameLocaleSelector().GetStartupLocale(LocalizationSettings.AvailableLocales).Identifier.Code, Is.EqualTo("en"));
        Field<Dropdown>(menu, "_languageDropdown").value = 0;
        yield return null;
        Invoke(menu, "CommitSettings");
        yield return null;
        Assert.That(GameLocalization.Language, Is.Zero);
        Assert.That(PlayerPrefs.GetInt(GameLocalization.PreferenceKey), Is.Zero);
        Assert.That(items.Select(item => item.ItemId), Is.EqualTo(ids));
        Assert.That(mission.CurrentMission.missionId, Is.EqualTo(missionId));
        Assert.That(mission.IsAccepted, Is.EqualTo(accepted));
        foreach (var localizer in UnityEngine.Object.FindObjectsByType<LocalizeStringEvent>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            Assert.That(localizer.OnUpdateString.GetPersistentEventCount(), Is.EqualTo(1));
            Assert.That(localizer.OnUpdateString.GetPersistentMethodName(0), Is.EqualTo("set_text"));
            Assert.That(localizer.OnUpdateString.GetPersistentTarget(0), Is.InstanceOf<TMP_Text>());
            Assert.That(localizer.OnUpdateString.GetPersistentListenerState(0), Is.EqualTo(UnityEngine.Events.UnityEventCallState.EditorAndRuntime));
        }
    }

    [UnityTest]
    public IEnumerator Startup_RestoresSavedEnglish() => VerifyStartup(1);

    [UnityTest]
    public IEnumerator Startup_RestoresSavedVietnamese() => VerifyStartup(0);

    private IEnumerator VerifyStartup(int language)
    {
        RememberPreference();
        EditorSceneManager.OpenScene("Assets/Scenes/MainScene.unity");
        PlayerPrefs.SetInt(GameLocalization.PreferenceKey, language);
        PlayerPrefs.Save();
        yield return new EnterPlayMode();
        yield return null;
        yield return null;
        var initialization = GameLocalization.InitializeAsync();
        float deadline = Time.realtimeSinceStartup + 20f;
        while (!initialization.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(initialization.IsCompleted, Is.True, "Startup localization exceeded 20 seconds.");
        Assert.That(initialization.IsFaulted, Is.False, initialization.Exception?.ToString());
        yield return null;
        Assert.That(GameLocalization.Language, Is.EqualTo(language));
        var menu = UnityEngine.Object.FindFirstObjectByType<MenuScreenController>();
        Assert.That(menu, Is.Not.Null, "SampleScene must have created its startup menu.");
        // Do not capture 'language' in a closure created before EnterPlayMode: domain reload
        // cannot restore that compiler-generated closure. Keep only primitive coroutine state.
        string expectedLabel = language == 1 ? "NEW GAME" : "TRÒ CHƠI MỚI";
        Assert.That(menu.GetComponentsInChildren<Text>(true).Select(text => text.text), Does.Contain(expectedLabel));
    }

    [UnityTearDown]
    public IEnumerator Cleanup()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
        RestorePreference();
    }

    private void RememberPreference()
    {
        remembered = true;
        hadPreference = PlayerPrefs.HasKey(GameLocalization.PreferenceKey);
        oldLanguage = PlayerPrefs.GetInt(GameLocalization.PreferenceKey);
    }
    private void RestorePreference()
    {
        if (!remembered) return;
        if (hadPreference) PlayerPrefs.SetInt(GameLocalization.PreferenceKey, oldLanguage);
        else PlayerPrefs.DeleteKey(GameLocalization.PreferenceKey);
        PlayerPrefs.Save();
    }
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(target);
    private static void Invoke(object target, string name, params object[] args) => target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);
}
