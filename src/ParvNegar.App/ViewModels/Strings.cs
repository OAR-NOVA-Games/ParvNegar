using System;
using ParvNegar.Application.Security;
using ParvNegar.Domain;
using ParvNegar.Licensing;
using ParvNegar.Security;

namespace ParvNegar.App.ViewModels
{
    /// <summary>
    /// Every customer-facing Persian string, in one place for review (UI-UX-REPORT.md §3 terminology).
    /// Technical exceptions are never shown: results are mapped to these messages.
    /// </summary>
    public static partial class Strings
    {
        // Shell
        public const string WindowTitle = "پرونگار";
        public const string Tagline = "سامانه مدیریت پرونده‌های دانش‌آموزی";
        public const string Start = "شروع";
        public const string About = "درباره";
        public const string Exit = "خروج";
        public const string Back = "بازگشت";
        public const string Close = "بستن";
        public const string ProfileMissing = "پیکربندی مدرسه یافت نشد.";
        public const string DevNotice = "نسخه توسعه؛ فقط برای آزمایش و بدون داده واقعی دانش‌آموزان";
        public const string PlaceholderTitle = "بخش‌های برنامه در حال آماده‌سازی است";
        public const string PlaceholderBody = "در این نسخه توسعه، پرونده دانش‌آموزان هنوز فعال نیست.";
        public const string PublisherPrefix = "محصولی از";
        public const string VersionPrefix = "نسخه";
        public const string DevSuffix = "(توسعه)";
        public const string AboutTitle = "درباره پرونگار";
        public const string AboutPublisher = "ناشر";
        public const string AboutDistribution = "توزیع";
        public const string AboutSchool = "مدرسه";
        public const string AboutCopyright = "© ۲۰۲۶؛ تمامی حقوق برای OAR NOVA Games Studio محفوظ است.";
        public const string AboutFont = "قلم وزیرمتن با مجوز آزاد SIL Open Font License (نسخه ۱٫۱)";
        public const string AboutOffline = "این نرم‌افزار بدون نیاز به اینترنت کار می‌کند.";
        public const string AboutLicense = "مجوز";
        public const string AlreadyRunning = "پرونگار هم‌اکنون روی این رایانه باز است. لطفاً از همان پنجره استفاده کنید.";
        public const string DataInUse = "پوشه داده‌های پرونگار هم‌اکنون در اختیار پنجره دیگری از پرونگار است؛ شاید با حساب کاربری دیگری از ویندوز روی همین رایانه. ابتدا آن پنجره را ببندید و دوباره تلاش کنید.";
        public const string DataFolderUnavailable = "پوشه داده‌های پرونگار در دسترس نیست یا امن نیست. برای حفظ اطلاعات، برنامه باز نمی‌شود. از مدیر رایانه بخواهید دسترسی پوشه را طبق راهنمای نصب درست کند.";
        public const string DataFolderInsecure = "دسترسی پوشه داده‌های پرونگار برای کاربران دیگر ویندوز باز است و برنامه نتوانست آن را محدود کند. برای حفظ اطلاعات، برنامه باز نمی‌شود. از مدیر رایانه بخواهید ابزار ترمیم دسترسی را اجرا کند.";
        public const string DataFolderLink = "پوشه داده‌های پرونگار یک میان‌بر (پیوند) به جای دیگری است. برای حفظ اطلاعات، برنامه از چنین پوشه‌ای استفاده نمی‌کند. از مدیر رایانه کمک بگیرید.";

        // Key generations, rotation, ownership transfer, maintenance and license repair (Phase 3A)
        // Interrupted security operation that local evidence cannot resolve (ADR-P3A-05)
        public const string GenerationAmbiguousText = "یک عملیات امنیتی (تعویض کلید یا انتقال مالکیت) درست پیش از ثبت نهایی متوقف شده و این رایانه دیگر نمی‌تواند نشان دهد که ثبت شده است یا نه (مثلاً پس از نصب دوباره ویندوز). برنامه هیچ فایلی را تغییر یا حذف نکرد. برای ادامه، از «تکمیل عملیات امنیتی نیمه‌کاره» استفاده کنید.";
        public const string InterruptedTitle = "تکمیل عملیات امنیتی نیمه‌کاره";
        public const string InterruptedOpen = "تکمیل عملیات امنیتی نیمه‌کاره";
        public const string InterruptedIntro = "روی این رایانه دو نسخه از کلیدهای امنیتی نگه داشته شده است: نسخه قبلی و نسخه جدیدی که عملیات نیمه‌کاره ساخته است. چون شواهد محلی (مثلاً پس از نصب دوباره ویندوز) از بین رفته است، برنامه نمی‌تواند بفهمد عملیات ثبت شده بود یا نه، و هیچ‌کدام را خودکار انتخاب نمی‌کند.";
        public const string InterruptedWhyBoth = "برای اینکه هیچ نسخه جعلی نتواند جای اطلاعات واقعی مدرسه را بگیرد، هر دو کلید بازیابی لازم است: کلید بازیابی قبلی فقط برای اثبات اینکه عملیات را مالک واقعی شروع کرده بود، و کلید بازیابی جدید برای مالک بعدی. عملیات فقط رو به جلو و فقط برای مالک بعدی کامل می‌شود؛ کلید قبلی به‌تنهایی هرگز نصب را به حالت قبل برنمی‌گرداند.";
        public const string InterruptedTransferNote = "اگر عملیات «انتقال مالکیت» بوده است، کلید قبلی متعلق به مالک پیشین است. مالک پیشین آن را خودش و جداگانه وارد کند و به مالک جدید نشان ندهد. مالک جدید هم کلید و رمز عبور خودش را محرمانه نگه دارد.";
        public const string InterruptedKeepKeys = "تا پایان این کار، هیچ‌یک از دو کلید بازیابی را از بین نبرید. اگر یکی از این دو کلید در دسترس نباشد، این نصب بسته می‌ماند و هر دو نسخه حفظ می‌شوند؛ OAR NOVA نیز نمی‌تواند اطلاعات را باز کند.";
        public const string InterruptedSourceKey = "کلید بازیابی قبلی (پیش از عملیات)";
        public const string InterruptedSuccessor = "نام کاربری مالک بعدی";
        public const string InterruptedTargetKey = "کلید بازیابی جدید مالک بعدی";
        public const string InterruptedCheck = "بررسی";
        public const string InterruptedVerified = "هر دو کلید و سازگاری کامل دو نسخه بررسی شد. هنوز هیچ تغییری ثبت نشده است.";
        public const string InterruptedSummaryKind = "نوع عملیات";
        public const string InterruptedSummaryGenerations = "نسخه کلید";
        public const string InterruptedConfirmText = "با تأیید، نسخه جدید برای همیشه نسخه معتبر این نصب می‌شود و دیگر به نسخه قبلی برنمی‌گردد. سپس برای مالک بعدی رمز عبور تازه تنظیم و یک کلید بازیابی جایگزین ساخته می‌شود؛ کلید جدید فعلی تا تأیید کلید جایگزین معتبر می‌ماند.";
        public const string InterruptedConfirmCheck = "می‌دانم که این کار برگشت‌پذیر نیست و می‌خواهم عملیات را کامل کنم.";
        public const string InterruptedComplete = "تکمیل عملیات";
        public const string InterruptedConfirmRequired = "برای ادامه، تأیید را علامت بزنید.";
        public static string InterruptedKind(string kind) => kind == "transfer" ? "انتقال مالکیت" : "تعویض کلید اصلی";
        public static string InterruptedGenerations(long from, long to) => "از نسخه " + PersianText.ToPersianDigits(from.ToString(System.Globalization.CultureInfo.InvariantCulture)) + " به نسخه " + PersianText.ToPersianDigits(to.ToString(System.Globalization.CultureInfo.InvariantCulture));
        public const string InterruptedCommittedPending = "نسخه جدید ثبت و انتخاب شد، اما ورود مالک بعدی هنوز تمام نشده است. با نام کاربری مالک بعدی و کلید بازیابی جدید، بازیابی دسترسی مالک را انجام دهید؛ کلید قبلی دیگر کار نمی‌کند.";
        public const string RotationCommittedPending = "عملیات ثبت شد و کلید بازیابی جدید معتبر است، اما مرحله پایانی آن هنوز انجام نشده است. دوباره وارد شوید تا برنامه آن را کامل کند. این عملیات به حالت قبل برنگشته است.";

        public static string For(InterruptedGenerationOutcome o)
        {
            switch (o.Result)
            {
                case InterruptedGenerationResult.Success: return null;
                case InterruptedGenerationResult.NotAvailable: return "این نصب در وضعیتی نیست که این کار لازم باشد، یا پوشه‌های امنیتی آن ناشناخته یا چندگانه‌اند. هیچ تغییری انجام نشد. اگر ورود ممکن نیست، با پشتیبانی تماس بگیرید.";
                case InterruptedGenerationResult.InvalidCredentials: return "یکی از کلیدهای بازیابی یا نام کاربری مالک بعدی درست نیست.";
                case InterruptedGenerationResult.InvalidCode: return "یکی از کلیدها نادرست تایپ شده است. نویسه‌ها را با دقت دوباره بررسی کنید.";
                case InterruptedGenerationResult.Throttled: return "به دلیل تلاش‌های ناموفق، لطفاً " + TimeLeft(o.RetryAfter) + " دیگر دوباره تلاش کنید.";
                case InterruptedGenerationResult.Busy: return "عملیات قبلی هنوز در حال انجام است. چند لحظه صبر کنید.";
                case InterruptedGenerationResult.LicenseInvalid: return "مجوز معتبرِ همین نصب روی این رایانه نیست. ابتدا مجوز درست را وارد کنید.";
                case InterruptedGenerationResult.PasswordPolicy: return For(o.PasswordProblem);
                case InterruptedGenerationResult.WrongState: return "این کار در وضعیت فعلی امکان‌پذیر نیست. دوباره بررسی را انجام دهید.";
                case InterruptedGenerationResult.Refused: return "سازگاری دو نسخه یا اصالت نسخه جدید قابل اثبات نیست. برای حفظ اطلاعات، هیچ تغییری انجام نشد و هر دو نسخه نگه داشته شد. با پشتیبانی تماس بگیرید.";
                case InterruptedGenerationResult.Expired: return "زمان تأیید به پایان رسید یا نشست قفل شد. هیچ تغییری انجام نشد؛ دوباره بررسی را انجام دهید.";
                case InterruptedGenerationResult.CommitFailed: return "ثبت نهایی انجام نشد و هیچ تغییری ثبت نشد. هر دو نسخه حفظ شده‌اند؛ دوباره تلاش کنید.";
                case InterruptedGenerationResult.CommittedRecoveryPending: return InterruptedCommittedPending;
                default: return "عملیات انجام نشد.";
            }
        }

        public const string GenerationInvalidText = "فایل‌های امنیتی این نصب با هم سازگار نیستند یا ممکن است یک عملیات امنیتی نیمه‌کاره مانده باشد. برای حفظ اطلاعات، برنامه هیچ فایلی را تغییر یا حذف نکرد. پیش از هر اقدامی با پشتیبانی OAR NOVA تماس بگیرید.";
        public const string OperationRolledBack = "عملیات امنیتی قبلی (تعویض کلید یا انتقال مالکیت) پیش از ثبت نهایی متوقف شده بود و به حالت قبل بازگردانده شد. کلید بازیابی جدیدی که در آن عملیات نمایش داده شد معتبر نیست و باید آن را از بین ببرید. کلید بازیابی قبلی که تأیید کرده بودید همچنان معتبر است.";
        public const string SecurityStatusTitle = "وضعیت امنیتی";
        public const string KeyGeneration = "نسل کلید اصلی";
        public const string RecoveryKeyStatus = "کلید بازیابی";
        public const string RecoveryKeyConfirmedStatus = "تأییدشده";
        public const string LicenseRevisionLabel = "نسخه مجوز ثبت‌شده";
        public const string AwaitingReEnrolment = "حساب‌های منتظر رمز موقت تازه";
        public const string RotationTitle = "تعویض کلید اصلی داده‌ها";
        public const string RotationIntro = "با این کار کلید اصلی تازه‌ای ساخته می‌شود، پایگاه داده با آن دوباره رمزگذاری می‌شود و کلید بازیابی تازه‌ای می‌گیرید. این کار را وقتی انجام دهید که ممکن است کسی به کلید یا فایل‌های قبلی دسترسی پیدا کرده باشد.";
        public const string RotationConsequences = "پیش از شروع بدانید:\n• در طول کار، هیچ کار دیگری در برنامه انجام نمی‌شود.\n• سایر کاربران پس از پایان کار باید از شما رمز موقت تازه بگیرند؛ دسترسی‌هایشان حفظ می‌شود.\n• کلید بازیابی قبلی تا لحظه ثبت نهایی معتبر می‌ماند و پس از آن باطل می‌شود.\n• نسخه‌های پشتیبان و فایل‌هایی که قبلاً کپی شده‌اند با این کار باطل نمی‌شوند.";
        public const string RotationStart = "شروع تعویض کلید";
        public const string ReauthPrompt = "برای ادامه، رمز عبور فعلی خود را دوباره وارد کنید";
        public const string RotationProgress = "در حال انجام؛ لطفاً برنامه را نبندید.";
        public const string RotationConfirmIntro = "کلید بازیابی تازه را یادداشت کنید و برای تأیید، بخش آخر آن را تایپ کنید. تا پیش از تأیید، هیچ تغییری ثبت نهایی نمی‌شود و کلید قبلی معتبر است.";
        public const string RotationCommit = "تأیید و ثبت نهایی";
        public const string RotationCancel = "انصراف";
        public const string RotationDone = "کلید اصلی با موفقیت تعویض شد. برای ادامه دوباره وارد شوید.";
        public const string RotationCancelled = "عملیات لغو شد و هیچ تغییری ثبت نشد. کلید بازیابی قبلی همچنان معتبر است.";
        public const string TransferTitle = "انتقال مالکیت نصب";
        public const string TransferIntro = "مالکیت این نصب به حساب دیگری منتقل می‌شود. مالک جدید رمز عبور و کلید بازیابی خود را خودش تعیین و تأیید می‌کند. حساب شما پس از ثبت نهایی غیرفعال می‌شود. مجوز و اطلاعات مدرسه تغییر نمی‌کند.";
        public const string TransferNotGuaranteed = "این انتقال، نسخه‌هایی را که کسی پیش‌تر از داده‌ها یا کلیدها برداشته، یا رمزی را که هنگام تایپ دیده شده، باطل نمی‌کند. مدیر رایانه نیز همچنان به فایل‌ها دسترسی دارد.";
        public const string TransferRecipientExisting = "انتقال به یکی از کاربران موجود";
        public const string TransferRecipientNew = "انتقال به حساب تازه";
        public const string TransferHandover = "اکنون صفحه‌کلید را به مالک جدید بدهید. مالک جدید باید رمزهای خود را شخصاً وارد کند.";
        public const string RecipientCurrentPassword = "رمز عبور فعلی مالک جدید";
        public const string RecipientNewPassword = "رمز عبور تازه مالک جدید";
        public const string TransferStart = "شروع انتقال مالکیت";
        public const string TransferDone = "مالکیت منتقل شد. مالک جدید باید با رمز عبور تازه خود وارد شود.";
        public const string MaintenanceTitle = "تکمیل عملیات امنیتی";
        public const string BackupOfferIntro = "کلید تازه ثبت شده است. پیشنهاد می‌شود همین حالا یک نسخه پشتیبان رمزگذاری‌شده تازه بسازید. نسخه‌های پشتیبان قدیمی هنوز داده‌ها و کلید نسل قبلی را دارند؛ آن‌ها را در جای امن نگه دارید یا نابود کنید.";
        public const string BackupPassphrase = "عبارت عبور نسخه پشتیبان (دست‌کم ۱۵ نویسه)";
        public const string BackupPassphraseRepeat = "تکرار عبارت عبور نسخه پشتیبان";
        public const string BackupCreate = "ساخت نسخه پشتیبان تازه";
        public const string BackupDecline = "فعلاً نه؛ ادامه بدون نسخه پشتیبان";
        public const string BackupDeclineWarning = "اگر نسخه پشتیبان تازه نسازید، برای بازگرداندن دسترسی فقط به کلید بازیابی تأییدشده و نسخه‌های پشتیبان قبلی تکیه دارید.";
        public const string BackupCreated = "نسخه پشتیبان ساخته و درستی آن با بازگردانی آزمایشی بررسی شد.";
        public const string BackupFailed = "ساخت نسخه پشتیبان انجام نشد و هیچ نسخه پشتیبانی ساخته نشد. می‌توانید دوباره تلاش کنید یا بدون آن ادامه دهید.";
        public const string BackupFileFilter = "نسخه پشتیبان پرونگار (*.pnbk)|*.pnbk";
        public const string RetirementBlocked = "حذف فایل‌های نسل قبلی کلید کامل نشد (فایل ناشناخته یا قفل‌شده). تا رفع آن، برنامه در حالت محدود می‌ماند. پس از بستن برنامه‌های دیگر دوباره تلاش کنید یا با پشتیبانی تماس بگیرید.";
        public const string RetirementRetry = "تلاش دوباره";
        public const string LicenseRepairTitle = "ترمیم مجوز";
        /// <summary>Repair state: the floor is newer than the installed file (a newer file is not necessarily on this computer).</summary>
        public const string LicenseRepairFloorNewer = "این نصب قبلاً نسخه تازه‌تری از همین مجوز را پذیرفته است و مجوز نصب‌شده از آن قدیمی‌تر است. فایل همان نسخه تازه‌تر یا نسخه‌ای جدیدتر از آن را وارد کنید.";
        public const string LicenseRepairIntro = "مجوز نصب‌شده با آخرین نسخه مجوزی که این نصب پذیرفته است سازگار نیست (قدیمی‌تر یا با محتوای متفاوت). تا نصب مجوز درست، هیچ اطلاعاتی باز نمی‌شود. فایل مجوز تازه‌تر یا همان مجوز قبلی را وارد کنید.";
        public const string SignOut = "خروج از حساب";

        public static string For(RotationResult r)
        {
            switch (r)
            {
                case RotationResult.Success: return null;
                case RotationResult.InvalidTicket: return "تأیید رمز عبور منقضی شده یا قبلاً استفاده شده است. رمز عبور را دوباره وارد کنید.";
                case RotationResult.Unauthorized: return NotAllowed;
                case RotationResult.WrongState: return "این عملیات در وضعیت فعلی ممکن نیست. ابتدا کلید بازیابی را تأیید کنید و از نبودن عملیات نیمه‌کاره مطمئن شوید.";
                case RotationResult.LicenseInvalid: return "برای این عملیات، مجوز معتبر لازم است.";
                case RotationResult.Busy: return "عملیات قبلی هنوز در حال انجام است. چند لحظه صبر کنید.";
                case RotationResult.InsufficientSpace: return "فضای خالی دیسک برای انجام امن این عملیات کافی نیست. فضای بیشتری آزاد کنید و دوباره تلاش کنید.";
                case RotationResult.IoFailure: return "به دلیل خطای خواندن یا نوشتن فایل، عملیات متوقف شد و هیچ تغییری ثبت نشد.";
                case RotationResult.AuditBroken: return "سوابق امنیتی فعلی سالم نیستند؛ برای اینکه سوابق آسیب‌دیده مهر و موم نشوند، عملیات شروع نشد. با پشتیبانی تماس بگیرید.";
                case RotationResult.Cancelled: return RotationCancelled;
                case RotationResult.InvalidRecipient: return "مالک جدید انتخاب‌شده معتبر نیست (حساب غیرفعال، تکراری یا خود شما).";
                case RotationResult.InvalidCredentials: return "رمز عبور فعلی مالک جدید درست نیست.";
                case RotationResult.Throttled: return "به دلیل تلاش‌های ناموفق، کمی بعد دوباره تلاش کنید.";
                case RotationResult.WrongCode: return RecoveryKeyConfirmWrong;
                case RotationResult.RolledBack: return "قفل نشست پیش از ثبت نهایی رخ داد؛ عملیات به حالت قبل بازگشت و کلید بازیابی قبلی معتبر است.";
                case RotationResult.CommitUncertain: return GenerationInvalidText;
                case RotationResult.CommittedPendingMaintenance: return RotationCommittedPending;
                case RotationResult.DeviceUnavailable: return "کلید امنیتی این رایانه در دسترس نیست.";
                default: return "عملیات انجام نشد.";
            }
        }

        // License
        public const string LicenseTitle = "مجوز نرم‌افزار";
        public const string LicenseIntro = "برای استفاده از پرونگار، این رایانه باید مجوز معتبر داشته باشد. فعال‌سازی کاملاً بدون اینترنت انجام می‌شود.";
        public const string LicenseStep1 = "۱. فایل درخواست فعال‌سازی را بسازید و برای OAR NOVA بفرستید.";
        public const string LicenseStep2 = "۲. فایل مجوزی را که دریافت کرده‌اید وارد کنید.";
        public const string CreateRequest = "ساخت فایل درخواست";
        public const string ImportLicense = "وارد کردن فایل مجوز";
        public const string RequestSaved = "فایل درخواست ذخیره شد. کد تأیید آن را هنگام تماس با پشتیبانی اعلام کنید:";
        public const string RequestNoSecrets = "این فایل هیچ رمز عبور، کلید یا اطلاعات دانش‌آموزی ندارد.";
        public const string LicenseValid = "مجوز این رایانه معتبر است.";
        public const string LicenseNone = "هنوز مجوزی روی این رایانه نصب نشده است.";
        public const string LicensePerpetual = "دائمی";
        public const string LicenseCustomer = "مشتری";
        public const string LicenseId = "شناسه مجوز";
        public const string LicenseType = "نوع مجوز";
        public const string Continue = "ادامه";
        public const string RequestFileFilter = "درخواست فعال‌سازی پرونگار (*.pnreq)|*.pnreq";
        public const string LicenseFileFilter = "مجوز پرونگار (*.pnlic)|*.pnlic";
        public const string ProvisioningFileFilter = "فایل راه‌اندازی مالک (*.pnprov)|*.pnprov";
        public const string FileTooLarge = "این فایل برای مجوز یا راه‌اندازی بیش از حد بزرگ است.";
        public const string InsufficientIdentity = "شناسه سخت‌افزاری کافی برای فعال‌سازی روی این رایانه خوانده نشد. با پشتیبانی OAR NOVA تماس بگیرید.";
        public const string FileUnreadable = "فایل خوانده نشد. دسترسی به فایل را بررسی کنید.";

        // Provisioning and setup
        public const string ProvisioningTitle = "راه‌اندازی اولیه";
        public const string ProvisioningIntro = "OAR NOVA یک فایل راه‌اندازی و، جداگانه، یک کد یک‌بارمصرف برای مالک این نصب ارسال می‌کند. ابتدا فایل راه‌اندازی را وارد کنید.";
        public const string ImportProvisioning = "وارد کردن فایل راه‌اندازی";
        public const string SetupTitle = "تعیین رمز عبور مالک";
        public const string SetupIntro = "کد یک‌بارمصرفی را که جداگانه دریافت کرده‌اید وارد کنید و یک رمز عبور تازه برای خودتان انتخاب کنید.";
        public const string OwnerUsername = "نام کاربری مالک";
        public const string BootstrapCode = "کد یک‌بارمصرف";
        public const string NewPassword = "رمز عبور جدید";
        public const string RepeatPassword = "تکرار رمز عبور جدید";
        public const string CompleteSetup = "پایان راه‌اندازی";
        public const string PasswordHint = "دست‌کم ۱۵ نویسه. می‌توانید از جمله‌ای فارسی یا انگلیسی با فاصله استفاده کنید؛ ترکیب اجباری حروف و عدد لازم نیست. چسباندن متن مجاز است.";
        public const string PasswordsDiffer = "رمز عبور و تکرار آن یکسان نیستند.";

        // Recovery key
        public const string RecoveryKeyTitle = "کلید بازیابی مالک";
        public const string RecoveryKeyIntro = "این کلید تنها راه بازیابی دسترسی مالک در صورت فراموش کردن رمز عبور یا نصب دوباره ویندوز است. فقط همین یک بار نمایش داده می‌شود و در هیچ جای رایانه ذخیره نمی‌شود.";
        public const string RecoveryKeyWarning = "اگر رمز عبور و این کلید هر دو از دست بروند، اطلاعات این نصب قابل بازیابی نیست؛ OAR NOVA نیز هیچ کلید یا رمز جایگزینی ندارد.";
        public const string RecoveryKeyStore = "آن را روی کاغذ بنویسید یا چاپ کنید و در جای امن، جدا از این رایانه، نگه دارید.";
        public const string RecoveryKeyConfirmPrompt = "برای تأیید، بخش آخر کلید (پنج نویسه آخر) را وارد کنید:";
        public const string RecoveryKeyConfirm = "کلید را در جای امن نگه داشته‌ام";
        public const string RecoveryKeyConfirmWrong = "بخش واردشده با کلید یکسان نیست. دوباره بررسی کنید.";
        public const string RecoveryKeyPendingNote = "تا وقتی این کلید را تأیید نکنید، کلید بازیابی قبلی معتبر می‌ماند.";
        public const string RecoveryKeyLost = "کلید نمایش‌داده‌شده در دسترس نیست. برای امنیت، یک کلید بازیابی تازه بسازید.";
        public const string RecoveryKeyNew = "ساخت کلید بازیابی تازه";
        public const string CopyToClipboardWarning = "کلید را کپی نکنید؛ کلیپ‌بورد ویندوز برای نگهداری کلید امن نیست.";

        // Login and lock
        public const string LoginTitle = "ورود";
        public const string LockedTitle = "نشست قفل شد";
        public const string LockedBody = "برای ادامه دوباره وارد شوید.";
        public const string Username = "نام کاربری";
        public const string Password = "رمز عبور";
        public const string RememberUsername = "نام کاربری را به خاطر بسپار (رمز عبور هرگز ذخیره نمی‌شود)";
        public const string SignIn = "ورود";
        public const string ForgotOwnerPassword = "بازیابی دسترسی مالک";
        public const string LockReasonInactivity = "به دلیل ۱۵ دقیقه عدم فعالیت، نشست قفل شد.";
        public const string LockReasonWindows = "به دلیل قفل شدن ویندوز، نشست قفل شد.";
        public const string LockReasonSuspend = "به دلیل خواب یا خاموشی موقت رایانه، نشست قفل شد.";
        public const string LockReasonAccount = "وضعیت حساب شما تغییر کرد؛ لطفاً دوباره وارد شوید.";

        // Password change
        public const string ChangePasswordTitle = "تغییر رمز عبور";
        public const string ChangePasswordRequired = "پیش از ادامه باید رمز عبور موقت را به رمزی که فقط خودتان می‌دانید تغییر دهید.";
        public const string CurrentPassword = "رمز عبور فعلی";
        public const string ChangePassword = "تغییر رمز عبور";
        public const string PasswordChanged = "رمز عبور با موفقیت تغییر کرد.";

        // Recovery
        public const string RecoveryTitle = "بازیابی دسترسی مالک";
        public const string RecoveryIntro = "با نام کاربری مالک و کلید بازیابی، رمز عبور تازه تعیین کنید. پس از بازیابی، یک کلید بازیابی جدید ساخته می‌شود و کلید قبلی از کار می‌افتد.";
        public const string RecoveryDeviceIntro = "کلید امنیتی این رایانه در دسترس نیست (برای نمونه پس از نصب دوباره ویندوز). مالک می‌تواند با کلید بازیابی دسترسی را برگرداند؛ پس از آن، رمز عبور سایر کاربران باید توسط مالک از نو تعیین شود.";
        public const string RecoveryKey = "کلید بازیابی";
        public const string Recover = "بازیابی";

        // Workspace
        public const string WorkspaceTitle = "پیشخوان";
        public const string WorkspaceWelcome = "خوش آمدید";
        public const string WorkspaceEmpty = "بخش پرونده دانش‌آموزان در مرحله بعدی توسعه فعال می‌شود. در این نسخه، مدیریت حساب‌ها، مجوز و امنیت در دسترس است.";
        public const string NavHome = "پیشخوان";
        public const string NavAccounts = "حساب‌ها و دسترسی‌ها";
        public const string NavSecurity = "امنیت";
        public const string NavSettings = "تنظیمات";
        public const string NavLicense = "مجوز";
        public const string NavAudit = "رویدادهای امنیتی";
        public const string Lock = "قفل";
        public const string Logout = "خروج از حساب";
        public const string RoleOwner = "مالک";
        public const string RoleDelegate = "مدیر واگذارشده";

        // Accounts
        public const string AccountsTitle = "حساب‌ها و دسترسی‌ها";
        public const string AccountsIntro = "مدیران واگذارشده در ابتدا هیچ دسترسی ندارند؛ هر دسترسی را جداگانه به آن‌ها بدهید.";
        public const string NewDelegate = "مدیر واگذارشده جدید";
        public const string DisplayName = "نام نمایشی";
        public const string TemporaryPassword = "رمز عبور موقت";
        public const string TemporaryPasswordHint = "کاربر باید در نخستین ورود این رمز را تغییر دهد. آن را حضوری به او بدهید.";
        public const string CreateAccount = "ساخت حساب";
        public const string SavePermissions = "ذخیره دسترسی‌ها";
        public const string Disable = "غیرفعال کردن";
        public const string Enable = "فعال کردن";
        public const string Delete = "حذف حساب";
        public const string ResetPassword = "تعیین رمز موقت جدید";
        public const string StatusActive = "فعال";
        public const string StatusDisabled = "غیرفعال";
        public const string StatusNeedsReset = "نیازمند رمز موقت جدید";
        public const string StatusMustChange = "باید رمز را تغییر دهد";
        public const string Saved = "ذخیره شد.";
        public const string AccountCreated = "حساب ساخته شد.";
        public const string LastOwner = "آخرین مالک فعال را نمی‌توان غیرفعال، حذف یا به نقش دیگری منتقل کرد.";
        public const string NotAllowed = "شما اجازه انجام این کار را ندارید.";
        public const string UsernameRule = "نام کاربری: ۳ تا ۳۲ نویسه از حروف کوچک انگلیسی، رقم، نقطه، خط تیره یا زیرخط و آغاز با حرف.";
        public const string UsernameTaken = "این نام کاربری قبلاً استفاده شده است.";
        public const string SelectAccount = "یک حساب را از فهرست انتخاب کنید.";
        public const string DelegateCannotSeeAccounts = "مدیریت حساب‌ها فقط برای مالک در دسترس است.";
        public const string ConfirmDelete = "برای حذف، دوباره روی «حذف حساب» بزنید.";

        // Security page
        public const string SecurityTitle = "امنیت";
        public const string RotateRecoveryIntro = "اگر گمان می‌کنید کلید بازیابی دیده شده یا گم شده است، کلید تازه بسازید. کلید قبلی بی‌درنگ از کار می‌افتد.";
        public const string AuditTitle = "رویدادهای امنیتی";
        public const string AuditIntact = "زنجیره رویدادها سالم است.";
        public const string AuditBroken = "زنجیره رویدادها دست‌کاری شده یا ناقص است.";
        public const string AuditLimit = "این فهرست تغییر در رویدادهای ثبت‌شده را آشکار می‌کند، اما در برابر جایگزینی کامل پایگاه داده یا حذف کل آن مقاوم نیست.";

        // Settings
        public const string SettingsTitle = "تنظیمات";
        public const string Theme = "پوسته نمایش";
        public const string ThemeLight = "روشن";
        public const string ThemeDark = "تیره";
        public const string ThemeSaved = "پوسته نمایش تغییر کرد.";

        // Invalid installation
        public const string InvalidTitle = "نصب ناقص یا آسیب‌دیده";
        public const string InvalidBody = "پوشه اطلاعات پرونگار کامل نیست یا آسیب دیده است. برای حفظ اطلاعات، برنامه هیچ پایگاه داده تازه‌ای نمی‌سازد. لطفاً با پشتیبانی OAR NOVA تماس بگیرید.";

        public static string TimeLeft(TimeSpan t)
        {
            var s = (int)Math.Ceiling(t.TotalSeconds);
            return s >= 60 ? PersianText.ToPersianDigits(((s + 59) / 60).ToString(System.Globalization.CultureInfo.InvariantCulture)) + " دقیقه" : PersianText.ToPersianDigits(s.ToString(System.Globalization.CultureInfo.InvariantCulture)) + " ثانیه";
        }

        public static string For(AuthOutcome o)
        {
            switch (o.Result)
            {
                case AuthResult.Success: return null;
                case AuthResult.InvalidCredentials: return "اطلاعات ورود درست نیست.";
                case AuthResult.Throttled: return "به دلیل تلاش‌های ناموفق، لطفاً " + TimeLeft(o.RetryAfter) + " دیگر دوباره تلاش کنید.";
                case AuthResult.AccountDisabled: return "این حساب غیرفعال است. با مالک نصب تماس بگیرید.";
                case AuthResult.Busy: return "عملیات قبلی هنوز در حال انجام است. چند لحظه صبر کنید.";
                case AuthResult.LicenseInvalid: return "مجوز معتبری روی این رایانه نصب نیست.";
                case AuthResult.NotInitialized: return "راه‌اندازی اولیه هنوز انجام نشده است.";
                case AuthResult.DeviceUnavailable: return "کلید امنیتی این رایانه در دسترس نیست. از بازیابی دسترسی مالک استفاده کنید.";
                case AuthResult.PasswordPolicy: return For(o.PasswordProblem);
                case AuthResult.InvalidCode: return "کد واردشده نادرست تایپ شده است. نویسه‌ها را با دقت دوباره بررسی کنید.";
                case AuthResult.InvalidProvisioning: return "فایل راه‌اندازی معتبر نیست یا آسیب دیده است.";
                case AuthResult.AlreadyInitialized: return "این نصب قبلاً راه‌اندازی شده است؛ فایل راه‌اندازی دوباره پذیرفته نمی‌شود.";
                case AuthResult.StaleArtifact: return "این فایل راه‌اندازی برای درخواست یا مجوز دیگری صادر شده است. آخرین فایل درخواست همین رایانه را به OAR NOVA بفرستید.";
                case AuthResult.WrongState: return "این کار در وضعیت فعلی امکان‌پذیر نیست.";
                case AuthResult.OwnerInvariantViolation: return "اطلاعات حساب مالک در این نصب ناسازگار است. برای حفظ اطلاعات، ورود متوقف شد. با پشتیبانی OAR NOVA تماس بگیرید.";
                case AuthResult.MaintenanceInProgress: return "مالک نصب در حال انجام یک عملیات امنیتی است یا باید آن را کامل کند. تا پایان آن، ورود حساب‌های دیگر ممکن نیست.";
                case AuthResult.GenerationInvalid: return GenerationInvalidText;
                case AuthResult.GenerationAmbiguous: return GenerationAmbiguousText;
                case AuthResult.InterruptedOperationRolledBack: return OperationRolledBack;
                default: return "عملیات انجام نشد. اگر تکرار شد، با پشتیبانی تماس بگیرید.";
            }
        }

        public static string For(PasswordProblem p)
        {
            switch (p)
            {
                case PasswordProblem.TooShort: return "رمز عبور باید دست‌کم ۱۵ نویسه باشد.";
                case PasswordProblem.TooLong: return "رمز عبور حداکثر می‌تواند ۱۲۸ نویسه باشد.";
                case PasswordProblem.InvalidCharacters: return "رمز عبور نویسه نامعتبر (مانند Tab یا سطر جدید) دارد.";
                case PasswordProblem.Common: return "این رمز عبور بسیار رایج است. عبارت دیگری انتخاب کنید.";
                case PasswordProblem.ContainsUsername: return "رمز عبور نباید بر پایه نام کاربری باشد.";
                case PasswordProblem.Repetitive: return "رمز عبور بیش از حد تکراری یا پشت‌سرهم است.";
                default: return null;
            }
        }

        public static string For(LicenseCheck c)
        {
            if (c == null) return LicenseNone;
            switch (c.Status)
            {
                case LicenseStatus.Valid: return LicenseValid;
                case LicenseStatus.Malformed: return "فایل مجوز خوانا یا کامل نیست.";
                case LicenseStatus.UnsupportedFormat: return "قالب این فایل مجوز با این نسخه از پرونگار سازگار نیست.";
                case LicenseStatus.WrongProduct: return "این فایل مجوز برای محصول دیگری است.";
                case LicenseStatus.UnknownKey: return "امضای این مجوز از سوی ناشر شناخته‌شده‌ای نیست.";
                case LicenseStatus.InvalidSignature: return "امضای فایل مجوز معتبر نیست؛ فایل تغییر کرده یا آسیب دیده است.";
                case LicenseStatus.WrongEdition: return "این مجوز برای این نسخه یا معماری از پرونگار صادر نشده است.";
                case LicenseStatus.DeviceMismatch: return "این مجوز برای رایانه دیگری است یا سخت‌افزار این رایانه تغییر زیادی کرده است. برای صدور دوباره با OAR NOVA تماس بگیرید.";
                case LicenseStatus.InsufficientDeviceIdentity: return InsufficientIdentity;
                case LicenseStatus.Superseded: return "نسخه تازه‌تری از همین مجوز روی این رایانه نصب است؛ مجوز قدیمی‌تر جایگزین آن نمی‌شود.";
                case LicenseStatus.ForeignEntitlement: return "این مجوز متعلق به این نصب پرونگار نیست. این نصب فقط با مجوز اصلی خود یا نسخه تازه‌تر همان مجوز کار می‌کند. برای جابه‌جایی مجوز با OAR NOVA تماس بگیرید.";
                case LicenseStatus.Conflict: return "محتوای این مجوز با نسخه‌ای از همین مجوز که قبلاً پذیرفته شده یکسان نیست. برای حفظ امنیت پذیرفته نشد. نسخه تازه‌تر مجوز را از OAR NOVA دریافت کنید.";
                default: return "مجوز معتبر نیست.";
            }
        }

        public static string RoleName(AccountRole r) => r == AccountRole.Owner ? RoleOwner : RoleDelegate;

        public static string PermissionName(string id)
        {
            switch (id)
            {
                case Permissions.StudentView: return "مشاهده پرونده دانش‌آموزان";
                case Permissions.StudentCreate: return "ثبت دانش‌آموز جدید";
                case Permissions.StudentEdit: return "ویرایش اطلاعات دانش‌آموز";
                case Permissions.StudentDeleteRestore: return "حذف و بازگردانی دانش‌آموز";
                case Permissions.EducationalRecords: return "سوابق آموزشی (شناسه قدیمی، بدون اثر)";
                case Permissions.PastoralRecords: return "سوابق پرورشی (شناسه قدیمی، بدون اثر)";
                case Permissions.AssessmentView: return "مشاهده کارنامه و ارزشیابی آموزشی";
                case Permissions.AssessmentEdit: return "ویرایش کارنامه و ارزشیابی آموزشی (همراه با مشاهده)";
                case Permissions.SeasonView: return "مشاهده وضعیت تحصیلی فصلی";
                case Permissions.SeasonEdit: return "ویرایش وضعیت تحصیلی فصلی (همراه با مشاهده)";
                case Permissions.VisitView: return "مشاهده دیدار و بازدید";
                case Permissions.VisitEdit: return "ویرایش دیدار و بازدید (همراه با مشاهده)";
                case Permissions.TalentView: return "مشاهده استعدادها و فعالیت‌ها";
                case Permissions.TalentEdit: return "ویرایش استعدادها و فعالیت‌ها (همراه با مشاهده)";
                case Permissions.Documents: return "مدیریت مدارک";
                case Permissions.Print: return "چاپ";
                case Permissions.ExportPdf: return "خروجی PDF";
                case Permissions.YearPromote: return "انتقال به سال تحصیلی بعد";
                case Permissions.YearManage: return "مدیریت سال تحصیلی";
                case Permissions.BackupCreate: return "تهیه نسخه پشتیبان";
                case Permissions.StudentIdentifierView: return "مشاهده کامل کد ملی";
                case Permissions.StudentSensitiveView: return "مشاهده جامعه هدف و اولویت ایثارگری";
                case Permissions.StudentSensitiveEdit: return "ویرایش جامعه هدف و اولویت ایثارگری";
                default: return id;
            }
        }

        public static string AuditKindName(string kind)
        {
            switch (kind)
            {
                case AuditKinds.Setup: return "راه‌اندازی نصب";
                case AuditKinds.LoginSuccess: return "ورود موفق";
                case AuditKinds.LoginFailure: return "ورود ناموفق";
                case AuditKinds.LoginThrottled: return "تأخیر پس از تلاش‌های ناموفق";
                case AuditKinds.Logout: return "خروج";
                case AuditKinds.SchoolYear: return "سال تحصیلی";
                case AuditKinds.SchoolCatalog: return "فهرست‌های مدرسه";
                case AuditKinds.StudentCreate: return "ثبت دانش‌آموز";
                case AuditKinds.StudentUpdate: return "ویرایش دانش‌آموز";
                case AuditKinds.StudentDelete: return "انتقال دانش‌آموز به سطل بازیافت";
                case AuditKinds.StudentRestore: return "بازگردانی دانش‌آموز";
                case AuditKinds.EnrollmentChange: return "تغییر ثبت‌نام سالانه";
                case AuditKinds.PromotionCommit: return "انتقال به سال بعد";
                case AuditKinds.YearCorrection: return "اصلاح سال بسته";
                case AuditKinds.RecordChange: return "ذخیره پرونده سالانه";
                case AuditKinds.TalentCatalog: return "فهرست استعدادها";
                case AuditKinds.SessionLock: return "قفل نشست";
                case AuditKinds.PasswordChange: return "تغییر رمز عبور";
                case AuditKinds.PasswordReset: return "تعیین رمز موقت";
                case AuditKinds.AccountCreate: return "ساخت حساب";
                case AuditKinds.AccountDisable: return "غیرفعال‌سازی حساب";
                case AuditKinds.AccountEnable: return "فعال‌سازی حساب";
                case AuditKinds.AccountDelete: return "حذف حساب";
                case AuditKinds.PermissionChange: return "تغییر دسترسی";
                case AuditKinds.Recovery: return "بازیابی دسترسی مالک";
                case AuditKinds.RecoveryFailure: return "بازیابی ناموفق";
                case AuditKinds.RecoveryKeyRotate: return "تعویض کلید بازیابی";
                case AuditKinds.RecoveryKeyConfirmed: return "تأیید نگهداری کلید بازیابی";
                case AuditKinds.DeviceRebind: return "اتصال دوباره به این رایانه";
                case AuditKinds.LicenseImport: return "ورود مجوز";
                case AuditKinds.SecurityFailure: return "هشدار امنیتی";
                case AuditKinds.BootstrapFailure: return "کد راه‌اندازی نادرست";
                case AuditKinds.RotationBegin: return "شروع تعویض کلید اصلی";
                case AuditKinds.RotationComplete: return "ثبت نهایی تعویض کلید اصلی";
                case AuditKinds.RotationFailed: return "لغو یا بازگردانی تعویض کلید اصلی";
                case AuditKinds.RotationRecovered: return "تکمیل تعویض کلید پس از وقفه";
                case AuditKinds.GenerationTransition: return "مهر و موم سوابق نسل قبلی";
                case AuditKinds.OwnershipTransfer: return "انتقال مالکیت";
                case AuditKinds.LicenseFloor: return "ثبت نسخه مجوز";
                case AuditKinds.BackupCreate: return "پیشنهاد نسخه پشتیبان تازه";
                case AuditKinds.GenerationRetired: return "حذف فایل‌های نسل قبلی کلید";
                default: return kind;
            }
        }
    }
}
