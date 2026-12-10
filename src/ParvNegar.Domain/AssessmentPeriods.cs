using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ParvNegar.Domain
{
    /// <summary>One owner-configured assessment period of an academic year (EDU-03 / O-02, approved 2026-12-10).</summary>
    public sealed class AssessmentPeriodDefinition
    {
        public AssessmentPeriodDefinition(Guid id, string name, int order, DateTime start, DateTime end)
        {
            Id = id; Name = name; Order = order; Start = start.Date; End = end.Date;
        }

        public Guid Id { get; }
        public string Name { get; }
        public int Order { get; }
        public DateTime Start { get; }
        public DateTime End { get; }
    }

    public enum AssessmentPreset
    {
        /// <summary>The two source columns: Mehr–Azar and Dey–Esfand.</summary>
        SourceTwoPeriods = 0,
        /// <summary>Optional three-season starting point: autumn, winter, spring.</summary>
        ThreeSeasons = 1,
    }

    /// <summary>
    /// Validation of configurable assessment periods. There is no fixed number of periods: any count from one upward is valid
    /// when every enabled period has a name, start &lt;= end, lies inside its academic year (Mehr–Khordad) and does not overlap
    /// another enabled period of the same year. Presets are editable starting points, never mandatory curricula.
    /// </summary>
    public static class AssessmentPeriodRules
    {
        public const int MaxNameLength = 60;

        public const string ErrorName = "period.name";
        public const string ErrorOrder = "period.order";
        public const string ErrorRange = "period.range";
        public const string ErrorOutsideYear = "period.outside_year";
        public const string ErrorOverlap = "period.overlap";

        /// <summary>Returns null when valid, otherwise an error code. <paramref name="others"/> are the other enabled periods of the year.</summary>
        public static string Validate(int startSolarYear, string name, DateTime start, DateTime end, IEnumerable<AssessmentPeriodDefinition> others, Guid? self = null)
        {
            var n = PersianText.NormalizeLetters(name);
            if (string.IsNullOrEmpty(n) || n.Length > MaxNameLength) return ErrorName;
            if (start.Date > end.Date) return ErrorRange;
            if (start.Date < AcademicCalendar.StartDate(startSolarYear) || end.Date > AcademicCalendar.EndDate(startSolarYear)) return ErrorOutsideYear;
            foreach (var o in others ?? Enumerable.Empty<AssessmentPeriodDefinition>())
            {
                if (self.HasValue && o.Id == self.Value) continue;
                if (o.Start <= end.Date && start.Date <= o.End) return ErrorOverlap;
            }
            return null;
        }

        /// <summary>The periods of a preset for the given academic year, in order.</summary>
        public static IReadOnlyList<(string Name, DateTime Start, DateTime End)> Preset(AssessmentPreset preset, int startSolarYear)
        {
            var pc = new PersianCalendar();
            DateTime D(int y, int m, int d) => pc.ToDateTime(y, m, d, 0, 0, 0, 0).Date;
            DateTime EndOf(int y, int m) => D(y, m, pc.GetDaysInMonth(y, m));
            int y0 = startSolarYear, y1 = startSolarYear + 1;
            AcademicCalendar.StartDate(startSolarYear); // validates the range
            switch (preset)
            {
                case AssessmentPreset.SourceTwoPeriods:
                    return new[]
                    {
                        ("مهر تا آذر", D(y0, 7, 1), EndOf(y0, 9)),
                        ("دی تا اسفند", D(y0, 10, 1), EndOf(y0, 12)),
                    };
                case AssessmentPreset.ThreeSeasons:
                    return new[]
                    {
                        ("پاییز", D(y0, 7, 1), EndOf(y0, 9)),
                        ("زمستان", D(y0, 10, 1), EndOf(y0, 12)),
                        ("بهار", D(y1, 1, 1), EndOf(y1, 3)),
                    };
                default: throw new ArgumentOutOfRangeException(nameof(preset));
            }
        }

        public static string IsoDate(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        public static DateTime ParseIsoDate(string s) => DateTime.ParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
