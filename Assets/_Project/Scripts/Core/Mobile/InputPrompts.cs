using System.Text.RegularExpressions;

namespace NightShiftJanitor.Core
{
    /// <summary>
    /// Rewrites keyboard prompts for the touch HUD. Many prompts are serialized in the scene and item assets
    /// ("[E] Nhặt lon", "Giữ [E] để nói chuyện"), so they are adapted where they are shown instead of edited
    /// one by one. On PC every string comes back unchanged.
    /// </summary>
    public static class InputPrompts
    {
        private static readonly Regex LeadingKeyThen = new Regex(@"^\s*\[E\]\s*(để|to)\s+", RegexOptions.Compiled);
        private static readonly Regex LeadingKey = new Regex(@"^\s*\[E\]\s*", RegexOptions.Compiled);
        private static readonly Regex HoldVi = new Regex(@"\b(Giữ|giữ)\s+\[?E\]?(?=\s|$)", RegexOptions.Compiled);
        private static readonly Regex PressVi = new Regex(@"\b(Bấm|bấm|Nhấn|nhấn)\s+\[?E\]?(?=\s|$)", RegexOptions.Compiled);
        private static readonly Regex HoldEn = new Regex(@"\b(Hold|hold)\s+\[?E\]?(?=\s|$)", RegexOptions.Compiled);
        private static readonly Regex PressEn = new Regex(@"\b(Press|press)\s+\[?E\]?(?=\s|$)", RegexOptions.Compiled);
        private static readonly Regex EscVi = new Regex(@"\b(Giữ|giữ)\s+\[?Esc\]?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex EscEn = new Regex(@"\b(Hold|hold)\s+\[?Esc\]?", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>The touch button names used in rewritten prompts.</summary>
        public const string InteractVi = "TƯƠNG TÁC", InteractEn = "INTERACT";

        public static string Adapt(string text)
        {
            if (!MobilePlatform.IsMobile || string.IsNullOrEmpty(text)) return text;
            string result = text;
            result = LeadingKeyThen.Replace(result, m => m.Groups[1].Value == "để" ? $"Bấm {InteractVi} để " : $"Tap {InteractEn} to ");
            if (LeadingKey.IsMatch(result))
            {
                result = LeadingKey.Replace(result, string.Empty);
                if (result.Length > 0) result = char.ToUpperInvariant(result[0]) + result.Substring(1);
            }
            result = HoldVi.Replace(result, m => $"{m.Groups[1].Value} {InteractVi}");
            result = PressVi.Replace(result, m => $"{m.Groups[1].Value} {InteractVi}");
            result = HoldEn.Replace(result, m => $"{m.Groups[1].Value} {InteractEn}");
            result = PressEn.Replace(result, m => (m.Groups[1].Value == "Press" ? "Tap" : "tap") + $" {InteractEn}");
            result = EscVi.Replace(result, m => $"{m.Groups[1].Value} BỎ QUA");
            result = EscEn.Replace(result, m => $"{m.Groups[1].Value} SKIP");
            return result;
        }
    }
}
