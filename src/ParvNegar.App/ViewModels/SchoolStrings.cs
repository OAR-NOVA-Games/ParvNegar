using ParvNegar.Application.School;
using ParvNegar.Domain;

namespace ParvNegar.App.ViewModels
{
    /// <summary>Persian strings of the school and student pages (Phase 3B). Persian Yeh/Kaf only.</summary>
    public static partial class Strings
    {
        // Navigation
        public const string NavSchool = "سال تحصیلی و کلاس‌ها";
        public const string NavCatalogs = "دروس و دوره‌ها";
        public const string NavStudents = "دانش‌آموزان";
        public const string NavPromotion = "انتقال به سال بعد";

        // Years and classes
        public const string YearsTitle = "سال تحصیلی و کلاس‌ها";
        public const string YearsIntro = "سال تحصیلی از مهر تا پایان خرداد است. در هر زمان فقط یک سال فعال است و سال بسته فقط‌خواندنی می‌ماند.";
        public const string Years = "سال‌های تحصیلی";
        public const string NewYear = "سال جدید (سال شروع، مثل ۱۴۰۵)";
        public const string CreateYear = "ایجاد سال";
        public const string ActivateYear = "فعال‌سازی";
        public const string CloseYear = "بستن سال";
        public const string ConfirmCloseYear = "بستن سال برگشت‌ناپذیر است و همه اطلاعات آن سال فقط‌خواندنی می‌شود. برای تأیید دوباره «بستن سال» را بزنید.";
        public const string YearStateDraft = "پیش‌نویس";
        public const string YearStateActive = "فعال";
        public const string YearStateClosed = "بسته";
        public const string Teachers = "آموزگاران";
        public const string NewTeacher = "نام آموزگار";
        public const string AddTeacher = "افزودن آموزگار";
        public const string RetireTeacher = "غیرفعال‌کردن آموزگار";
        public const string Classes = "کلاس‌های سال انتخاب‌شده";
        public const string Grade = "پایه";
        public const string ClassCode = "کد کلاس";
        public const string ClassName = "نام کلاس";
        public const string Teacher = "آموزگار";
        public const string NoTeacher = "(بدون آموزگار)";
        public const string CreateClass = "ایجاد کلاس";
        public const string SaveClass = "ذخیره کلاس";
        public const string SelectYearFirst = "ابتدا یک سال تحصیلی انتخاب کنید.";

        // Correction
        public const string CorrectionTitle = "اصلاح سال بسته (فقط مالک)";
        public const string CorrectionIntro = "اصلاح حداکثر ۳۰ دقیقه طول می‌کشد، با قفل یا خروج پایان می‌یابد و ثبت رویداد می‌شود. وضعیت سال بسته تغییر نمی‌کند.";
        public const string CorrectionReason = "دلیل اصلاح";
        public const string OwnerPasswordLabel = "رمز عبور مالک";
        public const string StartCorrection = "شروع اصلاح";
        public const string EndCorrection = "پایان اصلاح";
        public const string CorrectionActive = "اصلاح فعال است. زمان باقی‌مانده (دقیقه): ";
        public const string CorrectionNone = "اصلاحی فعال نیست.";

        // Catalogs
        public const string CatalogsTitle = "دروس، دوره‌های ارزشیابی و اولویت ایثارگری";
        public const string CatalogsIntro = "فهرست‌ها برای هر سال جداگانه است. موارد استفاده‌شده حذف نمی‌شوند و فقط غیرفعال می‌شوند.";
        public const string Subjects = "دروس پایه";
        public const string SubjectName = "نام درس";
        public const string SubjectApplicable = "برای این پایه کاربرد دارد";
        public const string SubjectNotApplicable = "کاربرد ندارد";
        public const string AddSubject = "افزودن درس";
        public const string Retire = "غیرفعال‌کردن";
        public const string MoveUp = "بالا";
        public const string MoveDown = "پایین";
        public const string CopySubjectsFromPrevious = "رونوشت دروس از سال قبل";
        public const string Periods = "دوره‌های ارزشیابی";
        public const string PeriodsIntro = "تعداد دوره‌ها ثابت نیست. تاریخ‌ها باید داخل سال تحصیلی باشند و هم‌پوشانی نداشته باشند.";
        public const string PeriodName = "نام دوره";
        public const string PeriodStart = "از تاریخ (۱۴۰۵/۰۷/۰۱)";
        public const string PeriodEnd = "تا تاریخ";
        public const string AddPeriod = "افزودن دوره";
        public const string PresetTwo = "دو دوره (مهر تا آذر، دی تا اسفند)";
        public const string PresetThree = "سه فصل (پاییز، زمستان، بهار)";
        public const string InvalidDate = "تاریخ را به شکل ۱۴۰۵/۰۷/۰۱ وارد کنید.";
        public const string Priorities = "گزینه‌های اولویت ایثارگری";
        public const string PrioritiesIntro = "این فهرست را مالک تعیین می‌کند. هیچ گزینه‌ای از پیش ثبت نشده است.";
        public const string PriorityLabel = "عنوان گزینه";
        public const string AddPriority = "افزودن گزینه";
        public const string Retired = "غیرفعال";

        // Students
        public const string StudentsTitle = "دانش‌آموزان";
        public const string StudentsIntro = "جست‌وجو با نام یا کد ملی کامل. کد ملی بدون دسترسی لازم پوشیده نمایش داده می‌شود.";
        public const string SearchText = "نام یا کد ملی";
        public const string Search = "جست‌وجو";
        public const string AllYears = "همه سال‌ها";
        public const string AllGrades = "همه پایه‌ها";
        public const string PreviousPage = "صفحه قبل";
        public const string NextPage = "صفحه بعد";
        public const string ShowRecycleBin = "سطل بازیافت";
        public const string NewStudent = "دانش‌آموز جدید";
        public const string FirstName = "نام";
        public const string FamilyName = "نام خانوادگی";
        public const string FatherName = "نام پدر";
        public const string NationalIdLabel = "کد ملی";
        public const string NationalIdUnknown = "کد ملی نامشخص است";
        public const string AcknowledgeCheckDigit = "رقم کنترل نامعتبر است؛ آن را آگاهانه تأیید می‌کنم";
        public const string NationalIdHidden = "کد ملی پوشیده است و بدون تغییر می‌ماند.";
        public const string Enrollment = "ثبت‌نام سال";
        public const string Class = "کلاس";
        public const string Notes = "یادداشت";
        public const string Mother = "مادر";
        public const string Father = "پدر";
        public const string OtherGuardian = "سرپرست دیگر";
        public const string GuardianName = "نام";
        public const string Education = "تحصیلات";
        public const string Occupation = "شغل";
        public const string Mobile = "تلفن همراه";
        public const string FollowUpGuardian = "پیگیری با";
        public const string NotSpecified = "تعیین نشده";
        public const string TargetGroup = "جامعه هدف";
        public const string Yes = "بله";
        public const string No = "خیر";
        public const string Priority = "اولویت ایثارگری";
        public const string SensitiveSection = "اطلاعات حساس (دسترسی جداگانه)";
        public const string DefaultsPending = "مقادیر منتقل‌شده از سال قبل هنوز تأیید نشده است.";
        public const string ConfirmDefaults = "تأیید مقادیر برای این سال";
        public const string SaveStudent = "ذخیره";
        public const string RemoveEnrollment = "حذف ثبت‌نام این سال";
        public const string ConfirmRemoveEnrollment = "ثبت‌نام این سال به سطل بازیافت می‌رود و قابل بازگردانی است. برای تأیید دوباره بزنید.";
        public const string DeleteStudent = "انتقال به سطل بازیافت";
        public const string ConfirmDeleteStudent = "پرونده دانش‌آموز به سطل بازیافت می‌رود و قابل بازگردانی است. برای تأیید دوباره بزنید.";
        public const string RestoreStudent = "بازگردانی";
        public const string RestoreEnrollment = "بازگردانی ثبت‌نام";
        public const string Removed = "حذف‌شده";
        public const string Total = "تعداد کل: ";
        public const string NoEnrollmentInYear = "در این سال ثبت‌نام ندارد.";
        public const string EnrollInYear = "ثبت‌نام در سال انتخاب‌شده";
        public const string ReviewExisting = "پرونده موجود باز شد؛ آن را بررسی کنید.";

        // Promotion
        public const string PromotionTitle = "انتقال به سال تحصیلی بعد";
        public const string PromotionIntro = "ابتدا پیش‌نمایش بگیرید. ثبت نهایی یکجا انجام می‌شود؛ اگر حتی یک تعارض باشد هیچ تغییری ثبت نمی‌شود. اطلاعات سال قبل تغییر نمی‌کند.";
        public const string SourceYear = "سال مبدأ";
        public const string TargetYear = "سال مقصد";
        public const string LoadStudents = "بارگذاری دانش‌آموزان";
        public const string Decision = "تصمیم";
        public const string TargetClass = "کلاس مقصد";
        public const string Include = "انتخاب";
        public const string Preview = "پیش‌نمایش";
        public const string Commit = "ثبت نهایی انتقال";
        public const string ConfirmCommit = "انتقال یکجا ثبت می‌شود. برای تأیید دوباره «ثبت نهایی انتقال» را بزنید.";
        public const string PromotionDone = "انتقال ثبت شد. ثبت‌نام جدید: ";
        public const string PromotionAlreadyDone = "این انتقال قبلاً ثبت شده بود؛ تغییری انجام نشد.";
        public const string PreviewFirst = "ابتدا پیش‌نمایش بگیرید.";

        public static string YearState(AcademicYearState s) => s == AcademicYearState.Active ? YearStateActive : s == AcademicYearState.Closed ? YearStateClosed : YearStateDraft;

        public static string GradeName(int g)
        {
            switch (g)
            {
                case 1: return "اول"; case 2: return "دوم"; case 3: return "سوم";
                case 4: return "چهارم"; case 5: return "پنجم"; case 6: return "ششم";
                default: return g.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        public static string DecisionName(PromotionDecision d)
        {
            switch (d)
            {
                case PromotionDecision.Promote: return "ارتقا به پایه بعد";
                case PromotionDecision.Repeat: return "تکرار پایه";
                case PromotionDecision.Complete: return "پایان دوره ابتدایی (ششم)";
                case PromotionDecision.Withdraw: return "ترک تحصیل";
                case PromotionDecision.TransferOut: return "انتقال به مدرسه دیگر";
                default: return d.ToString();
            }
        }

        public static string TargetGroupName(TargetGroupState? s) => s == TargetGroupState.Yes ? Yes : s == TargetGroupState.No ? No : s == null ? "" : NotSpecified;

        public static string Outcome(PromotionItemOutcome o, string conflict)
        {
            switch (o)
            {
                case PromotionItemOutcome.Create: return "ثبت‌نام جدید ایجاد می‌شود";
                case PromotionItemOutcome.AlreadyApplied: return "قبلاً ثبت شده است";
                case PromotionItemOutcome.NoTarget: return "بدون ثبت‌نام در سال مقصد";
                default: return "تعارض: " + Conflict(conflict);
            }
        }

        public static string Conflict(string code)
        {
            switch (code)
            {
                case PromotionPlanner.ConflictTargetYearClosed: return "سال مقصد بسته است";
                case PromotionPlanner.ConflictSameYear: return "سال مقصد با سال مبدأ یکی است";
                case PromotionPlanner.ConflictSourceYearMismatch: return "ثبت‌نام در سال مبدأ نیست";
                case PromotionPlanner.ConflictFinalGrade: return "پایه ششم ارتقا ندارد؛ «پایان دوره» را انتخاب کنید";
                case PromotionPlanner.ConflictCompleteNotFinal: return "پایان دوره فقط برای پایه ششم است";
                case PromotionPlanner.ConflictMissingClass: return "کلاس مقصد انتخاب نشده است";
                case PromotionPlanner.ConflictClassWrongYear: return "کلاس مقصد در سال مقصد نیست";
                case PromotionPlanner.ConflictClassGradeMismatch: return "پایه کلاس مقصد درست نیست";
                case PromotionPlanner.ConflictDuplicateEnrollment: return "در سال مقصد ثبت‌نام دیگری دارد";
                case PromotionPlanner.ConflictDuplicateRequest: return "دانش‌آموز دو بار انتخاب شده است";
                case PromotionPlanner.ConflictUnexpectedClass: return "برای این تصمیم کلاس مقصد لازم نیست";
                default: return "نامشخص";
            }
        }

        /// <summary>Localized school error; never shows a technical message.</summary>
        public static string School(string code)
        {
            switch (code)
            {
                case null: return Saved;
                case SchoolErrors.NotFound: return "مورد موردنظر یافت نشد.";
                case SchoolErrors.NotConfigured: return ProfileMissing;
                case SchoolErrors.YearExists: return "این سال تحصیلی قبلاً ایجاد شده است.";
                case SchoolErrors.YearClosed: return "این سال تحصیلی بسته و فقط‌خواندنی است.";
                case SchoolErrors.InvalidTransition: return "این تغییر وضعیت برای سال تحصیلی مجاز نیست.";
                case SchoolErrors.SingleActiveYear: return "یک سال فعال دیگر وجود دارد؛ ابتدا آن را ببندید.";
                case SchoolErrors.ClassCodeExists: return "کد کلاس در این سال تکراری است.";
                case SchoolErrors.ClassInput: return "کلاس را درست انتخاب یا وارد کنید.";
                case SchoolErrors.ClassWrongYear: return "کلاس متعلق به این سال تحصیلی نیست.";
                case SchoolErrors.ClassGradeMismatch: return "پایه کلاس با پایه دانش‌آموز یکسان نیست.";
                case SchoolErrors.ClassInUse: return "این کلاس دانش‌آموز دارد.";
                case SchoolErrors.NameRequired: return "نام را وارد کنید (حداکثر طول را رعایت کنید).";
                case SchoolErrors.FirstNameRequired: return "نام دانش‌آموز را وارد کنید (حداکثر ۷۵ نویسه).";
                case SchoolErrors.FamilyNameRequired: return "نام خانوادگی را وارد کنید (حداکثر ۷۵ نویسه).";
                case SchoolErrors.FatherName: return "نام پدر حداکثر ۱۵۰ نویسه است.";
                case SchoolErrors.NationalIdFormat: return "کد ملی باید ۱۰ رقم باشد یا «نامشخص» را انتخاب کنید.";
                case SchoolErrors.NationalIdChecksum: return "رقم کنترل کد ملی درست نیست. اگر از درستی آن مطمئن هستید، تأیید آگاهانه را بزنید.";
                case SchoolErrors.NationalIdDuplicate: return "این کد ملی برای دانش‌آموز دیگری ثبت شده است. پرونده موجود را بررسی کنید؛ ادغام خودکار انجام نمی‌شود.";
                case SchoolErrors.NationalIdDuplicateDeleted: return "این کد ملی متعلق به پرونده‌ای در سطل بازیافت است. آن را بررسی و در صورت نیاز بازگردانی کنید.";
                case SchoolErrors.StudentDeleted: return "این پرونده در سطل بازیافت است.";
                case SchoolErrors.HasCurrentEnrollment: return "ابتدا ثبت‌نام سال جاری این دانش‌آموز را حذف کنید.";
                case SchoolErrors.EnrollmentExists: return "دانش‌آموز در این سال ثبت‌نام دارد.";
                case SchoolErrors.EnrollmentRemoved: return "این ثبت‌نام حذف شده است.";
                case SchoolErrors.GuardianInput: return "اطلاعات ولی را بررسی کنید.";
                case SchoolErrors.GuardianMobile: return "شماره تلفن فقط رقم است (۴ تا ۱۵ رقم).";
                case SchoolErrors.NotesTooLong: return "یادداشت بیش از حد طولانی است.";
                case SchoolErrors.PriorityInvalid: return "گزینه اولویت معتبر یا فعال نیست.";
                case SchoolErrors.PriorityReferenced: return "این گزینه استفاده شده و عنوان آن قابل تغییر نیست؛ می‌توانید آن را غیرفعال کنید.";
                case SchoolErrors.NotAllowed: return NotAllowed;
                case SchoolErrors.InvalidInput: return "اطلاعات واردشده معتبر نیست. آن را بررسی کنید.";
                case SchoolErrors.PeriodNotEmpty: return "این سال دوره دارد؛ الگو فقط برای سال بدون دوره است.";
                case SchoolErrors.PromotionConflicts: return "پیش‌نمایش تعارض دارد؛ هیچ تغییری ثبت نشد.";
                case SchoolErrors.PromotionEmpty: return "هیچ دانش‌آموزی انتخاب نشده است.";
                case SchoolErrors.PromotionOperationMismatch: return "این عملیات با فهرست دیگری ثبت شده است؛ دوباره پیش‌نمایش بگیرید.";
                case SchoolErrors.PromotionSource: return "یکی از ثبت‌نام‌های مبدأ معتبر نیست.";
                case AssessmentPeriodRules.ErrorName: return "نام دوره را وارد کنید.";
                case AssessmentPeriodRules.ErrorRange: return "تاریخ شروع باید پیش از تاریخ پایان باشد.";
                case AssessmentPeriodRules.ErrorOutsideYear: return "تاریخ‌ها باید داخل سال تحصیلی باشند.";
                case AssessmentPeriodRules.ErrorOverlap: return "این دوره با دوره دیگری هم‌پوشانی دارد.";
                default: return RecordError(code) ?? "انجام نشد. اطلاعات را بررسی کنید.";
            }
        }
    }
}
