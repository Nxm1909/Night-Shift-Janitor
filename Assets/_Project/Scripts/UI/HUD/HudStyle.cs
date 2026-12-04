using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;

namespace NightShiftJanitor.UI
{
    /// <summary>Shared look for the in-game HUD: soft white text, dried-blood red, money format, HUD sprites.</summary>
    public static class HudStyle
    {
        public static readonly Color Text = new Color32(242, 242, 238, 255);
        public static readonly Color TextDim = new Color32(242, 242, 238, 220);
        public static readonly Color Blood = new Color32(194, 42, 32, 255);
        public static readonly Color BloodLine = new Color32(236, 72, 58, 255);
        public const string StrikeColorHex = "#C22A20";

        private static readonly Dictionary<string, Sprite> Sprites = new Dictionary<string, Sprite>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => Sprites.Clear();

        /// <summary>Sprites live in Assets/Resources/UI/HUD.</summary>
        public static Sprite Sprite(string name)
        {
            if (Sprites.TryGetValue(name, out Sprite cached) && cached != null) return cached;
            Sprite sprite = Resources.Load<Sprite>("UI/HUD/" + name);
            if (sprite == null) Debug.LogWarning($"HUD sprite '{name}' is missing from Resources/UI/HUD.");
            Sprites[name] = sprite;
            return sprite;
        }

        /// <summary>150000 → "150.000đ". The game font has no ₫ glyph, so the common "đ" is used.</summary>
        public static string Money(int amount)
        {
            string digits = Mathf.Abs(amount).ToString("N0", CultureInfo.InvariantCulture).Replace(',', '.');
            return (amount < 0 ? "-" : string.Empty) + digits + "đ";
        }

        /// <summary>Soft black edge like the in-game key prompts, so thin pixel glyphs stay white.</summary>
        public static void Outline(TMP_Text text, float width = 0.16f)
        {
            // fontMaterial creates a per-text material instance; only do that at runtime, never into the saved scene.
            if (text == null || !Application.isPlaying) return;
            text.outlineColor = new Color32(0, 0, 0, 200);
            text.outlineWidth = width;
            // The SDF outline eats into thin pixel strokes; dilate the face back so the white reads as white.
            text.fontMaterial.SetFloat(ShaderUtilities.ID_FaceDilate, width * 0.9f);
        }
    }
}
