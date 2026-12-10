using System;
using UnityEngine;

namespace NightShiftJanitor.AR
{
    /// <summary>
    /// Vietnamese / English wording of the AR minigame. The AR assembly cannot see the game's GameLocalization (the game
    /// references this assembly, not the other way round), so the mobile game plugs it in through <see cref="Pair"/> and
    /// forwards its language changes with <see cref="RaiseChanged"/>. The stand-alone AR app leaves <see cref="Pair"/>
    /// empty and follows the saved language preference ("NSJ.Settings.Language", 1 = English).
    /// </summary>
    public static class ArText
    {
        public const string PreferenceKey = "NSJ.Settings.Language";

        /// <summary>Set by the host game: (Vietnamese, English) to the text in its current language. Null = preference.</summary>
        public static Func<string, string, string> Pair;

        /// <summary>The language changed: texts that stay on screen must be resolved again.</summary>
        public static event Action Changed;

        static int _preference = -1;
        static float _readAt;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Reset()
        {
            Pair = null;
            Changed = null;
            _preference = -1;
        }

        /// <summary>The text in the current language.</summary>
        public static string T(string vietnamese, string english)
        {
            var pair = Pair;
            if (pair != null)
            {
                try { return pair(vietnamese, english); }
                catch (Exception error) { Debug.LogException(error); }
            }
            return PrefersEnglish() ? english : vietnamese;
        }

        /// <summary>Tells every AR screen to resolve its texts again; one failing listener does not stop the others.</summary>
        public static void RaiseChanged()
        {
            _preference = -1;
            var changed = Changed;
            if (changed == null) return;
            foreach (Action listener in changed.GetInvocationList())
            {
                try { listener(); }
                catch (Exception error) { Debug.LogException(error); }
            }
        }

        /// <summary>Saved preference, read again at most once a second (texts are resolved every frame while playing).</summary>
        static bool PrefersEnglish()
        {
            float now = Time.unscaledTime;
            if (_preference < 0 || now - _readAt > 1f || now < _readAt)
            {
                _preference = PlayerPrefs.GetInt(PreferenceKey, 0) == 1 ? 1 : 0;
                _readAt = now;
            }
            return _preference == 1;
        }
    }

    /// <summary>A text in both languages, resolved when it is shown (e.g. why AR could not start).</summary>
    public sealed class ArPhrase
    {
        public readonly string Vietnamese;
        public readonly string English;

        public ArPhrase(string vietnamese, string english)
        {
            Vietnamese = vietnamese;
            English = english;
        }

        public string Text => ArText.T(Vietnamese, English);

        public override string ToString() => Text;
    }
}
