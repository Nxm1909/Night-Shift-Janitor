using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NightShiftJanitor.Localization;
using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.Localization;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Localization;
using UnityEngine.Localization.Components;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace NightShiftJanitor.EditorTools
{
    public static class LocalizationSetup
    {
        public const string DirectoryPath = "Assets/AddressableAssetsData/_Project/Localization";
        public static string LastContentBuild { get; private set; } = "Not run";

        [MenuItem("Tools/Night Shift Janitor/Localization/Build localization content")]
        public static void BuildContent()
        {
            UnityEditor.AddressableAssets.Settings.AddressableAssetSettings.BuildPlayerContent(out var result);
            LastContentBuild = string.IsNullOrEmpty(result.Error) ? "SUCCESS: Addressables content built" : "FAILED: " + result.Error;
            Debug.Log(LastContentBuild);
        }

        [MenuItem("Tools/Night Shift Janitor/Localization/Rebuild Vietnamese-English tables")]
        public static void RebuildTables()
        {
            EnsureFolder(DirectoryPath);
            var settings = LocalizationEditorSettings.ActiveLocalizationSettings;
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<LocalizationSettings>();
                AssetDatabase.CreateAsset(settings, DirectoryPath + "/LocalizationSettings.asset");
                LocalizationEditorSettings.ActiveLocalizationSettings = settings;
            }
            foreach (string code in new[] { "vi", "en" })
            {
                if (LocalizationEditorSettings.GetLocales().Any(locale => locale.Identifier.Code == code)) continue;
                var locale = Locale.CreateLocale(code);
                AssetDatabase.CreateAsset(locale, DirectoryPath + "/Locale-" + code + ".asset");
                LocalizationEditorSettings.AddLocale(locale);
            }
            settings.GetStartupLocaleSelectors().Clear();
            settings.GetStartupLocaleSelectors().Add(new SavedGameLocaleSelector());
            // Desktop game: finish the tiny startup locale load before scene UI requests tables.
            LocalizationSettings.InitializeSynchronously = true;
            EditorUtility.SetDirty(settings);
            var collection = LocalizationEditorSettings.GetStringTableCollections()
                .FirstOrDefault(table => table.TableCollectionName == GameLocalization.TableName)
                ?? LocalizationEditorSettings.CreateStringTableCollection(GameLocalization.TableName, DirectoryPath);
            var translations = ReadTranslations();
            foreach (var row in translations)
            {
                string key = GameLocalization.Key(row.Key);
                foreach (var table in collection.StringTables)
                {
                    string value = table.LocaleIdentifier.Code == "en" ? row.Value[1] : row.Value[0];
                    var entry = table.GetEntry(key) ?? table.AddEntry(key, value);
                    entry.Value = value;
                    EditorUtility.SetDirty(table);
                }
            }
            EditorUtility.SetDirty(collection.SharedData);
            EditorUtility.SetDirty(collection);
            LocalizationEditorSettings.EditorEvents.RaiseCollectionModified(typeof(LocalizationSetup), collection);
            AssetDatabase.SaveAssets();
            Debug.Log("Localization tables rebuilt: " + translations.Count + " keys, vi/en.");
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
            AssetDatabase.CreateFolder(Path.GetDirectoryName(path).Replace('\\', '/'), Path.GetFileName(path));
        }

        public static Dictionary<string, string[]> ReadTranslations()
        {
            var result = new Dictionary<string, string[]>();
            foreach (string line in File.ReadAllLines("Assets/AddressableAssetsData/_Project/Localization-translations.tsv"))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var cells = line.Split('\t');
                if (cells.Length < 2) throw new InvalidOperationException("Invalid translation: " + line);
                result[cells[0].Trim().Normalize()] = cells.Length == 2
                    ? new[] { cells[0].Trim(), cells[1] } : new[] { cells[1], cells[2] };
            }
            string menu = File.ReadAllText("Assets/AddressableAssetsData/_Project/Scripts/UI/MenuScreenController.cs");
            foreach (Match match in Regex.Matches(menu, "\\bL\\(\\s*\"((?:\\\\.|[^\"\\\\])*)\"\\s*,\\s*\"((?:\\\\.|[^\"\\\\])*)\""))
            {
                string vi = Regex.Unescape(match.Groups[1].Value);
                string en = Regex.Unescape(match.Groups[2].Value);
                result[vi.Trim().Normalize()] = new[] { vi, en };
            }
            return result;
        }

        [MenuItem("Tools/Night Shift Janitor/Localization/Bind current gameplay scene labels")]
        public static void BindGameplayLabels()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (scene.path != "Assets/Scenes/SampleScene.unity" || EditorApplication.isPlaying)
                throw new InvalidOperationException("Open SampleScene in Edit mode first. No other scenes will be modified.");
            var translations = ReadTranslations();
            var dynamicLabels = new HashSet<UnityEngine.Object>();
            foreach (var component in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>(true)))
            {
                if (component == null) continue;
                string type = component.GetType().Name;
                if (!new[] { "PlayerInteraction", "MissionHUD", "MissionPreview", "ShopUIController", "DaySplashUI", "EndOfDayPanel" }.Contains(type)) continue;
                var serialized = new SerializedObject(component);
                var property = serialized.GetIterator();
                while (property.NextVisible(true))
                    if (property.propertyType == SerializedPropertyType.ObjectReference && property.objectReferenceValue is TMP_Text text &&
                        property.name != "closeShiftHintText") dynamicLabels.Add(text);
            }
            int bound = 0;
            var skipped = new List<string>();
            foreach (var text in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<TMP_Text>(true)))
            {
                if (dynamicLabels.Contains(text)) continue;
                if (Bind(text, text.text, translations)) bound++;
                else if (!string.IsNullOrWhiteSpace(text.text)) skipped.Add(text.name + " :: " + text.text);
            }
            foreach (var text in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<UnityEngine.UI.Text>(true)))
            {
                if (Bind(text, text.text, translations)) bound++;
                else if (!string.IsNullOrWhiteSpace(text.text)) skipped.Add(text.name + " :: " + text.text);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("Localization bindings: " + bound + "; nonlocalized numeric/template labels: " + string.Join(" | ", skipped));
        }

        private static bool Bind(Component text, string source, Dictionary<string, string[]> translations)
        {
            if (string.IsNullOrWhiteSpace(source) || !translations.ContainsKey(source.Trim().Normalize())) return false;
            var localizer = text.GetComponent<LocalizeStringEvent>() ?? text.gameObject.AddComponent<LocalizeStringEvent>();
            localizer.StringReference = new LocalizedString(GameLocalization.TableName, GameLocalization.Key(source));
            for (int i = localizer.OnUpdateString.GetPersistentEventCount() - 1; i >= 0; i--)
                UnityEventTools.RemovePersistentListener(localizer.OnUpdateString, i);
            var setter = (UnityAction<string>)Delegate.CreateDelegate(typeof(UnityAction<string>), text, "set_text");
            UnityEventTools.AddPersistentListener(localizer.OnUpdateString, setter);
            localizer.OnUpdateString.SetPersistentListenerState(0, UnityEventCallState.EditorAndRuntime);
            localizer.RefreshString();
            EditorUtility.SetDirty(localizer);
            return true;
        }

        public static string ValidateTables()
        {
            var collection = LocalizationEditorSettings.GetStringTableCollections().Single(table => table.TableCollectionName == GameLocalization.TableName);
            int count = 0;
            var gaps = new List<string>();
            foreach (var key in collection.SharedData.Entries)
                foreach (var table in collection.StringTables)
                {
                    count++;
                    if (string.IsNullOrWhiteSpace(table.GetEntry(key.Id)?.Value)) gaps.Add(table.LocaleIdentifier.Code + "/" + key.Key);
                }
            return count == 0 ? "INCONCLUSIVE" : gaps.Count == 0 ? "COMPLETE: " + count + " entries; no gaps" : string.Join("\n", gaps);
        }
    }
}
