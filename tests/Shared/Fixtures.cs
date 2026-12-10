using System;
using System.Globalization;

namespace ParvNegar.Tests.Shared
{
    /// <summary>
    /// Synthetic national IDs for every test project (AGENTS.md: national IDs in tests come from
    /// <see cref="InvalidCheckDigitNationalId"/>; they fail the check digit, so they cannot be real).
    /// </summary>
    public static partial class Fixtures
    {
        /// <summary>
        /// The configured school home title from SRS §1, byte for byte (plain spaces, no ZWNJ). It is school configuration,
        /// not student data.
        /// </summary>
        public const string SchoolTitle = "ثبت شاخص های آموزشی و پرورشی دانش آموزان جامعه هدف مدرسه شاهد شهیده شهناز کریمی";

        public static string InvalidCheckDigitNationalId(int seed)
        {
            var digits = (Math.Abs(seed) % 1000000000).ToString("D9", CultureInfo.InvariantCulture);
            int s = 0;
            for (int i = 0; i < 9; i++) s += (digits[i] - '0') * (10 - i);
            int r = s % 11;
            int valid = r < 2 ? r : 11 - r;
            int wrong = (valid + 1) % 10;
            var id = digits + wrong.ToString(CultureInfo.InvariantCulture);
            if (IsValidCheckDigit(id)) throw new InvalidOperationException("fixture generator produced a valid code");
            return id;
        }

        /// <summary>Independent reference implementation of the check digit, used to cross-check the product code.</summary>
        public static bool IsValidCheckDigit(string id)
        {
            if (id == null || id.Length != 10) return false;
            int s = 0;
            for (int i = 0; i < 9; i++) s += (id[i] - '0') * (10 - i);
            int r = s % 11, c = id[9] - '0';
            return (r < 2 && c == r) || (r >= 2 && c == 11 - r);
        }

        /// <summary>
        /// The only check-digit-valid value tests use: ten zeros. Repeated digits are never issued, so it cannot identify a
        /// real person; it exercises the "valid check digit" path without an acknowledgement.
        /// </summary>
        public const string RepeatedDigitsNationalId = "0000000000";

        /// <summary>Persian-digit form of a synthetic ID, to test digit normalization.</summary>
        public static string ToPersianDigits(string ascii)
        {
            var a = ascii.ToCharArray();
            for (int i = 0; i < a.Length; i++) if (a[i] >= '0' && a[i] <= '9') a[i] = (char)('۰' + (a[i] - '0'));
            return new string(a);
        }
    }
}
