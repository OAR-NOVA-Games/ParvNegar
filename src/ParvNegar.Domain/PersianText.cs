using System.Text;

namespace ParvNegar.Domain
{
    /// <summary>
    /// Search-key normalization only (ADR-C12). Stored display text is never changed.
    /// Arabic Yeh/Kaf map to Persian, Persian/Arabic digits map to ASCII, ZWNJ and tatweel are removed.
    /// </summary>
    public static class PersianText
    {
        public static string SearchKey(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var sb = new StringBuilder(text.Length);
            bool lastSpace = false;
            foreach (char c in text)
            {
                char o = c;
                switch (c)
                {
                    case 'ي': o = 'ی'; break; // Arabic Yeh -> Persian Yeh
                    case 'ى': o = 'ی'; break; // Alef Maksura -> Persian Yeh
                    case 'ك': o = 'ک'; break; // Arabic Kaf -> Persian Keheh
                    case '‌': case 'ـ': continue; // ZWNJ, tatweel
                }
                int d = NationalId.DigitValue(o);
                if (d >= 0) o = (char)('0' + d);
                if (char.IsWhiteSpace(o)) { if (!lastSpace && sb.Length > 0) sb.Append(' '); lastSpace = true; continue; }
                lastSpace = false;
                sb.Append(o);
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// Normalizes entered names and catalog labels for storage: Arabic Yeh and Alef Maksura become Persian Yeh, Arabic Kaf
        /// becomes Persian Keheh, surrounding white space is removed and inner runs collapse to one space. ZWNJ is kept (it is
        /// meaningful in Persian). Never used for the configured school home title, which is stored byte for byte.
        /// </summary>
        public static string NormalizeLetters(string text)
        {
            if (text == null) return null;
            var sb = new StringBuilder(text.Length);
            bool lastSpace = false;
            foreach (char c in text)
            {
                char o = c == 'ي' || c == 'ى' ? 'ی' : c == 'ك' ? 'ک' : c;
                if (char.IsWhiteSpace(o) || char.IsControl(o)) { if (!lastSpace && sb.Length > 0) sb.Append(' '); lastSpace = true; continue; }
                lastSpace = false;
                sb.Append(o);
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>
        /// Like <see cref="NormalizeLetters"/> for multi-line text (profile and assessment text sections): each line is normalized,
        /// line breaks are kept as LF, and empty leading or trailing lines are removed. Returns null for null or blank text.
        /// </summary>
        public static string NormalizeMultiline(string text)
        {
            if (text == null) return null;
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var sb = new StringBuilder(text.Length);
            int pendingBreaks = 0;
            foreach (var line in lines)
            {
                var n = NormalizeLetters(line);
                if (n.Length == 0) { if (sb.Length > 0) pendingBreaks++; continue; }
                if (sb.Length > 0) sb.Append('\n', pendingBreaks + 1);
                pendingBreaks = 0;
                sb.Append(n);
            }
            return sb.Length == 0 ? null : sb.ToString();
        }

        /// <summary>ASCII digits to Persian digits for display (e.g., academic-year labels).</summary>
        public static string ToPersianDigits(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var chars = text.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (chars[i] >= '0' && chars[i] <= '9') chars[i] = (char)('۰' + (chars[i] - '0'));
            return new string(chars);
        }
    }
}
