using System.Globalization;

namespace ModCommon.Services
{
    /// <summary>
    ///     Hex color text helpers for View ▸ Config: accepts <c>#RRGGBB</c>, <c>RRGGBB</c>
    ///     (and 3-digit shorthand) and normalizes to uppercase <c>#RRGGBB</c>; anything
    ///     else is rejected so a bad settings / dialog value never reaches Avalonia's
    ///     Color.Parse.
    /// </summary>
    public static class ColorHex
    {
        public static bool TryNormalize(string? text, out string normalized)
        {
            normalized = string.Empty;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string s = text.Trim();
            if (s.StartsWith('#')) s = s[1..];
            if (s.Length == 3)
            {
                s = string.Concat(s[0], s[0], s[1], s[1], s[2], s[2]);
            }

            if (s.Length != 6) return false;
            foreach (char c in s)
            {
                if (!Uri.IsHexDigit(c)) return false;
            }

            normalized = "#" + s.ToUpper(CultureInfo.InvariantCulture);
            return true;
        }

        public static string NormalizeOrFallback(string? text, string fallback) =>
            TryNormalize(text, out string normalized) ? normalized : fallback;
    }
}
