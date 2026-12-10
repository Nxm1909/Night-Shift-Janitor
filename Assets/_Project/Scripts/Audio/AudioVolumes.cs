using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

namespace NightShiftJanitor.Audio
{
    public enum AudioCategory { Music, Ambience, Effects, Voice }

    /// <summary>
    /// The settings' per-category volumes, through Resources/GameAudioMixer (one group per category under Master;
    /// the master slider stays on AudioListener.volume). Every AudioSource ends up in a group: code that owns a music,
    /// ambience or voice source routes it with <see cref="Route"/>, and <see cref="AudioRouter"/> puts any source
    /// still unrouted into Effects.
    /// </summary>
    public static class AudioVolumes
    {
        private const string MixerResource = "GameAudioMixer";
        private const float SilentDb = -80f;

        // The mix at 100 %: the beds sit under the effects, and the NPCs' mumbled syllables (short, quiet clips) a
        // little above them so their talk carries.
        private static readonly float[] TrimDb = { 0f, -4f, 0f, 3f };

        private static AudioMixer _mixer;
        private static readonly AudioMixerGroup[] Groups = new AudioMixerGroup[4];

        public static AudioMixer Mixer => _mixer != null ? _mixer : _mixer = Resources.Load<AudioMixer>(MixerResource);

        public static string PrefKey(AudioCategory category) => "NSJ.Settings.Volume." + category;

        /// <summary>The saved setting, 0..100 (100 when never set).</summary>
        public static float Get(AudioCategory category) => Mathf.Clamp(PlayerPrefs.GetFloat(PrefKey(category), 100f), 0f, 100f);

        /// <summary>Applies <paramref name="percent"/> (0..100) right away; <paramref name="save"/> also stores it.</summary>
        public static void Set(AudioCategory category, float percent, bool save)
        {
            percent = Mathf.Clamp(percent, 0f, 100f);
            Apply(category, percent);
            if (!save) return;
            PlayerPrefs.SetFloat(PrefKey(category), percent);
            PlayerPrefs.Save();
        }

        public static AudioMixerGroup Group(AudioCategory category)
        {
            int i = (int)category;
            if (Groups[i] != null || Mixer == null) return Groups[i];
            foreach (AudioMixerGroup group in Mixer.FindMatchingGroups(category.ToString()))
                if (group.name == category.ToString()) Groups[i] = group;
            return Groups[i];
        }

        public static void Route(AudioSource source, AudioCategory category)
        {
            if (source != null) source.outputAudioMixerGroup = Group(category);
        }

        public static void ApplyAll()
        {
            for (int i = 0; i < 4; i++) Apply((AudioCategory)i, Get((AudioCategory)i));
        }

        private static void Apply(AudioCategory category, float percent)
        {
            if (Mixer == null) return;
            float db = percent <= .01f ? SilentDb : Mathf.Max(SilentDb, 20f * Mathf.Log10(percent / 100f) + TrimDb[(int)category]);
            Mixer.SetFloat(category + "Volume", db);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _mixer = null;
            System.Array.Clear(Groups, 0, Groups.Length);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            var go = new GameObject("Audio Router") { hideFlags = HideFlags.HideInHierarchy };
            Object.DontDestroyOnLoad(go);
            go.AddComponent<AudioRouter>();
        }
    }

    /// <summary>Puts every AudioSource nobody routed into the Effects group, twice a second and on each scene load.</summary>
    internal sealed class AudioRouter : MonoBehaviour
    {
        private float _next;

        private void OnEnable() => SceneManager.sceneLoaded += HandleSceneLoaded;
        private void OnDisable() => SceneManager.sceneLoaded -= HandleSceneLoaded;

        // A mixer ignores SetFloat before its first update, so the saved levels are applied again once running.
        private void Start()
        {
            AudioVolumes.ApplyAll();
            RouteUnrouted();
        }

        private void HandleSceneLoaded(Scene scene, LoadSceneMode mode) => RouteUnrouted();

        private void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + .5f;
            RouteUnrouted();
        }

        private static void RouteUnrouted()
        {
            AudioMixerGroup effects = AudioVolumes.Group(AudioCategory.Effects);
            if (effects == null) return;
            foreach (AudioSource source in FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (source.outputAudioMixerGroup == null) source.outputAudioMixerGroup = effects;
        }
    }
}
