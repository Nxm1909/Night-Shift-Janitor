using System;
using UnityEngine;

namespace NightShiftJanitor.Core
{
    /// <summary>The individual graphics settings (mobile Settings &gt; Display &gt; Graphics).</summary>
    public enum GraphicsOption
    {
        RenderScale, DynamicResolution, Shadows, AntiAliasing, AmbientOcclusion, PostEffects, DetailDistance, TextureQuality,
        ScreenCurvature, HdrBloom,
    }

    /// <summary>
    /// Mobile graphics settings in the usual game layout: a quality preset (Very low, Low, Balanced, High, Ultra)
    /// fills in every individual setting; changing any of them afterwards turns the preset into "Custom".
    /// Ultra is the PC picture; each lower preset gives up a little more. Stored in PlayerPrefs and applied by
    /// NightShiftJanitor.Rendering.MobileGraphics.
    /// </summary>
    public static class GameGraphics
    {
        public const string PrefKey = "NSJ.Settings.Graphics";
        public const int VeryLow = 0, Low = 1, Balanced = 2, High = 3, Ultra = 4, Custom = 5;
        public const int DefaultPreset = Ultra;

        public readonly struct Choice
        {
            public readonly string Vi, En;
            public Choice(string vi, string en) { Vi = vi; En = en; }
        }

        public readonly struct OptionInfo
        {
            public readonly GraphicsOption Id;
            public readonly string Vi, En;
            public readonly Choice[] Choices;
            public OptionInfo(GraphicsOption id, string vi, string en, params Choice[] choices)
            {
                Id = id; Vi = vi; En = en; Choices = choices;
            }
        }

        private static readonly Choice Off = new Choice("Tắt", "Off"), On = new Choice("Bật", "On");

        /// <summary>Every setting with its choices, lowest first, in the order the panel lists them.</summary>
        public static readonly OptionInfo[] Options =
        {
            new OptionInfo(GraphicsOption.RenderScale, "Độ phân giải render", "Render resolution",
                new Choice("50%", "50%"), new Choice("60%", "60%"), new Choice("70%", "70%"),
                new Choice("80%", "80%"), new Choice("90%", "90%"), new Choice("100%", "100%")),
            new OptionInfo(GraphicsOption.DynamicResolution, "Độ phân giải động", "Dynamic resolution", Off, On),
            new OptionInfo(GraphicsOption.Shadows, "Chất lượng bóng đổ", "Shadow quality",
                Off, new Choice("Thấp", "Low"), new Choice("Trung bình", "Medium"), new Choice("Cao", "High"),
                new Choice("Cực cao", "Ultra")),
            new OptionInfo(GraphicsOption.AntiAliasing, "Khử răng cưa", "Anti-aliasing",
                Off, new Choice("FXAA", "FXAA"), new Choice("SMAA", "SMAA")),
            new OptionInfo(GraphicsOption.AmbientOcclusion, "Che khuất môi trường (SSAO)", "Ambient occlusion (SSAO)", Off, On),
            new OptionInfo(GraphicsOption.PostEffects, "Hiệu ứng băng VHS", "VHS tape effect", Off, On),
            new OptionInfo(GraphicsOption.DetailDistance, "Khoảng cách chi tiết", "Detail distance",
                new Choice("Gần", "Near"), new Choice("Vừa", "Medium"), new Choice("Xa", "Far"), new Choice("Tối đa", "Max")),
            new OptionInfo(GraphicsOption.TextureQuality, "Chất lượng texture", "Texture quality",
                new Choice("Thấp", "Low"), new Choice("Trung bình", "Medium"), new Choice("Cao", "High")),
            new OptionInfo(GraphicsOption.ScreenCurvature, "Màn hình cong CRT", "CRT screen curvature", Off, On),
            new OptionInfo(GraphicsOption.HdrBloom, "HDR và Bloom", "HDR and bloom", Off, On),
        };

        public static readonly Choice[] PresetNames =
        {
            new Choice("Cực thấp", "Very low"), new Choice("Thấp", "Low"), new Choice("Cân bằng", "Balanced"),
            new Choice("Cao", "High"), new Choice("Cực cao", "Ultra"), new Choice("Tùy chỉnh", "Custom"),
        };

        /// <summary>Preset values, one row per preset, in <see cref="GraphicsOption"/> order.</summary>
        private static readonly int[][] Presets =
        {
            //      scale dyn shadow aa ssao vhs detail tex crt hdr
            new[] { 0, 1, 0, 0, 0, 0, 0, 0, 0, 0 },   // Very low: 50% dynamic, no shadows/SSAO/VHS/CRT/bloom, 1/4 textures, 30 FPS
            new[] { 2, 1, 1, 0, 0, 0, 0, 1, 1, 0 },   // Low: 70% dynamic, low shadows, half textures, no bloom
            new[] { 3, 1, 2, 0, 0, 1, 1, 2, 1, 1 },   // Balanced: 80% dynamic, medium shadows, VHS on
            new[] { 4, 0, 3, 0, 1, 1, 2, 2, 1, 1 },   // High: 90% fixed, high shadows, SSAO
            new[] { 5, 0, 4, 0, 1, 1, 3, 2, 1, 1 },   // Ultra = PC: native resolution, PC shadows, everything drawn
        };

        [Serializable] private sealed class Data { public int preset = DefaultPreset; public int[] values; }

        private static int _preset = DefaultPreset;
        private static int[] _values;

        /// <summary>Raised after new settings are saved.</summary>
        public static event Action Changed;

        public static int Preset { get { Load(); return _preset; } }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _values = null;
            _preset = DefaultPreset;
            Changed = null;
        }

        public static int Get(GraphicsOption option)
        {
            Load();
            return _values[(int)option];
        }

        /// <summary>A copy of the current values (for the settings panel to edit as a draft).</summary>
        public static int[] Snapshot()
        {
            Load();
            return (int[])_values.Clone();
        }

        public static int[] PresetValues(int preset) => (int[])Presets[Mathf.Clamp(preset, 0, Presets.Length - 1)].Clone();

        /// <summary>The preset these values equal, or <see cref="Custom"/>.</summary>
        public static int MatchPreset(int[] values)
        {
            for (int p = 0; p < Presets.Length; p++)
            {
                bool same = true;
                for (int i = 0; i < values.Length && same; i++) same = values[i] == Presets[p][i];
                if (same) return p;
            }
            return Custom;
        }

        public static string PresetName(int preset)
        {
            Choice name = PresetNames[Mathf.Clamp(preset, 0, PresetNames.Length - 1)];
            return NightShiftJanitor.Localization.GameLocalization.Pair(name.Vi, name.En);
        }

        public static void Save(int[] values)
        {
            Load();
            for (int i = 0; i < _values.Length && i < values.Length; i++)
                _values[i] = Mathf.Clamp(values[i], 0, Options[i].Choices.Length - 1);
            _preset = MatchPreset(_values);
            PlayerPrefs.SetString(PrefKey, JsonUtility.ToJson(new Data { preset = _preset, values = _values }));
            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        // ---- What the values mean ------------------------------------------------------------------------

        public static float RenderScale => .5f + .1f * Get(GraphicsOption.RenderScale);
        public static bool DynamicResolution => Get(GraphicsOption.DynamicResolution) == 1;
        /// <summary>0 off, 1 low, 2 medium, 3 high, 4 ultra (PC).</summary>
        public static int ShadowLevel => Get(GraphicsOption.Shadows);
        /// <summary>0 off, 1 FXAA, 2 SMAA.</summary>
        public static int AntiAliasing => Get(GraphicsOption.AntiAliasing);
        public static bool AmbientOcclusion => Get(GraphicsOption.AmbientOcclusion) == 1;
        public static bool PostEffects => Get(GraphicsOption.PostEffects) == 1;
        /// <summary>
        /// Small-prop draw distance in metres; 0 = never dropped (PC). Only props under 0.8 m are affected; at these
        /// distances they are already lost in the fog.
        /// </summary>
        public static float DetailDistance => Get(GraphicsOption.DetailDistance) switch { 0 => 30f, 1 => 45f, 2 => 70f, _ => 0f };
        /// <summary>Mip levels skipped: 2 (quarter), 1 (half), 0 (full).</summary>
        public static int TextureMipLimit => 2 - Get(GraphicsOption.TextureQuality);
        public static bool ScreenCurvature => Get(GraphicsOption.ScreenCurvature) == 1;
        public static bool HdrBloom => Get(GraphicsOption.HdrBloom) == 1;

        private static void Load()
        {
            if (_values != null) return;
            _values = PresetValues(DefaultPreset);
            _preset = DefaultPreset;
            string json = PlayerPrefs.GetString(PrefKey, string.Empty);
            if (string.IsNullOrEmpty(json)) return;
            try
            {
                var data = JsonUtility.FromJson<Data>(json);
                if (data?.values == null || data.values.Length == 0) return;
                // Settings saved before newer options existed: keep them, and fill the new options from the preset
                // they matched (or the default) so nothing the player chose is lost.
                int[] baseline = data.values.Length < _values.Length && data.preset >= VeryLow && data.preset <= Ultra
                    ? PresetValues(data.preset) : PresetValues(DefaultPreset);
                for (int i = 0; i < _values.Length; i++)
                    _values[i] = Mathf.Clamp(i < data.values.Length ? data.values[i] : baseline[i], 0, Options[i].Choices.Length - 1);
                _preset = MatchPreset(_values);
            }
            catch (ArgumentException) { }
        }
    }
}
