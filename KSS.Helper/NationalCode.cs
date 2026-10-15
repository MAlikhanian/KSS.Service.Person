namespace KSS.Helper
{
    /// <summary>
    /// Pure helpers for national codes as the case routes read them. No I/O, so they are
    /// unit-tested directly.
    /// </summary>
    public static class NationalCode
    {
        /// <summary>
        /// Trims, and folds Persian (U+06F0-U+06F9) and Arabic-Indic (U+0660-U+0669) digits
        /// to ASCII, so the same code typed on either keyboard compares equal. Does not
        /// validate: the caller still applies the 10-digit check.
        /// </summary>
        public static string? Normalize(string? raw)
        {
            if (raw == null) return null;
            var chars = raw.Trim().ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                var c = chars[i];
                if (c >= '۰' && c <= '۹') chars[i] = (char)('0' + (c - '۰'));
                else if (c >= '٠' && c <= '٩') chars[i] = (char)('0' + (c - '٠'));
            }
            return new string(chars);
        }

        /// <summary>
        /// The canonical 10-digit code plus each form with its leading zeros removed one at
        /// a time, stopping at the first non-zero digit. Some stored codes lost their leading
        /// zeros on the way in (a spreadsheet reads them as numbers), so an exact match on
        /// this set finds them without any fuzzy matching. A code with no leading zero yields
        /// only itself; the result is never empty and never contains an empty string.
        /// </summary>
        public static IReadOnlyList<string> Variants(string canonical)
        {
            var variants = new List<string> { canonical };
            for (var i = 0; i < canonical.Length - 1 && canonical[i] == '0'; i++)
                variants.Add(canonical.Substring(i + 1));
            return variants;
        }
    }
}
