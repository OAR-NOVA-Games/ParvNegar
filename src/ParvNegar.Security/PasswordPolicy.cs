using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace ParvNegar.Security
{
    public enum PasswordProblem
    {
        None,
        TooShort,
        TooLong,
        InvalidCharacters,
        Common,
        ContainsUsername,
        Repetitive,
    }

    /// <summary>
    /// Owner-approved password policy (PASSWORD-POLICY.md):
    /// <list type="bullet">
    /// <item>The password string is normalized to Unicode NFC and nothing else: no case folding, no
    ///   Persian/Arabic letter unification, no trimming. The student-name search normalization is never used.</item>
    /// <item>Length is counted in Unicode scalar values (code points) after NFC: 15 to 128.</item>
    /// <item>Unpaired surrogates and control characters (category Cc, including tab and newline) are rejected;
    ///   spaces and every other printable character, in any script, are allowed. Paste is allowed.</item>
    /// <item>There are no composition rules. The password is rejected only when it is a known common password,
    ///   is built from the username, or is trivially repetitive.</item>
    /// <item>Bytes for the KDF: UTF-8 of the NFC string. Nothing is truncated: longer input is rejected, never shortened.</item>
    /// </list>
    /// The checks below work on lower-cased copies only; they never change the bytes given to the KDF.
    /// </summary>
    public static class PasswordPolicy
    {
        public const int MinLength = 15;
        public const int MaxLength = 128;

        /// <summary>Version of the embedded, internally maintained blocklist (header line "# version: N").</summary>
        public const int BlocklistVersion = 2;

        private sealed class Lists
        {
            public readonly HashSet<string> Exact = new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<string> Stems = new HashSet<string>(StringComparer.Ordinal);
            public int Version;
        }

        private static readonly Lazy<Lists> Blocklist = new Lazy<Lists>(LoadBlocklist);

        public static int BlocklistCount => Blocklist.Value.Exact.Count;
        public static int BlocklistStemCount => Blocklist.Value.Stems.Count;
        public static int LoadedBlocklistVersion => Blocklist.Value.Version;

        /// <summary>Normalizes and validates; on success returns the UTF-8 bytes to use (caller wipes them).</summary>
        public static PasswordProblem Check(string password, string canonicalUsername, out byte[] utf8)
        {
            utf8 = null;
            if (password == null) return PasswordProblem.TooShort;
            string nfc;
            try { nfc = password.Normalize(NormalizationForm.FormC); }
            catch (ArgumentException) { return PasswordProblem.InvalidCharacters; } // invalid UTF-16 (unpaired surrogate)
            int count = 0;
            for (int i = 0; i < nfc.Length; i++)
            {
                char c = nfc[i];
                if (char.IsHighSurrogate(c)) { if (i + 1 >= nfc.Length || !char.IsLowSurrogate(nfc[i + 1])) return PasswordProblem.InvalidCharacters; i++; }
                else if (char.IsLowSurrogate(c)) return PasswordProblem.InvalidCharacters;
                else if (char.GetUnicodeCategory(c) == UnicodeCategory.Control) return PasswordProblem.InvalidCharacters;
                count++;
            }
            if (count < MinLength) return PasswordProblem.TooShort;
            if (count > MaxLength) return PasswordProblem.TooLong;

            var lower = nfc.ToLowerInvariant();
            if (IsCommon(lower)) return PasswordProblem.Common;
            // The same text typed with the wrong keyboard layout (Persian standard layout on Latin keys).
            var latin = PersianLayoutToLatin(lower);
            if (latin != null && (IsCommon(latin) || IsRepetitive(latin))) return PasswordProblem.Common;
            var persian = LatinLayoutToPersian(lower); // and Persian words typed on Latin keys
            if (persian != null && IsCommon(persian)) return PasswordProblem.Common;
            if (!string.IsNullOrEmpty(canonicalUsername) && StripSeparators(lower).Replace(StripSeparators(canonicalUsername), "").Length < 8) return PasswordProblem.ContainsUsername;
            if (IsRepetitive(lower)) return PasswordProblem.Repetitive;
            utf8 = Encoding.UTF8.GetBytes(nfc);
            return PasswordProblem.None;
        }

        /// <summary>UTF-8 of the NFC form, for verifying a login attempt (no policy checks: old passwords keep working).</summary>
        public static byte[] LoginBytes(string password)
        {
            if (string.IsNullOrEmpty(password)) return null;
            try { return Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC)); }
            catch (ArgumentException) { return null; }
        }

        // Separators ignored by the blocklist comparison: white space, - _ . and ZERO WIDTH NON-JOINER (Persian half-space).
        private static string StripSeparators(string s) => new string(s.Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_' && c != '.' && c != '‌').ToArray());

        private static bool IsCommon(string lower)
        {
            var lists = Blocklist.Value;
            var stripped = StripSeparators(lower);
            if (lists.Exact.Contains(lower) || lists.Exact.Contains(stripped)) return true;
            // A predictable word ("stem") alone or repeated, with only digits (any script) and symbols around it:
            // "Parvnegar1403!", "password password 2026", Persian "school" + Persian digits, "p@ssw0rd2026".
            return IsStemPattern(RemoveDigitsAndSymbols(stripped), lists) || IsStemPattern(RemoveDigitsAndSymbols(Unleet(stripped)), lists);
        }

        private static bool IsStemPattern(string letters, Lists lists)
        {
            if (letters.Length == 0) return false;
            if (lists.Stems.Contains(letters)) return true;
            for (int unit = 3; unit <= letters.Length / 2; unit++)
            {
                if (letters.Length % unit != 0) continue;
                var stem = letters.Substring(0, unit);
                if (!lists.Stems.Contains(stem)) continue;
                bool rep = true;
                for (int i = unit; i < letters.Length && rep; i += unit) rep = string.CompareOrdinal(letters, i, stem, 0, unit) == 0;
                if (rep) return true;
            }
            return false;
        }

        private static string RemoveDigitsAndSymbols(string s) => new string(s.Where(c => !char.IsDigit(c) && !char.IsPunctuation(c) && !char.IsSymbol(c)).ToArray());

        /// <summary>Common substitutions: @ to a, $ to s, and 0 / 1 / 3 between two letters to o / i / e.</summary>
        private static string Unleet(string s)
        {
            var b = s.ToCharArray();
            for (int i = 0; i < b.Length; i++)
            {
                if (b[i] == '@') b[i] = 'a';
                else if (b[i] == '$') b[i] = 's';
                else if ((b[i] == '0' || b[i] == '1' || b[i] == '3') && i > 0 && i + 1 < b.Length && char.IsLetter(s[i - 1]) && char.IsLetter(s[i + 1]))
                    b[i] = b[i] == '0' ? 'o' : b[i] == '1' ? 'i' : 'e';
            }
            return new string(b);
        }

        // Persian standard keyboard letters (ISIRI 9147) and the QWERTY keys that produce them, including the
        // Arabic Yeh (U+064A) and Kaf (U+0643) variants. Escaped so this file stays ASCII.
        private const string PersianKeys =
            "ضصثقفغعهخحجچ" + // q w e r t y u i o p [ ]
            "شسیبلاتنمکگ" +       // a s d f g h j k l ; '
            "ظطزرذدپو" +                         // z x c v b n m ,
            "يك";                                                              // d ;
        private const string LatinKeys = "qwertyuiop[]" + "asdfghjkl;'" + "zxcvbnm," + "d;";

        /// <summary>Latin text the user meant when Persian letters were typed on Latin keys, or null when there are none.</summary>
        private static string PersianLayoutToLatin(string s)
        {
            bool any = false;
            var b = new StringBuilder(s.Length);
            foreach (var c in s)
            {
                int k = PersianKeys.IndexOf(c);
                if (k >= 0) { b.Append(LatinKeys[k]); any = true; }
                else b.Append(c);
            }
            return any ? b.ToString() : null;
        }

        /// <summary>Persian text the user meant when Latin keys were pressed with the Persian layout intended, or null when there are no such keys.</summary>
        private static string LatinLayoutToPersian(string s)
        {
            bool any = false;
            var b = new StringBuilder(s.Length);
            foreach (var c in s)
            {
                int k = c == ',' ? -1 : LatinKeys.IndexOf(c); // ',' and ';' stay: too common as plain punctuation
                if (k >= 0 && k < 31 && c != ';') { b.Append(PersianKeys[k]); any = true; }
                else b.Append(c);
            }
            return any ? b.ToString() : null;
        }

        /// <summary>Persian (U+06F0-U+06F9) and Arabic-Indic (U+0660-U+0669) digits as ASCII digits, for pattern checks only.</summary>
        private static string AsciiDigits(string s)
        {
            var b = s.ToCharArray();
            for (int i = 0; i < b.Length; i++)
            {
                if (b[i] >= '۰' && b[i] <= '۹') b[i] = (char)('0' + (b[i] - '۰'));
                else if (b[i] >= '٠' && b[i] <= '٩') b[i] = (char)('0' + (b[i] - '٠'));
            }
            return new string(b);
        }

        /// <summary>
        /// Rejects passwords with at most 3 distinct characters, and passwords that are a short unit repeated
        /// (e.g. "abcabcabcabcabc"). Also rejects passwords that are only a run of consecutive characters
        /// ("123456789012345", "abcdefghijklmnop", "qwertyuiopasdfgh"), in Latin, Persian or Arabic-Indic digits,
        /// and walks along the Latin or Persian keyboard rows.
        /// </summary>
        private static bool IsRepetitive(string s)
        {
            s = AsciiDigits(s);
            var cps = new List<int>();
            for (int i = 0; i < s.Length; i++) { cps.Add(char.ConvertToUtf32(s, i)); if (char.IsHighSurrogate(s[i])) i++; }
            if (cps.Distinct().Count() <= 3) return true;
            for (int unit = 1; unit <= cps.Count / 3; unit++)
            {
                bool rep = true;
                for (int i = unit; i < cps.Count && rep; i++) rep = cps[i] == cps[i % unit];
                if (rep) return true;
            }
            int seq = 1;
            for (int i = 1; i < cps.Count; i++)
            {
                int d = cps[i] - cps[i - 1];
                if (d == 1 || d == -1 || (cps[i - 1] == '9' && cps[i] == '0') || (cps[i - 1] == '0' && cps[i] == '9')) seq++;
            }
            if (seq == cps.Count) return true;
            const string rows = "qwertyuiopasdfghjklzxcvbnm1234567890";
            if (rows.Contains(s) || new string(rows.Reverse().ToArray()).Contains(s)) return true;
            var walk = PersianLayoutToLatin(s); // a walk along the Persian keyboard rows
            const string keys = "qwertyuiop[]asdfghjkl;'zxcvbnm,";
            return walk != null && (keys.Contains(walk) || new string(keys.Reverse().ToArray()).Contains(walk));
        }

        /// <summary>
        /// Loads the embedded list: "# version: N" header, exact entries (one per line), and stems ("~word").
        /// Memory is bounded by the embedded file (a few thousand short strings at most); the lookup is a hash set.
        /// </summary>
        private static Lists LoadBlocklist()
        {
            var lists = new Lists();
            var asm = typeof(PasswordPolicy).GetTypeInfo().Assembly;
            using (var st = asm.GetManifestResourceStream("ParvNegar.Security.common-passwords.txt"))
            {
                if (st == null) throw new InvalidOperationException("Embedded password blocklist missing.");
                using (var r = new StreamReader(st, new UTF8Encoding(false, true)))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        line = line.Trim();
                        if (line.StartsWith("# version:", StringComparison.Ordinal))
                        {
                            lists.Version = int.Parse(line.Substring(10).Trim(), NumberStyles.None, CultureInfo.InvariantCulture);
                            continue;
                        }
                        if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                        if (line.StartsWith("~", StringComparison.Ordinal))
                        {
                            var stem = RemoveDigitsAndSymbols(StripSeparators(line.Substring(1).Normalize(NormalizationForm.FormC).ToLowerInvariant()));
                            if (stem.Length >= 3) lists.Stems.Add(stem);
                            continue;
                        }
                        var lower = line.Normalize(NormalizationForm.FormC).ToLowerInvariant();
                        lists.Exact.Add(lower);
                        lists.Exact.Add(StripSeparators(lower));
                    }
                }
            }
            if (lists.Version != BlocklistVersion) throw new InvalidOperationException("Embedded password blocklist version mismatch.");
            return lists;
        }
    }
}
