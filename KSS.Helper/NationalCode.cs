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
        /// The one canonical form of a national code, or null when the input cannot be one:
        /// digits folded to ASCII (as <see cref="Normalize"/>), every non-digit dropped, an
        /// 8- or 9-digit code left-padded with zeros to 10 (a spreadsheet strips them), then
        /// rejected unless it is exactly 10 digits, not one digit repeated, and carries a valid
        /// check digit. Use it before every lookup and every write of a national code.
        /// </summary>
        public static string? Canonicalize(string? raw)
        {
            var normalized = Normalize(raw);
            if (string.IsNullOrEmpty(normalized)) return null;

            var digits = new string(normalized.Where(c => c >= '0' && c <= '9').ToArray());
            if (digits.Length is 8 or 9) digits = digits.PadLeft(10, '0');
            if (digits.Length != 10) return null;
            if (digits.All(c => c == digits[0])) return null;
            return HasValidCheckDigit(digits) ? digits : null;
        }

        /// <summary>
        /// The national-code check digit: with digits d0..d9, s = sum of d_i * (10 - i) for
        /// i = 0..8 and r = s mod 11; the code is valid when d9 == r for r &lt; 2, otherwise
        /// when d9 == 11 - r. Expects exactly 10 ASCII digits.
        /// </summary>
        public static bool HasValidCheckDigit(string tenDigits)
        {
            if (tenDigits.Length != 10 || !tenDigits.All(c => c >= '0' && c <= '9')) return false;
            var sum = 0;
            for (var i = 0; i < 9; i++) sum += (tenDigits[i] - '0') * (10 - i);
            var r = sum % 11;
            var check = tenDigits[9] - '0';
            return r < 2 ? check == r : check == 11 - r;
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
