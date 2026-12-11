using ParvNegar.Application.School;
using ParvNegar.Domain;

namespace ParvNegar.App.ViewModels
{
    /// <summary>Persian strings of the student profile record page (Phase 4). Source labels are kept as in the source forms.</summary>
    public static partial class Strings
    {
        public const string RecordTitle = "پرونده دانش‌آموز";
        public const string RecordIntro = "اطلاعات هر بخش جداگانه ذخیره می‌شود. سال بسته، ثبت‌نام حذف‌شده و پرونده سطل بازیافت فقط‌خواندنی هستند.";
        public const string OpenRecord = "باز کردن پرونده";
        public const string OpenRecordNeedsEnrollment = "برای باز کردن پرونده، دانش‌آموزی را انتخاب کنید که در سال انتخاب‌شده ثبت‌نام دارد.";
        public const string BackToStudents = "بازگشت به فهرست";
        public const string ConfirmLeaveUnsaved = "تغییرهای ذخیره‌نشده دارید. برای رفتن بدون ذخیره دوباره «بازگشت» را بزنید.";
        public const string NoRecordAccess = "دسترسی مشاهده هیچ بخشی از پرونده به این حساب داده نشده است.";
        public const string RecordReadOnly = "فقط‌خواندنی: ";
        public const string RecordNotFound = "این ثبت‌نام یافت نشد یا دیگر قابل مشاهده نیست.";
        public const string StudentLabel = "دانش‌آموز";
        public const string YearLabel = "سال تحصیلی";
        public const string ClassLabel = "کلاس";
        public const string TeacherLabel = "نام معلم";
        public const string FatherLabel = "نام پدر";
        public const string Unknown = "نامشخص";
        public const string SaveSection = "ذخیره این بخش";
        public const string CancelSection = "لغو تغییرها";
        public const string Unsaved = "تغییر ذخیره‌نشده";
        public const string VersionLabel = "نسخه ذخیره‌شده: ";

        // Assessment sheet (source Form A labels)
        public const string TabAssessment = "آموزشی — کارنامه";
        public const string RowNumber = "ردیف";
        public const string SheetSubjects = "مواد درسی";
        public const string Remarks = "ملاحظات";
        public const string Behavior = "وضعیت تربیتی";
        public const string Analysis = "تحلیل عملکرد (ارتقاء، افت)";
        public const string LevelUnrecorded = "ثبت‌نشده";
        public const string LevelVeryGood = "خیلی خوب";
        public const string LevelGood = "خوب";
        public const string LevelAcceptable = "قابل قبول";
        public const string LevelNeedsEffort = "نیاز به تلاش بیشتر";
        public const string LevelNotApplicable = "مورد ندارد";
        public const string SheetSubjectNotApplicable = "این درس برای این پایه «غیرقابل اجرا» ثبت شده است.";
        public const string RetiredVersion = "نسخه قبلی (فقط‌خواندنی)";
        public const string NoSubjects = "برای این سال و پایه درسی تعریف نشده است. ابتدا در «دروس و دوره‌ها» درس اضافه کنید.";
        public const string NoPeriods = "برای این سال دوره ارزشیابی تعریف نشده است. مالک می‌تواند در «دروس و دوره‌ها» دوره اضافه کند.";
        public const string BehaviorPending = "شکل دقیق این بخش در فرم منبع مشخص نیست؛ به‌صورت متن آزاد نگهداری می‌شود.";

        // Seasons and visits (source Form B labels)
        public const string TabSeasons = "وضعیت تحصیلی (فصلی)";
        public const string SeasonsIntro = "وضعیت هر فصل جداگانه ثبت می‌شود و از ارزشیابی‌ها محاسبه نمی‌شود.";
        public const string Fall = "پاییز";
        public const string Winter = "زمستان";
        public const string Spring = "بهار";
        public const string SeasonUnset = "ثبت‌نشده";
        public const string SeasonEntered = "ثبت متن";
        public const string SeasonNotApplicable = "مورد ندارد";
        public const string TabVisits = "دیدار و بازدید";
        public const string VisitFollowUp = "ثبت موارد پیگیری در طرح دیدار";
        public const string VisitLog = "ثبت دیدار و بازدید";

        // Talents (source Form C)
        public const string TabTalents = "استعدادها و فعالیت‌ها";
        public const string TalentCompleted = "فرم تکمیل شده است (حتی بدون انتخاب)";
        public const string TalentNotStarted = "فرم هنوز تکمیل نشده است.";
        public const string TalentNoCatalog = "فهرست استعدادها خالی است. مالک می‌تواند در «دروس و دوره‌ها» آن را تنظیم کند.";
        public const string TalentRetired = " (غیرفعال)";

        // Talent catalog (Owner)
        public const string TalentCatalog = "فهرست استعدادها و فعالیت‌ها (مالک)";
        public const string TalentCatalogIntro = "دسته‌ها و گزینه‌ها را مالک تعیین می‌کند. گزینه استفاده‌شده تغییر نام نمی‌دهد و فقط غیرفعال می‌شود.";
        public const string TalentPreset = "استفاده از فهرست منبع (نیازمند تأیید مالک با فرم کاغذی)";
        public const string TalentCategory = "دسته";
        public const string TalentOption = "گزینه";
        public const string AddCategory = "افزودن دسته";
        public const string AddOption = "افزودن گزینه";
        public const string RetireCategory = "غیرفعال‌کردن دسته";
        public const string RetireOption = "غیرفعال‌کردن گزینه";
        public const string TalentLabelText = "عنوان دسته یا گزینه";
        public const string RenameSelected = "تغییر نام مورد انتخاب‌شده";

        // Promotion page (Phase 4 polish)
        public const string ColumnInclude = "انتخاب";
        public const string ColumnStudent = "دانش‌آموز";
        public const string ColumnFrom = "کلاس مبدأ";
        public const string ColumnDecision = "تصمیم";
        public const string ColumnTarget = "کلاس مقصد";
        public const string ColumnOutcome = "نتیجه";
        public const string PromotionCommittedState = "این انتقال ثبت شد. برای انتقال دیگری فهرست را دوباره بارگذاری کنید.";
        public const string NoPromotionRows = "دانش‌آموزی برای نمایش نیست. سال مبدأ و مقصد را انتخاب و «بارگذاری» را بزنید.";
        public const string Committed = "ثبت شد";
        public const string NoStudentsFound = "دانش‌آموزی یافت نشد.";

        public static string LevelName(AssessmentLevel? level)
        {
            switch (level)
            {
                case null: return LevelUnrecorded;
                case AssessmentLevel.VeryGood: return LevelVeryGood;
                case AssessmentLevel.Good: return LevelGood;
                case AssessmentLevel.Acceptable: return LevelAcceptable;
                case AssessmentLevel.NeedsMoreEffort: return LevelNeedsEffort;
                case AssessmentLevel.NotApplicable: return LevelNotApplicable;
                default: return LevelUnrecorded;
            }
        }

        public static string SeasonName(Season s) => s == Season.Fall ? Fall : s == Season.Winter ? Winter : Spring;

        /// <summary>Left-to-right embedding for dates, ranges and identifiers inside right-to-left text (digits and leading zeros kept).</summary>
        public static string Ltr(string text) => string.IsNullOrEmpty(text) ? text : "‪" + text + "‬";

        public static string SolarRange(System.DateTime start, System.DateTime end) =>
            Ltr(PersianText.ToPersianDigits(SchoolPageBase.FormatSolar(start))) + " تا " + Ltr(PersianText.ToPersianDigits(SchoolPageBase.FormatSolar(end)));

        public static string RecordError(string code)
        {
            switch (code)
            {
                case SchoolErrors.RecordStale: return "این بخش پس از بارگذاری توسط کاربر دیگری تغییر کرده است. تغییرهای شما ذخیره نشد؛ «لغو تغییرها» را بزنید تا نسخه تازه بارگذاری شود.";
                case SchoolErrors.RecordLocked: return "این پرونده اکنون قابل ویرایش نیست (سال بسته، ثبت‌نام حذف‌شده یا پرونده در سطل بازیافت).";
                case SchoolErrors.RecordYearNotActive: return "پرونده فقط در سال تحصیلی فعال قابل ویرایش است.";
                case SchoolErrors.RecordReference: return "یکی از درس‌ها، دوره‌ها یا گزینه‌ها دیگر فعال نیست. بخش را دوباره بارگذاری کنید.";
                case SchoolErrors.RecordTextTooLong: return "متن واردشده از حداکثر طول مجاز بیشتر است.";
                case SchoolErrors.RecordInput: return "اطلاعات این بخش معتبر نیست. آن را بررسی کنید.";
                case SchoolErrors.CatalogReferenced: return "این مورد در پرونده‌ها استفاده شده و نامش قابل تغییر نیست؛ می‌توانید آن را غیرفعال کنید.";
                case SchoolErrors.CatalogNotEmpty: return "فهرست منبع فقط برای فهرست خالی قابل استفاده است.";
                default: return null;
            }
        }
    }
}
