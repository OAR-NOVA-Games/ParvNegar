using System;
using System.Collections.Generic;
using System.Linq;

namespace ParvNegar.Domain
{
    /// <summary>
    /// One cell of the educational assessment sheet (EDU-01). The four values are the source labels «خیلی خوب»، «خوب»،
    /// «قابل قبول»، «نیاز به تلاش بیشتر». An unrecorded cell has no value at all; <see cref="NotApplicable"/> is an explicit
    /// entry. There is no numeric conversion and no aggregation.
    /// </summary>
    public enum AssessmentLevel
    {
        VeryGood = 1,
        Good = 2,
        Acceptable = 3,
        NeedsMoreEffort = 4,
        NotApplicable = 9,
    }

    /// <summary>The three seasonal fields of the profile form (پاییز، زمستان، بهار). They are independent of assessment periods.</summary>
    public enum Season { Fall = 1, Winter = 2, Spring = 3 }

    /// <summary>The sections of a student's annual record. Each has its own permissions and its own concurrency version.</summary>
    public enum RecordSection { Assessment = 1, Seasons = 2, Visits = 3, Talents = 4 }

    public static class StudentRecordRules
    {
        public const int MaxRemark = 500;
        public const int MaxBehavior = 1000;
        public const int MaxAnalysis = 2000;
        public const int MaxSeasonText = 200;
        public const int MaxVisitText = 4000;
        public const int MaxTalentLabel = 120;
        public const int MaxTalentCategoryLabel = 100;

        public static bool IsLevel(int value) => Enum.IsDefined(typeof(AssessmentLevel), value);
        public static bool IsSeason(int value) => value >= 1 && value <= 3;
    }

    /// <summary>
    /// Talent and activity catalog transcription of SRS §6 (source `فرم استعداد .doc`). It is a normalized transcription that
    /// the owner still has to verify against the paper form, so it is never seeded automatically: the Owner may apply it as an
    /// editable starting point, like the assessment-period presets. No category or option is added beyond the SRS text.
    /// </summary>
    public static class TalentCatalogPreset
    {
        public static IReadOnlyList<(string Category, string[] Options)> SourceTranscription { get; } = new[]
        {
            ("فرهنگی هنری", new[] { "تئاتر (بازیگری)", "سرود", "خطاطی", "طراحی", "نقاشی", "نشریه", "کتاب‌داری" }),
            ("ورزشی", new[] { "شنا", "والیبال", "آمادگی جسمانی", "بسکتبال", "بدمینتون", "شطرنج", "برنامه‌ریزی در زمینه ورزش" }),
            ("مذهبی", new[] { "صوت قرآن", "برگزاری نماز جماعت", "برگزاری جشن‌های مذهبی", "صوت اذان", "مسابقه احکام", "تواشیح", "حفظ قرآن" }),
            ("علمی", new[] { "ریاضی", "علوم", "رباتیک", "پژوهشی", "کاردستی", "مسابقات علمی", "مقاله‌نویسی", "آموزش کامپیوتر / برنامه‌نویسی" }),
            ("تشکیلات دانش‌آموزی", new[] { "اجرای مراسم‌های صبحگاه", "حاملان قرآن", "شورای دانش‌آموزی کلاس", "سفیر سلامت", "اجرای جشنواره‌های مدرسه" }),
            ("اردویی", new[] { "اردوی علمی", "اردوی ورزشی", "بازدید مراکز پژوهشی و آموزشی", "بازدید از کارخانه‌ها و کارگاه‌های حرفه‌ای", "بازدید مراکز مذهبی" }),
        };
    }

    /// <summary>One printed page of the assessment sheet: a slice of the periods and a slice of the subject rows.</summary>
    public sealed class AssessmentPrintPage
    {
        public AssessmentPrintPage(int number, IReadOnlyList<Guid> periods, int firstSubject, int subjectCount)
        {
            Number = number; Periods = periods; FirstSubject = firstSubject; SubjectCount = subjectCount;
        }

        public int Number { get; }
        /// <summary>The period columns of this page, in the selected order.</summary>
        public IReadOnlyList<Guid> Periods { get; }
        public int FirstSubject { get; }
        public int SubjectCount { get; }
        /// <summary>Every page repeats the identity block and the column headers (school title, year, name, class).</summary>
        public bool RepeatsHeader => true;
    }

    /// <summary>
    /// Print-layout contract of the assessment sheet (input to the Phase 6 print engine; no rendering here). The source form has
    /// two period groups side by side. With at most <see cref="SourcePeriodsPerPage"/> periods the source two-column layout is
    /// kept. With more, the periods are split across pages horizontally in order, and long subject lists vertically; every page
    /// repeats the header. Every selected period and every subject appears exactly once: nothing is truncated or merged.
    /// </summary>
    public static class AssessmentPrintLayout
    {
        public const int SourcePeriodsPerPage = 2;

        public static IReadOnlyList<AssessmentPrintPage> Plan(IReadOnlyList<Guid> selectedPeriods, int subjectCount, int periodsPerPage = SourcePeriodsPerPage, int subjectsPerPage = 16)
        {
            if (selectedPeriods == null) throw new ArgumentNullException(nameof(selectedPeriods));
            if (selectedPeriods.Distinct().Count() != selectedPeriods.Count) throw new ArgumentException("A period is selected twice.", nameof(selectedPeriods));
            if (subjectCount < 0) throw new ArgumentOutOfRangeException(nameof(subjectCount));
            if (periodsPerPage < 1) throw new ArgumentOutOfRangeException(nameof(periodsPerPage));
            if (subjectsPerPage < 1) throw new ArgumentOutOfRangeException(nameof(subjectsPerPage));

            var pages = new List<AssessmentPrintPage>();
            var periodChunks = new List<IReadOnlyList<Guid>>();
            for (int i = 0; i < selectedPeriods.Count; i += periodsPerPage)
                periodChunks.Add(selectedPeriods.Skip(i).Take(periodsPerPage).ToArray());
            if (periodChunks.Count == 0) periodChunks.Add(new Guid[0]);
            int subjectPages = Math.Max(1, (subjectCount + subjectsPerPage - 1) / subjectsPerPage);
            foreach (var chunk in periodChunks)
                for (int s = 0; s < subjectPages; s++)
                {
                    int first = s * subjectsPerPage;
                    pages.Add(new AssessmentPrintPage(pages.Count + 1, chunk, first, Math.Min(subjectsPerPage, subjectCount - first)));
                }
            return pages;
        }
    }
}
