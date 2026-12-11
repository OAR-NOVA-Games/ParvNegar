using System;
using System.Collections.Generic;
using ParvNegar.Domain;

namespace ParvNegar.Application.School
{
    /// <summary>Stable error codes of the school services; the UI maps each one to a Persian message.</summary>
    public static class SchoolErrors
    {
        public const string NotFound = "not_found";
        public const string NotConfigured = "school.not_configured";
        public const string YearExists = "year.exists";
        public const string YearClosed = "year.closed";
        public const string InvalidTransition = "year.invalid_transition";
        public const string SingleActiveYear = "year.single_active";
        public const string ClassCodeExists = "class.code_exists";
        public const string ClassInput = "class.input";
        public const string ClassWrongYear = "class.wrong_year";
        public const string ClassGradeMismatch = "class.grade_mismatch";
        public const string ClassInUse = "class.in_use";
        public const string NameRequired = "name.required";
        public const string FirstNameRequired = "student.first_name";
        public const string FamilyNameRequired = "student.family_name";
        public const string FatherName = "student.father_name";
        public const string NationalIdFormat = "national_id.format";
        public const string NationalIdChecksum = "national_id.checksum";
        public const string NationalIdDuplicate = "national_id.duplicate";
        public const string NationalIdDuplicateDeleted = "national_id.duplicate_deleted";
        public const string StudentDeleted = "student.deleted";
        public const string HasCurrentEnrollment = "student.has_current_enrollment";
        public const string EnrollmentExists = "enrollment.exists";
        public const string EnrollmentRemoved = "enrollment.removed";
        public const string GuardianInput = "guardian.input";
        public const string GuardianMobile = "guardian.mobile";
        public const string NotesTooLong = "enrollment.notes";
        public const string PriorityInvalid = "priority.invalid";
        public const string PriorityReferenced = "priority.referenced";
        public const string NotAllowed = "not_allowed";
        public const string PeriodNotEmpty = "period.not_empty";
        public const string PromotionConflicts = "promotion.conflicts";
        public const string PromotionEmpty = "promotion.empty";
        public const string PromotionOperationMismatch = "promotion.operation_mismatch";
        public const string PromotionSource = "promotion.source";
        public const string InvalidInput = "input.invalid";
        public const string RecordStale = "record.stale";
        public const string RecordLocked = "record.locked";
        public const string RecordYearNotActive = "record.year_not_active";
        public const string RecordReference = "record.reference";
        public const string RecordTextTooLong = "record.text_too_long";
        public const string RecordInput = "record.input";
        public const string CatalogReferenced = "catalog.referenced";
        public const string CatalogNotEmpty = "catalog.not_empty";
        public const string Storage = "storage";
    }

    public sealed class SchoolResult
    {
        public bool Ok { get; private set; }
        public string Error { get; private set; }
        /// <summary>The created or affected record; for a duplicate national ID, the existing record when the caller may see it.</summary>
        public Guid Id { get; private set; }
        /// <summary>For a saved Phase 4 record section: its new concurrency version.</summary>
        public int Version { get; private set; }
        public static SchoolResult Success(Guid id) => new SchoolResult { Ok = true, Id = id };
        public static SchoolResult Saved(Guid id, int version) => new SchoolResult { Ok = true, Id = id, Version = version };
        public static SchoolResult Fail(string error, Guid id = default(Guid)) => new SchoolResult { Ok = false, Error = error, Id = id };
    }

    internal sealed class SchoolException : Exception
    {
        public SchoolException(string code, Guid id = default(Guid)) : base(code) { Code = code; Id = id; }
        public string Code { get; }
        public Guid Id { get; }
    }

    public enum TargetGroupState { No = 0, Yes = 1, Unspecified = 2 }
    public enum GuardianRelation { Father = 1, Mother = 2, Other = 3 }

    public sealed class YearInfo
    {
        public Guid Id { get; set; }
        public int StartSolarYear { get; set; }
        public AcademicYearState State { get; set; }
        public string Label { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public bool CorrectionOpen { get; set; }
    }

    public sealed class TeacherInfo
    {
        public Guid Id { get; set; }
        public string Name { get; set; }
        public bool Retired { get; set; }
    }

    public sealed class ClassInfo
    {
        public Guid Id { get; set; }
        public Guid YearId { get; set; }
        public int Grade { get; set; }
        public string Code { get; set; }
        public string Name { get; set; }
        public Guid? TeacherId { get; set; }
        public string TeacherName { get; set; }
        public int ActiveEnrollments { get; set; }
    }

    public sealed class PriorityInfo
    {
        public Guid Id { get; set; }
        public string Label { get; set; }
        public int Order { get; set; }
        public bool Retired { get; set; }
        public bool Referenced { get; set; }
    }

    public sealed class SubjectOfferingInfo
    {
        public Guid Id { get; set; }
        public Guid SubjectId { get; set; }
        public Guid YearId { get; set; }
        public int Grade { get; set; }
        public string Name { get; set; }
        public int Order { get; set; }
        public bool Applicable { get; set; }
        public int Version { get; set; }
        public bool Retired { get; set; }
    }

    public sealed class PeriodInfo
    {
        public Guid Id { get; set; }
        public Guid YearId { get; set; }
        public string Name { get; set; }
        public int Order { get; set; }
        public DateTime Start { get; set; }
        public DateTime End { get; set; }
        public int Version { get; set; }
        public bool Retired { get; set; }
        public Guid? ReplacesId { get; set; }
    }

    /// <summary>Identity input. NationalId null or empty with <see cref="NationalIdUnknown"/> = true records the explicit unknown state.</summary>
    public sealed class StudentInput
    {
        public string FirstName { get; set; }
        public string FamilyName { get; set; }
        public string FatherName { get; set; }
        public string NationalId { get; set; }
        public bool NationalIdUnknown { get; set; }
        /// <summary>The authorized user explicitly accepts an ID whose check digit is invalid (never automatic).</summary>
        public bool AcknowledgeInvalidCheckDigit { get; set; }
        /// <summary>
        /// Update only: keep the stored national ID (or unknown state) unchanged. Lets an editor without
        /// student.identifier.view change names without seeing or resending the full ID.
        /// </summary>
        public bool KeepNationalId { get; set; }
    }

    public sealed class GuardianInput
    {
        public GuardianRelation Relation { get; set; }
        /// <summary>Mother or other guardian only; the father's name is <see cref="StudentInput.FatherName"/> (stored once).</summary>
        public string Name { get; set; }
        public string Education { get; set; }
        public string Occupation { get; set; }
        public string Mobile { get; set; }
    }

    /// <summary>Annual facts. Sensitive values are applied only when <see cref="SetSensitive"/> is true (needs student.sensitive.edit).</summary>
    public sealed class EnrollmentInput
    {
        public Guid YearId { get; set; }
        public Guid ClassId { get; set; }
        public bool SetSensitive { get; set; }
        public TargetGroupState TargetGroup { get; set; } = TargetGroupState.Unspecified;
        public Guid? PriorityId { get; set; }
        public GuardianRelation? FollowUpGuardian { get; set; }
        public string Notes { get; set; }
        public IList<GuardianInput> Guardians { get; set; } = new List<GuardianInput>();
        /// <summary>Marks values copied by a promotion as confirmed for this year.</summary>
        public bool ConfirmDefaults { get; set; }
    }

    public sealed class StudentQuery
    {
        public string Text { get; set; }
        public Guid? YearId { get; set; }
        public int? Grade { get; set; }
        public Guid? ClassId { get; set; }
        /// <summary>Include target group and priority columns (only honored with student.sensitive.view).</summary>
        public bool IncludeSensitive { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; } = 50;
    }

    public sealed class StudentListItem
    {
        public Guid StudentId { get; set; }
        public Guid? EnrollmentId { get; set; }
        public string DisplayName { get; set; }
        public string NationalIdDisplay { get; set; }
        public int? Grade { get; set; }
        public string ClassName { get; set; }
        public TargetGroupState? TargetGroup { get; set; }
        public string Priority { get; set; }
        public bool DefaultsPending { get; set; }
        public DateTime? DeletedUtc { get; set; }
    }

    public sealed class StudentPage
    {
        public IReadOnlyList<StudentListItem> Items { get; set; }
        public int Total { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
    }

    public sealed class GuardianInfo
    {
        public GuardianRelation Relation { get; set; }
        public string Name { get; set; }
        public string Education { get; set; }
        public string Occupation { get; set; }
        public string Mobile { get; set; }
    }

    public sealed class EnrollmentInfo
    {
        public Guid Id { get; set; }
        public Guid YearId { get; set; }
        public string YearLabel { get; set; }
        public AcademicYearState YearState { get; set; }
        public int Grade { get; set; }
        public Guid ClassId { get; set; }
        public string ClassName { get; set; }
        public string TeacherName { get; set; }
        public string SnapshotStudentName { get; set; }
        public string SnapshotSchoolTitle { get; set; }
        public EnrollmentStatus Status { get; set; }
        public bool Removed { get; set; }
        public bool DefaultsPending { get; set; }
        public TargetGroupState? TargetGroup { get; set; }
        public Guid? PriorityId { get; set; }
        public string Priority { get; set; }
        public GuardianRelation? FollowUpGuardian { get; set; }
        public string Notes { get; set; }
        public IReadOnlyList<GuardianInfo> Guardians { get; set; }
    }

    public sealed class StudentDetail
    {
        public Guid Id { get; set; }
        public string FirstName { get; set; }
        public string FamilyName { get; set; }
        public string FullName { get; set; }
        public string FatherName { get; set; }
        public bool NationalIdUnknown { get; set; }
        public string NationalIdDisplay { get; set; }
        public bool NationalIdFullyVisible { get; set; }
        public bool CheckDigitInvalid { get; set; }
        public bool CheckDigitAcknowledged { get; set; }
        public bool SensitiveVisible { get; set; }
        public DateTime? DeletedUtc { get; set; }
        public IReadOnlyList<EnrollmentInfo> Enrollments { get; set; }
    }

    public sealed class PromotionRequestInput
    {
        public Guid SourceEnrollmentId { get; set; }
        public PromotionDecision Decision { get; set; }
        public Guid? TargetClassId { get; set; }
    }

    public sealed class PromotionPreviewItem
    {
        public Guid StudentId { get; set; }
        public Guid SourceEnrollmentId { get; set; }
        public string StudentName { get; set; }
        public int SourceGrade { get; set; }
        public PromotionDecision Decision { get; set; }
        public PromotionItemOutcome Outcome { get; set; }
        public string ConflictCode { get; set; }
        public int? TargetGrade { get; set; }
        public string TargetClassName { get; set; }
    }

    public sealed class PromotionPreview
    {
        public IReadOnlyList<PromotionPreviewItem> Items { get; set; }
        public bool HasConflicts { get; set; }
        public string Error { get; set; }
    }

    public sealed class PromotionCommitResult
    {
        public bool Ok { get; set; }
        public string Error { get; set; }
        public bool AlreadyCommitted { get; set; }
        public int Created { get; set; }
        public int AlreadyApplied { get; set; }
        public int WithoutTarget { get; set; }
        public PromotionPreview Preview { get; set; }
    }

    // ---------------------------------------------------------------------- Phase 4: annual student records

    /// <summary>Where a record belongs and whether it can be written now (active year, current enrollment, student not deleted).</summary>
    public sealed class RecordContext
    {
        public Guid EnrollmentId { get; set; }
        public Guid StudentId { get; set; }
        public Guid YearId { get; set; }
        public int Grade { get; set; }
        public AcademicYearState YearState { get; set; }
        public bool EnrollmentRemoved { get; set; }
        public bool StudentDeleted { get; set; }
        public bool Writable => YearState == AcademicYearState.Active && !EnrollmentRemoved && !StudentDeleted;
        /// <summary>Why the record is read-only (an error code), or null when it is writable.</summary>
        public string LockReason { get; set; }
    }

    public sealed class AssessmentCell
    {
        public Guid OfferingId { get; set; }
        public Guid PeriodId { get; set; }
        public AssessmentLevel Level { get; set; }
    }

    public sealed class AssessmentSheet
    {
        public RecordContext Context { get; set; }
        /// <summary>0 while the sheet has never been saved.</summary>
        public int Version { get; set; }
        /// <summary>Current offerings of the enrollment's year and grade, then retired versions that still hold history.</summary>
        public List<SubjectOfferingInfo> Subjects { get; set; } = new List<SubjectOfferingInfo>();
        /// <summary>Current periods of the year, then retired versions that still hold history.</summary>
        public List<PeriodInfo> Periods { get; set; } = new List<PeriodInfo>();
        public List<AssessmentCell> Cells { get; set; } = new List<AssessmentCell>();
        public Dictionary<Guid, string> Remarks { get; set; } = new Dictionary<Guid, string>();
        public string Behavior { get; set; }
        public string Analysis { get; set; }
    }

    /// <summary>
    /// The full editable state of the sheet for current offerings and periods. Cells and remarks not listed become unrecorded.
    /// History that references retired versions is never changed by a save.
    /// </summary>
    public sealed class AssessmentSheetInput
    {
        public int ExpectedVersion { get; set; }
        public List<AssessmentCell> Cells { get; set; } = new List<AssessmentCell>();
        public Dictionary<Guid, string> Remarks { get; set; } = new Dictionary<Guid, string>();
        public string Behavior { get; set; }
        public string Analysis { get; set; }
    }

    public sealed class SeasonEntry
    {
        public Season Season { get; set; }
        public bool NotApplicable { get; set; }
        public string Text { get; set; }
    }

    public sealed class SeasonRecord
    {
        public RecordContext Context { get; set; }
        public int Version { get; set; }
        /// <summary>Only seasons that were entered or marked not applicable; a missing season is unset.</summary>
        public List<SeasonEntry> Entries { get; set; } = new List<SeasonEntry>();
    }

    public sealed class SeasonInput
    {
        public int ExpectedVersion { get; set; }
        public List<SeasonEntry> Entries { get; set; } = new List<SeasonEntry>();
    }

    public sealed class VisitRecord
    {
        public RecordContext Context { get; set; }
        public int Version { get; set; }
        /// <summary>«ثبت موارد پیگیری در طرح دیدار».</summary>
        public string FollowUp { get; set; }
        /// <summary>«ثبت دیدار و بازدید».</summary>
        public string Visit { get; set; }
    }

    public sealed class VisitInput
    {
        public int ExpectedVersion { get; set; }
        public string FollowUp { get; set; }
        public string Visit { get; set; }
    }

    public sealed class TalentOptionInfo
    {
        public Guid Id { get; set; }
        public Guid CategoryId { get; set; }
        public string Label { get; set; }
        public int Order { get; set; }
        public bool Retired { get; set; }
        public bool Referenced { get; set; }
    }

    public sealed class TalentCategoryInfo
    {
        public Guid Id { get; set; }
        public string Label { get; set; }
        public int Order { get; set; }
        public bool Retired { get; set; }
        public List<TalentOptionInfo> Options { get; set; } = new List<TalentOptionInfo>();
    }

    public sealed class TalentRecord
    {
        public RecordContext Context { get; set; }
        public int Version { get; set; }
        /// <summary>False: the form is not started. True: completed, possibly with no selection.</summary>
        public bool Completed { get; set; }
        public HashSet<Guid> Selected { get; set; } = new HashSet<Guid>();
        /// <summary>Current catalog values plus retired values that this record still holds.</summary>
        public List<TalentCategoryInfo> Catalog { get; set; } = new List<TalentCategoryInfo>();
    }

    public sealed class TalentInput
    {
        public int ExpectedVersion { get; set; }
        public bool Completed { get; set; }
        public List<Guid> Selected { get; set; } = new List<Guid>();
    }
}
