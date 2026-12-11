using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Data.Sqlite;
using ParvNegar.Application.Security;
using ParvNegar.Domain;

namespace ParvNegar.Application.School
{
    /// <summary>
    /// School structure and catalogs (Phase 3B): academic years, classes, teachers, subject offerings, «اولویت ایثارگری» values
    /// and assessment periods. Every operation runs through <see cref="SessionManager.Run{T}"/>: authorization is checked
    /// in the service against the database, never only in the UI. Closed years are also read-only at the persistence
    /// boundary (schema 4 triggers). Audit details carry entity ids and action keywords only.
    /// </summary>
    public sealed partial class SchoolService
    {
        private readonly SessionManager _sm;
        private readonly ISchoolProfileSource _profile;
        private readonly IClock _clock;

        public const int MaxPageSize = 100;

        public SchoolService(SessionManager sm, ISchoolProfileSource profile, IClock clock)
        {
            _sm = sm ?? throw new ArgumentNullException(nameof(sm));
            _profile = profile ?? throw new ArgumentNullException(nameof(profile));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        }

        private static readonly string[] StructureReaders =
        {
            Permissions.StudentView, Permissions.StudentCreate, Permissions.StudentEdit, Permissions.YearManage, Permissions.YearPromote,
            Permissions.AssessmentPeriods,
        };

        // ------------------------------------------------------------------ academic years

        public IReadOnlyList<YearInfo> ListYears(SessionToken token) => _sm.RunAny(token, StructureReaders, (c, tx, actor) =>
        {
            var open = new HashSet<string>(Strings(c, tx, "SELECT academic_year_id FROM year_correction WHERE ended_utc IS NULL;"));
            return Query(c, tx, "SELECT id, start_solar_year, state FROM academic_year ORDER BY start_solar_year DESC;", r => new YearInfo
            {
                Id = G(r.GetString(0)), StartSolarYear = r.GetInt32(1), State = (AcademicYearState)r.GetInt32(2),
                Label = AcademicCalendar.Label(r.GetInt32(1)), StartDate = AcademicCalendar.StartDate(r.GetInt32(1)), EndDate = AcademicCalendar.EndDate(r.GetInt32(1)),
                CorrectionOpen = open.Contains(r.GetString(0)),
            });
        });

        /// <summary>Creates a draft year (Mehr–Khordad of <paramref name="startSolarYear"/>).</summary>
        public SchoolResult CreateYear(SessionToken token, int startSolarYear) => Do(token, Permissions.YearManage, (c, tx, actor) =>
        {
            if (startSolarYear < AcademicCalendar.MinStartYear || startSolarYear > AcademicCalendar.MaxStartYear) throw new SchoolException(SchoolErrors.InvalidTransition);
            var school = SchoolId(c, tx);
            var id = Guid.NewGuid();
            Exec(c, tx, "INSERT INTO academic_year(id, school_id, start_solar_year, state, start_date, end_date) VALUES ($i,$s,$y,0,$a,$b);",
                ("$i", S(id)), ("$s", S(school)), ("$y", startSolarYear),
                ("$a", AssessmentPeriodRules.IsoDate(AcademicCalendar.StartDate(startSolarYear))), ("$b", AssessmentPeriodRules.IsoDate(AcademicCalendar.EndDate(startSolarYear))));
            _sm.AuditInRun(tx, AuditKinds.SchoolYear, actor, S(id), "success", "created");
            return id;
        });

        /// <summary>Draft to active. At most one active year per school (unique index): a second activation is refused.</summary>
        public SchoolResult ActivateYear(SessionToken token, Guid yearId) => Do(token, Permissions.YearManage, (c, tx, actor) =>
        {
            var y = Year(c, tx, yearId);
            y.Activate();
            Exec(c, tx, "UPDATE academic_year SET state=1 WHERE id=$i AND state=0;", ("$i", S(yearId)));
            _sm.AuditInRun(tx, AuditKinds.SchoolYear, actor, S(yearId), "success", "activated");
            return yearId;
        });

        /// <summary>Active to closed. A closed year is read-only; there is no reopen (only the Owner's scoped correction).</summary>
        public SchoolResult CloseYear(SessionToken token, Guid yearId) => Do(token, Permissions.YearManage, (c, tx, actor) =>
        {
            var y = Year(c, tx, yearId);
            y.Close();
            Exec(c, tx, "UPDATE academic_year SET state=2 WHERE id=$i AND state=1;", ("$i", S(yearId)));
            _sm.AuditInRun(tx, AuditKinds.SchoolYear, actor, S(yearId), "success", "closed");
            return yearId;
        });

        // ------------------------------------------------------------------ teachers

        public IReadOnlyList<TeacherInfo> ListTeachers(SessionToken token, bool includeRetired = false) => _sm.RunAny(token, StructureReaders, (c, tx, actor) =>
            Query(c, tx, "SELECT id, name, retired FROM teacher WHERE ($all = 1 OR retired = 0) ORDER BY name, id;",
                r => new TeacherInfo { Id = G(r.GetString(0)), Name = r.GetString(1), Retired = r.GetInt64(2) == 1 }, ("$all", includeRetired ? 1 : 0)));

        public SchoolResult AddTeacher(SessionToken token, string name) => Do(token, Permissions.YearManage, (c, tx, actor) =>
        {
            var n = Name(name, 150, SchoolErrors.NameRequired);
            var id = Guid.NewGuid();
            var now = Now();
            Exec(c, tx, "INSERT INTO teacher(id, school_id, name, retired, created_utc, updated_utc) VALUES ($i,$s,$n,0,$t,$t);",
                ("$i", S(id)), ("$s", S(SchoolId(c, tx))), ("$n", n), ("$t", now));
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(id), "success", "teacher-added");
            return id;
        });

        /// <summary>Renames the teacher record. Class assignments keep their year snapshot until the class is updated.</summary>
        public SchoolResult RenameTeacher(SessionToken token, Guid teacherId, string name) => Do(token, Permissions.YearManage, (c, tx, actor) =>
        {
            var n = Name(name, 150, SchoolErrors.NameRequired);
            Require(Exec(c, tx, "UPDATE teacher SET name=$n, updated_utc=$t WHERE id=$i;", ("$n", n), ("$t", Now()), ("$i", S(teacherId))) == 1);
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(teacherId), "success", "teacher-renamed");
            return teacherId;
        });

        public SchoolResult RetireTeacher(SessionToken token, Guid teacherId) => Do(token, Permissions.YearManage, (c, tx, actor) =>
        {
            Require(Exec(c, tx, "UPDATE teacher SET retired=1, updated_utc=$t WHERE id=$i;", ("$t", Now()), ("$i", S(teacherId))) == 1);
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(teacherId), "success", "teacher-retired");
            return teacherId;
        });

        // ------------------------------------------------------------------ classes

        public IReadOnlyList<ClassInfo> ListClasses(SessionToken token, Guid yearId, int? grade = null) => _sm.RunAny(token, StructureReaders, (c, tx, actor) =>
            Query(c, tx, "SELECT k.id, k.academic_year_id, k.grade, k.code, k.name, k.teacher_id, k.teacher_name, " +
                         "(SELECT count(*) FROM enrollment e WHERE e.classroom_id = k.id AND e.removed_utc IS NULL) " +
                         "FROM classroom k WHERE k.academic_year_id=$y AND ($g IS NULL OR k.grade=$g) ORDER BY k.grade, k.code;",
                r => new ClassInfo
                {
                    Id = G(r.GetString(0)), YearId = G(r.GetString(1)), Grade = r.GetInt32(2), Code = r.GetString(3), Name = r.GetString(4),
                    TeacherId = r.IsDBNull(5) ? (Guid?)null : G(r.GetString(5)), TeacherName = r.IsDBNull(6) ? null : r.GetString(6), ActiveEnrollments = r.GetInt32(7),
                }, ("$y", S(yearId)), ("$g", (object)grade ?? DBNull.Value)));

        public SchoolResult CreateClass(SessionToken token, Guid yearId, int grade, string code, string name, Guid? teacherId) => Do(token, Permissions.YearManage, (c, tx, actor) =>
        {
            var y = Year(c, tx, yearId);
            if (!y.IsWritable) throw new SchoolException(SchoolErrors.YearClosed);
            var g = new GradeLevel(grade);
            var k = new Classroom(Guid.NewGuid(), yearId, g, Code(code), Name(name, 100, SchoolErrors.ClassInput), TeacherName(c, tx, teacherId));
            Exec(c, tx, "INSERT INTO classroom(id, academic_year_id, grade, code, name, teacher_name, teacher_id) VALUES ($i,$y,$g,$c,$n,$t,$tid);",
                ("$i", S(k.Id)), ("$y", S(yearId)), ("$g", g.Value), ("$c", k.Code), ("$n", k.Name), ("$t", (object)k.TeacherName ?? DBNull.Value),
                ("$tid", teacherId.HasValue ? (object)S(teacherId.Value) : DBNull.Value));
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(k.Id), "success", "class-created");
            return k.Id;
        });

        /// <summary>Code, name and teacher of a class; the grade never changes. Current enrollments get the new class and teacher snapshot.</summary>
        public SchoolResult UpdateClass(SessionToken token, Guid classId, string code, string name, Guid? teacherId) => Do(token, Permissions.YearManage, (c, tx, actor) =>
        {
            var yearId = G(One(c, tx, "SELECT academic_year_id FROM classroom WHERE id=$i;", ("$i", S(classId))) ?? throw new SchoolException(SchoolErrors.NotFound));
            if (!Year(c, tx, yearId).IsWritable) throw new SchoolException(SchoolErrors.YearClosed);
            var cd = Code(code); var n = Name(name, 100, SchoolErrors.ClassInput); var tn = TeacherName(c, tx, teacherId);
            Exec(c, tx, "UPDATE classroom SET code=$c, name=$n, teacher_name=$t, teacher_id=$tid WHERE id=$i;",
                ("$c", cd), ("$n", n), ("$t", (object)tn ?? DBNull.Value), ("$tid", teacherId.HasValue ? (object)S(teacherId.Value) : DBNull.Value), ("$i", S(classId)));
            Exec(c, tx, "UPDATE enrollment SET snapshot_classroom=$n, snapshot_teacher=$t WHERE classroom_id=$i AND removed_utc IS NULL;",
                ("$n", n), ("$t", (object)tn ?? DBNull.Value), ("$i", S(classId)));
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(classId), "success", "class-updated");
            return classId;
        });

        // ------------------------------------------------------------------ subject offerings (per year and grade)

        public IReadOnlyList<SubjectOfferingInfo> ListSubjects(SessionToken token, Guid yearId, int? grade = null, bool includeRetired = false) => _sm.RunAny(token, StructureReaders, (c, tx, actor) =>
            Query(c, tx, "SELECT id, subject_id, academic_year_id, grade, display_name, display_order, applicable, version, retired FROM subject_offering " +
                         "WHERE academic_year_id=$y AND ($g IS NULL OR grade=$g) AND ($all = 1 OR retired = 0) ORDER BY grade, display_order, version;",
                r => new SubjectOfferingInfo
                {
                    Id = G(r.GetString(0)), SubjectId = G(r.GetString(1)), YearId = G(r.GetString(2)), Grade = r.GetInt32(3), Name = r.GetString(4),
                    Order = r.GetInt32(5), Applicable = r.GetInt64(6) == 1, Version = r.GetInt32(7), Retired = r.GetInt64(8) == 1,
                }, ("$y", S(yearId)), ("$g", (object)grade ?? DBNull.Value), ("$all", includeRetired ? 1 : 0)));

        /// <summary>Adds a subject to one year and grade. No curriculum is seeded; <paramref name="applicable"/> = false records "not applicable".</summary>
        public SchoolResult AddSubject(SessionToken token, Guid yearId, int grade, string name, bool applicable) => Do(token, Permissions.YearManage, (c, tx, actor) =>
        {
            if (!Year(c, tx, yearId).IsWritable) throw new SchoolException(SchoolErrors.YearClosed);
            var g = new GradeLevel(grade);
            var n = Name(name, 100, SchoolErrors.NameRequired);
            var subject = Guid.NewGuid();
            Exec(c, tx, "INSERT INTO subject(id, school_id, source_label, created_utc) VALUES ($i,$s,NULL,$t);", ("$i", S(subject)), ("$s", S(SchoolId(c, tx))), ("$t", Now()));
            var id = InsertOffering(c, tx, yearId, g.Value, subject, n, NextOrder(c, tx, "subject_offering", "academic_year_id=$y AND grade=" + g.Value, yearId), applicable, 1, null);
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(id), "success", "subject-added");
            return id;
        });

        /// <summary>
        /// Changes name or applicability. Draft year: in place. Active year: a new version replaces the old one, which is retired,
        /// so anything that referenced the old definition keeps its meaning. Closed year: refused.
        /// </summary>
        public SchoolResult EditSubject(SessionToken token, Guid offeringId, string name, bool applicable) => Do(token, Permissions.YearManage, (c, tx, actor) =>
        {
            var row = QueryOne(c, tx, "SELECT academic_year_id, grade, subject_id, display_order, version, retired FROM subject_offering WHERE id=$i;",
                r => new { Year = G(r.GetString(0)), Grade = r.GetInt32(1), Subject = G(r.GetString(2)), Order = r.GetInt32(3), Version = r.GetInt32(4), Retired = r.GetInt64(5) == 1 },
                ("$i", S(offeringId))) ?? throw new SchoolException(SchoolErrors.NotFound);
            if (row.Retired) throw new SchoolException(SchoolErrors.NotAllowed);
            var y = Year(c, tx, row.Year);
            if (!y.IsWritable) throw new SchoolException(SchoolErrors.YearClosed);
            var n = Name(name, 100, SchoolErrors.NameRequired);
            Guid result = offeringId;
            if (y.State == AcademicYearState.Draft)
                Exec(c, tx, "UPDATE subject_offering SET display_name=$n, applicable=$a WHERE id=$i;", ("$n", n), ("$a", applicable ? 1 : 0), ("$i", S(offeringId)));
            else
            {
                Exec(c, tx, "UPDATE subject_offering SET retired=1 WHERE id=$i;", ("$i", S(offeringId)));
                result = InsertOffering(c, tx, row.Year, row.Grade, row.Subject, n, row.Order, applicable, row.Version + 1, offeringId);
            }
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(result), "success", y.State == AcademicYearState.Draft ? "subject-edited" : "subject-versioned");
            return result;
        });

        public SchoolResult RetireSubject(SessionToken token, Guid offeringId) => Do(token, Permissions.YearManage, (c, tx, actor) =>
        {
            var yearId = G(One(c, tx, "SELECT academic_year_id FROM subject_offering WHERE id=$i;", ("$i", S(offeringId))) ?? throw new SchoolException(SchoolErrors.NotFound));
            if (!Year(c, tx, yearId).IsWritable) throw new SchoolException(SchoolErrors.YearClosed);
            Exec(c, tx, "UPDATE subject_offering SET retired=1 WHERE id=$i;", ("$i", S(offeringId)));
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(offeringId), "success", "subject-retired");
            return offeringId;
        });

        /// <summary>Display order only (presentation); does not change what a subject means.</summary>
        public SchoolResult MoveSubject(SessionToken token, Guid offeringId, int newOrder) => Do(token, Permissions.YearManage, (c, tx, actor) =>
        {
            var row = QueryOne(c, tx, "SELECT academic_year_id, grade FROM subject_offering WHERE id=$i AND retired=0;", r => new { Year = G(r.GetString(0)), Grade = r.GetInt32(1) }, ("$i", S(offeringId)))
                      ?? throw new SchoolException(SchoolErrors.NotFound);
            if (!Year(c, tx, row.Year).IsWritable) throw new SchoolException(SchoolErrors.YearClosed);
            Reorder(c, tx, "subject_offering", "academic_year_id=$y AND grade=" + row.Grade + " AND retired=0", row.Year, offeringId, newOrder);
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(offeringId), "success", "subject-moved");
            return offeringId;
        });

        /// <summary>Copies the current subject offerings of one year into another year that has none yet (an editable starting point).</summary>
        public SchoolResult CopySubjects(SessionToken token, Guid fromYearId, Guid toYearId) => Do(token, Permissions.YearManage, (c, tx, actor) =>
        {
            Year(c, tx, fromYearId);
            if (!Year(c, tx, toYearId).IsWritable) throw new SchoolException(SchoolErrors.YearClosed);
            if (Count(c, tx, "SELECT count(*) FROM subject_offering WHERE academic_year_id=$y;", ("$y", S(toYearId))) != 0) throw new SchoolException(SchoolErrors.PeriodNotEmpty);
            var rows = Query(c, tx, "SELECT grade, subject_id, display_name, display_order, applicable FROM subject_offering WHERE academic_year_id=$y AND retired=0 ORDER BY grade, display_order;",
                r => new { Grade = r.GetInt32(0), Subject = G(r.GetString(1)), Name = r.GetString(2), Order = r.GetInt32(3), Applicable = r.GetInt64(4) == 1 }, ("$y", S(fromYearId)));
            foreach (var r in rows) InsertOffering(c, tx, toYearId, r.Grade, r.Subject, r.Name, r.Order, r.Applicable, 1, null);
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(toYearId), "success", "subjects-copied " + rows.Count.ToString(CultureInfo.InvariantCulture));
            return toYearId;
        });

        private Guid InsertOffering(SqliteConnection c, SqliteTransaction tx, Guid yearId, int grade, Guid subject, string name, int order, bool applicable, int version, Guid? replaces)
        {
            var id = Guid.NewGuid();
            Exec(c, tx, "INSERT INTO subject_offering(id, academic_year_id, grade, subject_id, display_name, display_order, applicable, retired, version, replaces_id, created_utc) " +
                        "VALUES ($i,$y,$g,$s,$n,$o,$a,0,$v,$r,$t);",
                ("$i", S(id)), ("$y", S(yearId)), ("$g", grade), ("$s", S(subject)), ("$n", name), ("$o", order), ("$a", applicable ? 1 : 0), ("$v", version),
                ("$r", replaces.HasValue ? (object)S(replaces.Value) : DBNull.Value), ("$t", Now()));
            return id;
        }

        // ------------------------------------------------------------------ «اولویت ایثارگری» catalog (Owner)

        private static readonly string[] PriorityReaders = { Permissions.StudentSensitiveView, Permissions.StudentSensitiveEdit, Permissions.PriorityCatalog };

        public IReadOnlyList<PriorityInfo> ListPriorities(SessionToken token, bool includeRetired = false) => _sm.RunAny(token, PriorityReaders, (c, tx, actor) =>
            Query(c, tx, "SELECT p.id, p.label, p.display_order, p.retired, EXISTS (SELECT 1 FROM enrollment e WHERE e.priority_option_id = p.id) " +
                         "FROM priority_option p WHERE ($all = 1 OR p.retired = 0) ORDER BY p.display_order, p.id;",
                r => new PriorityInfo { Id = G(r.GetString(0)), Label = r.GetString(1), Order = r.GetInt32(2), Retired = r.GetInt64(3) == 1, Referenced = r.GetInt64(4) == 1 },
                ("$all", includeRetired ? 1 : 0)));

        public SchoolResult AddPriority(SessionToken token, string label) => Do(token, Permissions.PriorityCatalog, (c, tx, actor) =>
        {
            var l = Name(label, 100, SchoolErrors.NameRequired);
            var id = Guid.NewGuid();
            Exec(c, tx, "INSERT INTO priority_option(id, school_id, label, display_order, retired, created_utc, updated_utc) VALUES ($i,$s,$l,$o,0,$t,$t);",
                ("$i", S(id)), ("$s", S(SchoolId(c, tx))), ("$l", l), ("$o", NextOrder(c, tx, "priority_option", "1=1", null)), ("$t", Now()));
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(id), "success", "priority-added");
            return id;
        });

        /// <summary>Only an unreferenced value can be renamed (also enforced by a trigger); a referenced value is retired and replaced.</summary>
        public SchoolResult RenamePriority(SessionToken token, Guid id, string label) => Do(token, Permissions.PriorityCatalog, (c, tx, actor) =>
        {
            var l = Name(label, 100, SchoolErrors.NameRequired);
            Require(Exec(c, tx, "UPDATE priority_option SET label=$l, updated_utc=$t WHERE id=$i AND retired=0;", ("$l", l), ("$t", Now()), ("$i", S(id))) == 1);
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(id), "success", "priority-renamed");
            return id;
        });

        public SchoolResult RetirePriority(SessionToken token, Guid id) => Do(token, Permissions.PriorityCatalog, (c, tx, actor) =>
        {
            Require(Exec(c, tx, "UPDATE priority_option SET retired=1, updated_utc=$t WHERE id=$i;", ("$t", Now()), ("$i", S(id))) == 1);
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(id), "success", "priority-retired");
            return id;
        });

        public SchoolResult MovePriority(SessionToken token, Guid id, int newOrder) => Do(token, Permissions.PriorityCatalog, (c, tx, actor) =>
        {
            Require(Count(c, tx, "SELECT count(*) FROM priority_option WHERE id=$i AND retired=0;", ("$i", S(id))) == 1);
            Reorder(c, tx, "priority_option", "retired=0", null, id, newOrder);
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(id), "success", "priority-moved");
            return id;
        });

        // ------------------------------------------------------------------ assessment periods (Owner; EDU-03 / O-02)

        public IReadOnlyList<PeriodInfo> ListPeriods(SessionToken token, Guid yearId, bool includeRetired = false) => _sm.RunAny(token, StructureReaders, (c, tx, actor) =>
            Periods(c, tx, yearId, includeRetired));

        public SchoolResult AddPeriod(SessionToken token, Guid yearId, string name, DateTime start, DateTime end) => Do(token, Permissions.AssessmentPeriods, (c, tx, actor) =>
        {
            var y = Year(c, tx, yearId);
            if (!y.IsWritable) throw new SchoolException(SchoolErrors.YearClosed);
            CheckPeriod(c, tx, y, name, start, end, null);
            var id = InsertPeriod(c, tx, yearId, PersianText.NormalizeLetters(name), NextOrder(c, tx, "assessment_period", "academic_year_id=$y AND retired=0", yearId), start, end, 1, null);
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(id), "success", "period-added");
            return id;
        });

        /// <summary>Name and dates. Draft year: in place. Active year: versioned replacement (old row retired). Closed year: refused.</summary>
        public SchoolResult EditPeriod(SessionToken token, Guid periodId, string name, DateTime start, DateTime end) => Do(token, Permissions.AssessmentPeriods, (c, tx, actor) =>
        {
            var p = Periods(c, tx, null, true, periodId).FirstOrDefault() ?? throw new SchoolException(SchoolErrors.NotFound);
            if (p.Retired) throw new SchoolException(SchoolErrors.NotAllowed);
            var y = Year(c, tx, p.YearId);
            if (!y.IsWritable) throw new SchoolException(SchoolErrors.YearClosed);
            CheckPeriod(c, tx, y, name, start, end, periodId);
            var n = PersianText.NormalizeLetters(name);
            Guid result = periodId;
            if (y.State == AcademicYearState.Draft)
                Exec(c, tx, "UPDATE assessment_period SET name=$n, start_date=$a, end_date=$b WHERE id=$i;",
                    ("$n", n), ("$a", AssessmentPeriodRules.IsoDate(start)), ("$b", AssessmentPeriodRules.IsoDate(end)), ("$i", S(periodId)));
            else
            {
                Exec(c, tx, "UPDATE assessment_period SET retired=1 WHERE id=$i;", ("$i", S(periodId)));
                result = InsertPeriod(c, tx, p.YearId, n, p.Order, start, end, p.Version + 1, periodId);
            }
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(result), "success", y.State == AcademicYearState.Draft ? "period-edited" : "period-versioned");
            return result;
        });

        public SchoolResult RetirePeriod(SessionToken token, Guid periodId) => Do(token, Permissions.AssessmentPeriods, (c, tx, actor) =>
        {
            var p = Periods(c, tx, null, true, periodId).FirstOrDefault() ?? throw new SchoolException(SchoolErrors.NotFound);
            if (!Year(c, tx, p.YearId).IsWritable) throw new SchoolException(SchoolErrors.YearClosed);
            Exec(c, tx, "UPDATE assessment_period SET retired=1 WHERE id=$i;", ("$i", S(periodId)));
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(periodId), "success", "period-retired");
            return periodId;
        });

        public SchoolResult MovePeriod(SessionToken token, Guid periodId, int newOrder) => Do(token, Permissions.AssessmentPeriods, (c, tx, actor) =>
        {
            var p = Periods(c, tx, null, false, periodId).FirstOrDefault() ?? throw new SchoolException(SchoolErrors.NotFound);
            if (!Year(c, tx, p.YearId).IsWritable) throw new SchoolException(SchoolErrors.YearClosed);
            Reorder(c, tx, "assessment_period", "academic_year_id=$y AND retired=0", p.YearId, periodId, newOrder);
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(periodId), "success", "period-moved");
            return periodId;
        });

        /// <summary>Starting point for a year without enabled periods. The result is ordinary, editable rows.</summary>
        public SchoolResult ApplyPeriodPreset(SessionToken token, Guid yearId, AssessmentPreset preset) => Do(token, Permissions.AssessmentPeriods, (c, tx, actor) =>
        {
            var y = Year(c, tx, yearId);
            if (!y.IsWritable) throw new SchoolException(SchoolErrors.YearClosed);
            if (Periods(c, tx, yearId, false).Count != 0) throw new SchoolException(SchoolErrors.PeriodNotEmpty);
            int order = 1;
            foreach (var p in AssessmentPeriodRules.Preset(preset, y.StartSolarYear)) InsertPeriod(c, tx, yearId, p.Name, order++, p.Start, p.End, 1, null);
            _sm.AuditInRun(tx, AuditKinds.SchoolCatalog, actor, S(yearId), "success", "period-preset " + preset);
            return yearId;
        });

        private void CheckPeriod(SqliteConnection c, SqliteTransaction tx, AcademicYear y, string name, DateTime start, DateTime end, Guid? self)
        {
            var others = Periods(c, tx, y.Id, false).Select(o => new AssessmentPeriodDefinition(o.Id, o.Name, o.Order, o.Start, o.End));
            var err = AssessmentPeriodRules.Validate(y.StartSolarYear, name, start, end, others, self);
            if (err != null) throw new SchoolException(err);
        }

        private Guid InsertPeriod(SqliteConnection c, SqliteTransaction tx, Guid yearId, string name, int order, DateTime start, DateTime end, int version, Guid? replaces)
        {
            var id = Guid.NewGuid();
            Exec(c, tx, "INSERT INTO assessment_period(id, academic_year_id, name, display_order, start_date, end_date, retired, version, replaces_id, created_utc) " +
                        "VALUES ($i,$y,$n,$o,$a,$b,0,$v,$r,$t);",
                ("$i", S(id)), ("$y", S(yearId)), ("$n", name), ("$o", order), ("$a", AssessmentPeriodRules.IsoDate(start)), ("$b", AssessmentPeriodRules.IsoDate(end)),
                ("$v", version), ("$r", replaces.HasValue ? (object)S(replaces.Value) : DBNull.Value), ("$t", Now()));
            return id;
        }

        private static List<PeriodInfo> Periods(SqliteConnection c, SqliteTransaction tx, Guid? yearId, bool includeRetired, Guid? id = null) =>
            Query(c, tx, "SELECT id, academic_year_id, name, display_order, start_date, end_date, version, retired, replaces_id FROM assessment_period " +
                         "WHERE ($y IS NULL OR academic_year_id=$y) AND ($id IS NULL OR id=$id) AND ($all = 1 OR retired = 0) ORDER BY display_order, version;",
                r => new PeriodInfo
                {
                    Id = G(r.GetString(0)), YearId = G(r.GetString(1)), Name = r.GetString(2), Order = r.GetInt32(3),
                    Start = AssessmentPeriodRules.ParseIsoDate(r.GetString(4)), End = AssessmentPeriodRules.ParseIsoDate(r.GetString(5)),
                    Version = r.GetInt32(6), Retired = r.GetInt64(7) == 1, ReplacesId = r.IsDBNull(8) ? (Guid?)null : G(r.GetString(8)),
                }, ("$y", yearId.HasValue ? (object)S(yearId.Value) : DBNull.Value), ("$id", id.HasValue ? (object)S(id.Value) : DBNull.Value), ("$all", includeRetired ? 1 : 0));

        // ------------------------------------------------------------------ shared helpers

        private SchoolResult Do(SessionToken token, string permission, Func<SqliteConnection, SqliteTransaction, Guid, Guid> work)
        {
            try { return SchoolResult.Success(_sm.Run(token, permission, work)); }
            catch (SchoolException e) { return SchoolResult.Fail(e.Code, e.Id); }
            catch (DomainException e) { return SchoolResult.Fail(MapDomain(e.Code)); }
            catch (SqliteException e) when (e.SqliteErrorCode == 19) { return SchoolResult.Fail(MapConstraint(e.Message)); }
        }

        private static string MapDomain(string code)
        {
            switch (code)
            {
                case "year.closed": return SchoolErrors.YearClosed;
                case "year.invalid_transition": return SchoolErrors.InvalidTransition;
                case "text.required":
                case "text.too_long": return SchoolErrors.NameRequired;
                default: return code != null && code.StartsWith("grade.", StringComparison.Ordinal) ? SchoolErrors.ClassInput : SchoolErrors.InvalidInput;
            }
        }

        internal static string MapConstraint(string message)
        {
            var m = message ?? "";
            if (m.Contains("record_locked")) return SchoolErrors.RecordLocked;
            if (m.Contains("record_reference")) return SchoolErrors.RecordReference;
            if (m.Contains("catalog_referenced")) return SchoolErrors.CatalogReferenced;
            if (m.Contains("year_closed_or_invalid_transition")) return SchoolErrors.InvalidTransition;
            if (m.Contains("year_closed")) return SchoolErrors.YearClosed;
            if (m.Contains("period_out_of_year_or_overlap")) return AssessmentPeriodRules.ErrorOverlap;
            if (m.Contains("priority_referenced")) return SchoolErrors.PriorityReferenced;
            if (m.Contains("catalog_retire_only") || m.Contains("soft_delete_only") || m.Contains("journal_immutable") || m.Contains("year_not_draft")) return SchoolErrors.NotAllowed;
            if (m.Contains("academic_year.school_id, academic_year.start_solar_year")) return SchoolErrors.YearExists;
            if (m.Contains("academic_year.school_id")) return SchoolErrors.SingleActiveYear;
            if (m.Contains("student.national_id")) return SchoolErrors.NationalIdDuplicate;
            if (m.Contains("classroom.academic_year_id, classroom.code")) return SchoolErrors.ClassCodeExists;
            if (m.Contains("enrollment.student_id")) return SchoolErrors.EnrollmentExists;
            return SchoolErrors.Storage;
        }

        /// <summary>The school row, created once from the configured profile (home title byte for byte, never normalized).</summary>
        private Guid SchoolId(SqliteConnection c, SqliteTransaction tx)
        {
            var id = One(c, tx, "SELECT id FROM school_profile ORDER BY created_utc, id LIMIT 1;");
            if (id != null) return G(id);
            var p = _profile.Load() ?? throw new SchoolException(SchoolErrors.NotConfigured);
            Exec(c, tx, "INSERT INTO school_profile(id, school_name, home_title, logo_asset_id, created_utc, updated_utc) VALUES ($i,$n,$t,$l,$c,$c);",
                ("$i", S(p.Id)), ("$n", p.SchoolName), ("$t", p.HomeTitle), ("$l", (object)p.LogoAssetId ?? DBNull.Value), ("$c", Now()));
            return p.Id;
        }

        /// <summary>The configured title for year snapshots, exactly as configured.</summary>
        private string SchoolTitle()
        {
            var p = _profile.Load() ?? throw new SchoolException(SchoolErrors.NotConfigured);
            return p.HomeTitle;
        }

        private static AcademicYear Year(SqliteConnection c, SqliteTransaction tx, Guid yearId) =>
            QueryOne(c, tx, "SELECT id, school_id, start_solar_year, state FROM academic_year WHERE id=$i;",
                r => new AcademicYear(G(r.GetString(0)), G(r.GetString(1)), r.GetInt32(2), (AcademicYearState)r.GetInt32(3)), ("$i", S(yearId)))
            ?? throw new SchoolException(SchoolErrors.NotFound);

        private static string TeacherName(SqliteConnection c, SqliteTransaction tx, Guid? teacherId)
        {
            if (!teacherId.HasValue) return null;
            return One(c, tx, "SELECT name FROM teacher WHERE id=$i AND retired=0;", ("$i", S(teacherId.Value))) ?? throw new SchoolException(SchoolErrors.NotFound);
        }

        private static string Code(string code)
        {
            var c = PersianText.NormalizeLetters(code);
            if (string.IsNullOrEmpty(c) || c.Length > 20) throw new SchoolException(SchoolErrors.ClassInput);
            return c;
        }

        private static string Name(string text, int max, string error)
        {
            var n = PersianText.NormalizeLetters(text);
            if (string.IsNullOrEmpty(n) || n.Length > max) throw new SchoolException(error);
            return n;
        }

        private static string OptionalText(string text, int max, string error)
        {
            var n = PersianText.NormalizeLetters(text);
            if (string.IsNullOrEmpty(n)) return null;
            if (n.Length > max) throw new SchoolException(error);
            return n;
        }

        private static void Require(bool condition) { if (!condition) throw new SchoolException(SchoolErrors.NotFound); }

        private static int NextOrder(SqliteConnection c, SqliteTransaction tx, string table, string where, Guid? yearId) =>
            Count(c, tx, "SELECT COALESCE(MAX(display_order), 0) + 1 FROM " + table + " WHERE " + where + ";", ("$y", yearId.HasValue ? (object)S(yearId.Value) : DBNull.Value));

        /// <summary>Moves one row to position <paramref name="newOrder"/> (1-based) among the rows selected by <paramref name="where"/>, renumbering densely.</summary>
        private static void Reorder(SqliteConnection c, SqliteTransaction tx, string table, string where, Guid? yearId, Guid id, int newOrder)
        {
            var ids = Strings(c, tx, "SELECT id FROM " + table + " WHERE " + where + " ORDER BY display_order, id;", ("$y", yearId.HasValue ? (object)S(yearId.Value) : DBNull.Value));
            ids.Remove(S(id));
            ids.Insert(Math.Max(0, Math.Min(ids.Count, newOrder - 1)), S(id));
            for (int i = 0; i < ids.Count; i++) Exec(c, tx, "UPDATE " + table + " SET display_order=$o WHERE id=$i;", ("$o", i + 1), ("$i", ids[i]));
        }

        private string Now() => AccountStore.Ts(_clock.UtcNow);
        private static string S(Guid g) => g.ToString("D");
        private static Guid G(string s) => Guid.ParseExact(s, "D");

        private static int Exec(SqliteConnection c, SqliteTransaction tx, string sql, params (string, object)[] p) => AccountStore.Exec(c, tx, sql, p);

        private static int Count(SqliteConnection c, SqliteTransaction tx, string sql, params (string, object)[] p) =>
            Convert.ToInt32(Scalar(c, tx, sql, p) ?? 0L, CultureInfo.InvariantCulture);

        private static string One(SqliteConnection c, SqliteTransaction tx, string sql, params (string, object)[] p) => Scalar(c, tx, sql, p) as string;

        private static object Scalar(SqliteConnection c, SqliteTransaction tx, string sql, params (string, object)[] p)
        {
            using (var cmd = Cmd(c, tx, sql, p))
            {
                var o = cmd.ExecuteScalar();
                return o is DBNull ? null : o;
            }
        }

        private static List<string> Strings(SqliteConnection c, SqliteTransaction tx, string sql, params (string, object)[] p) => Query(c, tx, sql, r => r.GetString(0), p);

        private static List<T> Query<T>(SqliteConnection c, SqliteTransaction tx, string sql, Func<SqliteDataReader, T> map, params (string, object)[] p)
        {
            var list = new List<T>();
            using (var cmd = Cmd(c, tx, sql, p))
            using (var r = cmd.ExecuteReader())
                while (r.Read()) list.Add(map(r));
            return list;
        }

        private static T QueryOne<T>(SqliteConnection c, SqliteTransaction tx, string sql, Func<SqliteDataReader, T> map, params (string, object)[] p) where T : class
        {
            using (var cmd = Cmd(c, tx, sql, p))
            using (var r = cmd.ExecuteReader())
                return r.Read() ? map(r) : null;
        }

        private static SqliteCommand Cmd(SqliteConnection c, SqliteTransaction tx, string sql, (string, object)[] p)
        {
            var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            foreach (var kv in p) cmd.Parameters.AddWithValue(kv.Item1, kv.Item2 ?? DBNull.Value);
            return cmd;
        }
    }
}
