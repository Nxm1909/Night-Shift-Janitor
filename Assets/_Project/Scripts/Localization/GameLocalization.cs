using System;
using System.Collections.Generic;
using System.Collections;
using System.Globalization;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace NightShiftJanitor.Localization
{
    /// <summary>Display-only localization. Serialized content and save identifiers remain untouched.</summary>
    public static class GameLocalization
    {
        public const string TableName = "GameText";
        public const string PreferenceKey = "NSJ.Settings.Language";
        private static readonly Dictionary<string, StringTable> Tables = new();
        private static Task initialization;
        public static event Action Changed;
        // Set from the locale-changed callback: while it runs, SelectedLocaleAsync can still report the old locale,
        // and everything rebuilt from Changed would come out in the previous language.
        private static int _changedTo = -1;
        public static int Language => _changedTo >= 0 ? _changedTo : LocalizationSettings.SelectedLocaleAsync.IsDone &&
            LocalizationSettings.SelectedLocaleAsync.Result != null
                ? (LocalizationSettings.SelectedLocaleAsync.Result.Identifier.Code == "en" ? 1 : 0)
                : Mathf.Clamp(PlayerPrefs.GetInt(PreferenceKey, 0), 0, 1);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            Tables.Clear();
            initialization = null;
            _changedTo = -1;
            Changed = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Start() => InitializeAsync();

        public static Task InitializeAsync()
        {
            if (initialization != null) return initialization;
            var completion = new TaskCompletionSource<bool>();
            initialization = completion.Task;
            var root = new GameObject("LocalizationLoader");
            UnityEngine.Object.DontDestroyOnLoad(root);
            root.AddComponent<GameLocalizationLoader>().Run(InitializeInternal(), completion);
            return initialization;
        }

        private static IEnumerator InitializeInternal()
        {
            // Run on the player loop, independent of the caller's async synchronization context.
            yield return null;
            var initializationHandle = LocalizationSettings.InitializationOperation;
            yield return initializationHandle;
            if (initializationHandle.Status != UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationStatus.Succeeded)
                throw new InvalidOperationException("Localization initialization failed", initializationHandle.OperationException);
            foreach (string code in new[] { "vi", "en" })
            {
                Locale locale = LocalizationSettings.AvailableLocales.GetLocale(code);
                if (locale == null) throw new InvalidOperationException("Missing locale: " + code);
                var handle = LocalizationSettings.StringDatabase.GetTableAsync(TableName, locale);
                yield return handle;
                var table = handle.Result;
                if (table == null) throw new InvalidOperationException("Missing GameText table: " + code);
                Tables[code] = table;
            }
            LocalizationSettings.SelectedLocaleChanged -= OnLocaleChanged;
            LocalizationSettings.SelectedLocaleChanged += OnLocaleChanged;
            _changedTo = PlayerPrefs.GetInt(PreferenceKey, 0) == 1 ? 1 : 0;
            LocalizationSettings.SelectedLocale = LocalizationSettings.AvailableLocales.GetLocale(_changedTo == 1 ? "en" : "vi");
            Changed?.Invoke();
        }

        private static void OnLocaleChanged(Locale locale)
        {
            if (locale != null) _changedTo = locale.Identifier.Code == "en" ? 1 : 0;
            Changed?.Invoke();
        }

        public static async void SetLanguage(int language)
        {
            try
            {
                await InitializeAsync();
                _changedTo = language == 1 ? 1 : 0;
                LocalizationSettings.SelectedLocale = LocalizationSettings.AvailableLocales.GetLocale(
                    language == 1 ? "en" : "vi");
            }
            catch (Exception error) { Debug.LogException(error); }
        }

        // Stable source keys allow existing authored prompts to keep their serialized wording.
        public static string Key(string source)
        {
            uint hash = 2166136261;
            foreach (char c in (source ?? "").Trim().Normalize()) hash = (hash ^ c) * 16777619;
            return "text." + hash.ToString("x8", CultureInfo.InvariantCulture);
        }

        public static string Text(string source)
        {
            if (string.IsNullOrEmpty(source)) return source;
            // Keep this renamed task readable even when an older Addressables catalog is loaded.
            if (Language == 1 && string.Equals(source.Trim().Normalize(),
                "Nhặt 3 lon nước bỏ vào thùng rác", StringComparison.OrdinalIgnoreCase))
                return "Pick up 3 cans and put them in the trash bin";
            if (Tables.TryGetValue(Language == 1 ? "en" : "vi", out var table))
            {
                var entry = table.GetEntry(Key(source));
                if (entry != null && !string.IsNullOrWhiteSpace(entry.Value)) return entry.Value;
            }
            return source;
        }

        public static string Pair(string vietnamese, string english)
        {
            string result = Text(vietnamese);
            return result == vietnamese && Language == 1 ? english : result;
        }

        public static string Format(string source, params object[] args) =>
            string.Format(CultureInfo.InvariantCulture, Text(source), args);
    }
}
