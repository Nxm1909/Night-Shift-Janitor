using System;
using System.Collections.Generic;
using System.Collections;
using System.Globalization;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;

namespace NightShiftJanitor.Localization
{
    /// <summary>Display-only localization. Serialized content and save identifiers remain untouched.</summary>
    public static class GameLocalization
    {
        public const string TableName = "GameText";
        public const string PreferenceKey = "NSJ.Settings.Language";
        // Copies of the table entries, not the StringTable assets: on a locale change the Localization package releases
        // every table it loaded, and in a player (Addressables bundles) that unloads the assets. A cached StringTable
        // then has no SharedTableData and every lookup throws, which aborted the menu rebuild halfway (raw, wrapped
        // prefab labels) and left the rest of the game in the old language. The Editor never unloads them.
        private static readonly Dictionary<string, Dictionary<string, string>> Tables = new();
        private static Task initialization;
        public static event Action Changed;
        // The game's language, set by SetLanguage (and the saved preference at start-up). Not read back from the
        // package: while its locale-changed callback runs SelectedLocaleAsync can still report the old locale, and in a
        // player that callback is deferred until the tables reload, so it can arrive after a newer SetLanguage.
        private static int _changedTo = -1;
        // The language Changed was last raised for, so the package's (possibly late) callback does not rebuild twice.
        private static int _raisedFor = -1;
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
            _raisedFor = -1;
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
                if (table == null || table.SharedData == null) throw new InvalidOperationException("Missing GameText table: " + code);
                var entries = new Dictionary<string, string>(table.SharedData.Entries.Count, StringComparer.Ordinal);
                foreach (var shared in table.SharedData.Entries)
                {
                    var entry = table.GetEntry(shared.Id);
                    if (entry != null && !string.IsNullOrWhiteSpace(entry.Value)) entries[shared.Key] = entry.Value;
                }
                Tables[code] = entries;
            }
            LocalizationSettings.SelectedLocaleChanged -= OnLocaleChanged;
            LocalizationSettings.SelectedLocaleChanged += OnLocaleChanged;
            _changedTo = PlayerPrefs.GetInt(PreferenceKey, 0) == 1 ? 1 : 0;
            LocalizationSettings.SelectedLocale = LocalizationSettings.AvailableLocales.GetLocale(_changedTo == 1 ? "en" : "vi");
            // Always: texts built before the tables were ready used the fallback wording.
            RaiseChanged();
        }

        private static void OnLocaleChanged(Locale locale) => RaiseIfLanguageChanged();

        private static void RaiseIfLanguageChanged()
        {
            if (_changedTo >= 0 && _changedTo != _raisedFor) RaiseChanged();
        }

        // One failing listener must not stop the others: every screen has to follow the new language.
        private static void RaiseChanged()
        {
            _raisedFor = _changedTo;
            if (Changed == null) return;
            foreach (Action listener in Changed.GetInvocationList())
            {
                try { listener(); }
                catch (Exception error) { Debug.LogException(error); }
            }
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
            // Do not wait for the package's callback: in a player it only comes once the new locale's tables have
            // been reloaded, and every screen reads its words from the copies above anyway.
            RaiseIfLanguageChanged();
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
            return Tables.TryGetValue(Language == 1 ? "en" : "vi", out var table) &&
                table.TryGetValue(Key(source), out var value) ? value : source;
        }

        /// <summary>
        /// A text that was already translated (stored while the other language was on, e.g. the game-over hint) in
        /// the current language. Text that is not in the tables comes back unchanged.
        /// </summary>
        public static string Relocalize(string shown)
        {
            if (string.IsNullOrEmpty(shown) || !Tables.TryGetValue(Language == 1 ? "en" : "vi", out var current)) return shown;
            foreach (var table in Tables.Values)
                foreach (var entry in table)
                    if (entry.Value == shown) return current.TryGetValue(entry.Key, out var value) ? value : shown;
            return shown;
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
