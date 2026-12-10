using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using ParvNegar.Application.Security;
using ParvNegar.Domain;

namespace ParvNegar.Application.School
{
    /// <summary>
    /// Student identity (stable random id, independent of the academic year), annual enrollment with its year snapshots,
    /// guardians, sensitive values, the recycle bin and promotion (O-07 / O-08, approved 2026-12-10).
    /// </summary>
    public sealed partial class SchoolService
    {
        // ------------------------------------------------------------------ search and detail

        /// <summary>
        /// Paged search by normalized name (Persian Yeh/Kaf and digits) or an exact national ID, filtered by year, grade and class.
        /// National IDs are masked without student.identifier.view. Target group and priority appear only when requested and
        /// permitted (student.sensitive.view); default lists never contain them.
        /// </summary>
        public StudentPage Search(SessionToken token, StudentQuery q)
        {
            q = q ?? new StudentQuery();
            bool fullId = _sm.IsAuthorized(token, Permissions.StudentIdentifierView);
            bool sensitive = q.IncludeSensitive && _sm.IsAuthorized(token, Permissions.StudentSensitiveView);
            int size = Math.Max(1, Math.Min(MaxPageSize, q.PageSize <= 0 ? 50 : q.PageSize));
            int page = Math.Max(0, q.Page);
            var key = PersianText.SearchKey(q.Text ?? "");
            string exactId = NationalId.TryParse(q.Text ?? "", out var nid) ? nid.Digits : null;
            return _sm.Run(token, Permissions.StudentView, (c, tx, actor) =>
            {
                // Without a year filter the row shows the active (else the latest) year's enrollment, but students without one stay listed.
                var shown = q.YearId ?? DefaultYear(c, tx);
                const string from = " FROM student s LEFT JOIN enrollment e ON e.student_id = s.id AND e.academic_year_id = $ey AND e.removed_utc IS NULL " +
                                    "LEFT JOIN classroom k ON k.id = e.classroom_id LEFT JOIN priority_option p ON p.id = e.priority_option_id " +
                                    "WHERE s.deleted_utc IS NULL AND ($y IS NULL OR e.id IS NOT NULL) AND ($g IS NULL OR e.grade = $g) AND ($c IS NULL OR e.classroom_id = $c) " +
                                    "AND ($k = '' OR s.full_name_key LIKE $like ESCAPE '\\' OR ($nid IS NOT NULL AND s.national_id = $nid))";
                var p = new (string, object)[]
                {
                    ("$y", q.YearId.HasValue ? (object)S(q.YearId.Value) : DBNull.Value), ("$ey", shown.HasValue ? (object)S(shown.Value) : DBNull.Value), ("$g", (object)q.Grade ?? DBNull.Value),
                    ("$c", q.ClassId.HasValue ? (object)S(q.ClassId.Value) : DBNull.Value), ("$k", key), ("$like", "%" + LikeEscape(key) + "%"),
                    ("$nid", (object)exactId ?? DBNull.Value), ("$n", size), ("$o", page * size),
                };
                int total = Count(c, tx, "SELECT count(*)" + from + ";", p);
                var items = Query(c, tx, "SELECT s.id, s.full_name, s.national_id, e.id, e.grade, k.name, e.target_group, p.label, e.defaults_pending" + from +
                                         " ORDER BY s.full_name_key, s.id LIMIT $n OFFSET $o;", r => new StudentListItem
                {
                    StudentId = G(r.GetString(0)), DisplayName = r.GetString(1),
                    NationalIdDisplay = r.IsDBNull(2) ? null : fullId ? r.GetString(2) : Mask(r.GetString(2)),
                    EnrollmentId = r.IsDBNull(3) ? (Guid?)null : G(r.GetString(3)), Grade = r.IsDBNull(4) ? (int?)null : r.GetInt32(4),
                    ClassName = r.IsDBNull(5) ? null : r.GetString(5),
                    TargetGroup = sensitive && !r.IsDBNull(6) ? (TargetGroupState?)r.GetInt32(6) : null,
                    Priority = sensitive && !r.IsDBNull(7) ? r.GetString(7) : null,
                    DefaultsPending = !r.IsDBNull(8) && r.GetInt64(8) == 1,
                }, p);
                return new StudentPage { Items = items, Total = total, Page = page, PageSize = size };
            });
        }

        public StudentDetail GetStudent(SessionToken token, Guid studentId)
        {
            bool fullId = _sm.IsAuthorized(token, Permissions.StudentIdentifierView);
            bool sensitive = _sm.IsAuthorized(token, Permissions.StudentSensitiveView);
            bool deletedVisible = _sm.IsAuthorized(token, Permissions.StudentDeleteRestore);
            return _sm.Run(token, Permissions.StudentView, (c, tx, actor) =>
            {
                var d = QueryOne(c, tx, "SELECT id, first_name, family_name, full_name, father_name, national_id, national_id_ack_by, deleted_utc FROM student WHERE id=$i;",
                    r => new StudentDetail
                    {
                        Id = G(r.GetString(0)), FirstName = r.IsDBNull(1) ? null : r.GetString(1), FamilyName = r.IsDBNull(2) ? null : r.GetString(2),
                        FullName = r.GetString(3), FatherName = r.IsDBNull(4) ? null : r.GetString(4),
                        NationalIdUnknown = r.IsDBNull(5), NationalIdDisplay = r.IsDBNull(5) ? null : fullId ? r.GetString(5) : Mask(r.GetString(5)),
                        NationalIdFullyVisible = fullId, CheckDigitInvalid = !r.IsDBNull(5) && !NationalId.Parse(r.GetString(5)).HasValidCheckDigit,
                        CheckDigitAcknowledged = !r.IsDBNull(6), SensitiveVisible = sensitive,
                        DeletedUtc = r.IsDBNull(7) ? (DateTime?)null : DateTime.Parse(r.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal),
                    }, ("$i", S(studentId))) ?? throw new SchoolException(SchoolErrors.NotFound);
                if (d.DeletedUtc.HasValue && !deletedVisible) throw new UnauthorizedOperationException(Permissions.StudentDeleteRestore);
                d.Enrollments = Enrollments(c, tx, "e.student_id=$i", ("$i", S(studentId))).Select(e => Redact(e, sensitive)).ToList();
                return d;
            });
        }

        private static Guid? DefaultYear(SqliteConnection c, SqliteTransaction tx)
        {
            var id = One(c, tx, "SELECT id FROM academic_year ORDER BY state = 1 DESC, start_solar_year DESC LIMIT 1;");
            return id == null ? (Guid?)null : G(id);
        }

        private static EnrollmentInfo Redact(EnrollmentInfo e, bool sensitive)
        {
            if (!sensitive) { e.TargetGroup = null; e.PriorityId = null; e.Priority = null; }
            return e;
        }

        private static List<EnrollmentInfo> Enrollments(SqliteConnection c, SqliteTransaction tx, string where, params (string, object)[] p)
        {
            var list = Query(c, tx, "SELECT e.id, e.academic_year_id, y.start_solar_year, y.state, e.grade, e.classroom_id, e.snapshot_classroom, e.snapshot_teacher, " +
                                    "e.snapshot_student_name, e.snapshot_school_title, e.status, e.removed_utc, e.defaults_pending, e.target_group, e.priority_option_id, pr.label, " +
                                    "e.follow_up_guardian, e.notes FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id " +
                                    "LEFT JOIN priority_option pr ON pr.id = e.priority_option_id WHERE " + where + " ORDER BY y.start_solar_year DESC;",
                r => new EnrollmentInfo
                {
                    Id = G(r.GetString(0)), YearId = G(r.GetString(1)), YearLabel = AcademicCalendar.Label(r.GetInt32(2)), YearState = (AcademicYearState)r.GetInt32(3),
                    Grade = r.GetInt32(4), ClassId = G(r.GetString(5)), ClassName = r.GetString(6), TeacherName = r.IsDBNull(7) ? null : r.GetString(7),
                    SnapshotStudentName = r.GetString(8), SnapshotSchoolTitle = r.GetString(9), Status = (EnrollmentStatus)r.GetInt32(10), Removed = !r.IsDBNull(11),
                    DefaultsPending = r.GetInt64(12) == 1, TargetGroup = (TargetGroupState)r.GetInt32(13), PriorityId = r.IsDBNull(14) ? (Guid?)null : G(r.GetString(14)),
                    Priority = r.IsDBNull(15) ? null : r.GetString(15), FollowUpGuardian = r.IsDBNull(16) ? (GuardianRelation?)null : (GuardianRelation)r.GetInt32(16),
                    Notes = r.IsDBNull(17) ? null : r.GetString(17),
                }, p);
            foreach (var e in list)
                e.Guardians = Query(c, tx, "SELECT relation, name, education, occupation, mobile FROM enrollment_guardian WHERE enrollment_id=$e ORDER BY relation;",
                    r => new GuardianInfo
                    {
                        Relation = (GuardianRelation)r.GetInt32(0), Name = r.IsDBNull(1) ? null : r.GetString(1), Education = r.IsDBNull(2) ? null : r.GetString(2),
                        Occupation = r.IsDBNull(3) ? null : r.GetString(3), Mobile = r.IsDBNull(4) ? null : r.GetString(4),
                    }, ("$e", S(e.Id)));
            return list;
        }

        // ------------------------------------------------------------------ create and edit

        /// <summary>Creates the identity and its enrollment in one transaction. Required: first name, family name, year and class (grade from the class).</summary>
        public SchoolResult CreateStudent(SessionToken token, StudentInput student, EnrollmentInput enrollment)
        {
            if (student == null || enrollment == null) return SchoolResult.Fail(SchoolErrors.FirstNameRequired);
            var ack = AckAllowed(token, student);
            if (enrollment.SetSensitive && !_sm.IsAuthorized(token, Permissions.StudentSensitiveEdit)) throw new UnauthorizedOperationException(Permissions.StudentSensitiveEdit);
            bool canRestore = _sm.IsAuthorized(token, Permissions.StudentDeleteRestore);
            return Do(token, Permissions.StudentCreate, (c, tx, actor) =>
            {
                var id = Guid.NewGuid();
                var v = ValidateIdentity(c, tx, student, null, ack, canRestore);
                var now = Now();
                Exec(c, tx, "INSERT INTO student(id, full_name, full_name_key, father_name, national_id, is_target_group, is_archived, created_utc, updated_utc, " +
                            "first_name, family_name, school_id, national_id_ack_by) VALUES ($i,$fn,$k,$f,$n,0,0,$t,$t,$a,$b,$s,$ack);",
                    ("$i", S(id)), ("$fn", v.Full), ("$k", PersianText.SearchKey(v.Full)), ("$f", (object)v.Father ?? DBNull.Value), ("$n", (object)v.Nid ?? DBNull.Value),
                    ("$t", now), ("$a", v.First), ("$b", v.Family), ("$s", S(SchoolId(c, tx))), ("$ack", v.AckInvalid ? (object)S(actor) : DBNull.Value));
                var e = InsertEnrollment(c, tx, actor, id, v.Full, enrollment, null);
                _sm.AuditInRun(tx, AuditKinds.StudentCreate, actor, S(id), "success", "enrollment " + S(e) + (v.AckInvalid ? " check-digit-acknowledged" : ""));
                return id;
            });
        }

        public SchoolResult UpdateStudent(SessionToken token, Guid studentId, StudentInput student)
        {
            if (student == null) return SchoolResult.Fail(SchoolErrors.FirstNameRequired);
            var ack = AckAllowed(token, student);
            bool canRestore = _sm.IsAuthorized(token, Permissions.StudentDeleteRestore);
            return Do(token, Permissions.StudentEdit, (c, tx, actor) =>
            {
                var current = QueryOne(c, tx, "SELECT deleted_utc, national_id, national_id_ack_by FROM student WHERE id=$i;",
                    r => new { Deleted = !r.IsDBNull(0), Nid = r.IsDBNull(1) ? null : r.GetString(1), Ack = r.IsDBNull(2) ? null : r.GetString(2) }, ("$i", S(studentId)))
                    ?? throw new SchoolException(SchoolErrors.NotFound);
                if (current.Deleted) throw new SchoolException(SchoolErrors.StudentDeleted);
                var v = ValidateIdentity(c, tx, student, studentId, ack, canRestore);
                // An earlier acknowledgement stays valid for the same ID; a changed invalid ID needs a new one.
                string ackBy = v.Nid == null ? null : v.AckInvalid ? S(actor) : v.Nid == current.Nid ? current.Ack : null;
                if (v.Nid != null && !NationalId.Parse(v.Nid).HasValidCheckDigit && ackBy == null) throw new SchoolException(SchoolErrors.NationalIdChecksum);
                Exec(c, tx, "UPDATE student SET full_name=$fn, full_name_key=$k, father_name=$f, national_id=$n, first_name=$a, family_name=$b, national_id_ack_by=$ack, updated_utc=$t WHERE id=$i;",
                    ("$fn", v.Full), ("$k", PersianText.SearchKey(v.Full)), ("$f", (object)v.Father ?? DBNull.Value), ("$n", (object)v.Nid ?? DBNull.Value),
                    ("$a", v.First), ("$b", v.Family), ("$ack", (object)ackBy ?? DBNull.Value), ("$t", Now()), ("$i", S(studentId)));
                _sm.AuditInRun(tx, AuditKinds.StudentUpdate, actor, S(studentId), "success", "identity" + (v.AckInvalid ? " check-digit-acknowledged" : ""));
                return studentId;
            });
        }

        /// <summary>Enrolls an existing (not deleted) student in a year that has no enrollment for them yet.</summary>
        public SchoolResult Enroll(SessionToken token, Guid studentId, EnrollmentInput enrollment)
        {
            if (enrollment == null) return SchoolResult.Fail(SchoolErrors.ClassInput);
            if (enrollment.SetSensitive && !_sm.IsAuthorized(token, Permissions.StudentSensitiveEdit)) throw new UnauthorizedOperationException(Permissions.StudentSensitiveEdit);
            return Do(token, Permissions.StudentCreate, (c, tx, actor) =>
            {
                var s = QueryOne(c, tx, "SELECT full_name, deleted_utc FROM student WHERE id=$i;", r => new { Name = r.GetString(0), Deleted = !r.IsDBNull(1) }, ("$i", S(studentId)))
                        ?? throw new SchoolException(SchoolErrors.NotFound);
                if (s.Deleted) throw new SchoolException(SchoolErrors.StudentDeleted);
                var e = InsertEnrollment(c, tx, actor, studentId, s.Name, enrollment, null);
                _sm.AuditInRun(tx, AuditKinds.EnrollmentChange, actor, S(e), "success", "enrolled");
                return e;
            });
        }

        /// <summary>
        /// Annual facts of one enrollment: class (transfer within the year, same grade), guardians, follow-up guardian, notes and,
        /// with student.sensitive.edit, target group and priority. A closed year changes only during the Owner's correction.
        /// </summary>
        public SchoolResult UpdateEnrollment(SessionToken token, Guid enrollmentId, EnrollmentInput input)
        {
            if (input == null) return SchoolResult.Fail(SchoolErrors.ClassInput);
            if (input.SetSensitive && !_sm.IsAuthorized(token, Permissions.StudentSensitiveEdit)) throw new UnauthorizedOperationException(Permissions.StudentSensitiveEdit);
            return Do(token, Permissions.StudentEdit, (c, tx, actor) =>
            {
                var e = QueryOne(c, tx, "SELECT e.academic_year_id, e.grade, e.classroom_id, e.removed_utc, s.deleted_utc FROM enrollment e JOIN student s ON s.id = e.student_id WHERE e.id=$i;",
                    r => new { Year = G(r.GetString(0)), Grade = r.GetInt32(1), Class = G(r.GetString(2)), Removed = !r.IsDBNull(3), Deleted = !r.IsDBNull(4) }, ("$i", S(enrollmentId)))
                    ?? throw new SchoolException(SchoolErrors.NotFound);
                if (e.Deleted) throw new SchoolException(SchoolErrors.StudentDeleted);
                if (e.Removed) throw new SchoolException(SchoolErrors.EnrollmentRemoved);
                bool correction = EnsureWritable(c, tx, e.Year);
                if (input.YearId != Guid.Empty && input.YearId != e.Year) throw new SchoolException(SchoolErrors.ClassWrongYear);
                if (input.ClassId != Guid.Empty && input.ClassId != e.Class)
                {
                    var k = ClassRow(c, tx, input.ClassId);
                    if (k.Year != e.Year) throw new SchoolException(SchoolErrors.ClassWrongYear);
                    if (k.Grade != e.Grade) throw new SchoolException(SchoolErrors.ClassGradeMismatch);
                    Exec(c, tx, "UPDATE enrollment SET classroom_id=$k, snapshot_classroom=$n, snapshot_teacher=$t WHERE id=$i;",
                        ("$k", S(input.ClassId)), ("$n", k.Name), ("$t", (object)k.Teacher ?? DBNull.Value), ("$i", S(enrollmentId)));
                }
                var notes = OptionalText(input.Notes, 2000, SchoolErrors.NotesTooLong);
                Exec(c, tx, "UPDATE enrollment SET follow_up_guardian=$f, notes=$n" + (input.ConfirmDefaults ? ", defaults_pending=0" : "") + " WHERE id=$i;",
                    ("$f", input.FollowUpGuardian.HasValue ? (object)(int)input.FollowUpGuardian.Value : DBNull.Value), ("$n", (object)notes ?? DBNull.Value), ("$i", S(enrollmentId)));
                if (input.SetSensitive) SetSensitive(c, tx, enrollmentId, input);
                ReplaceGuardians(c, tx, enrollmentId, input.Guardians);
                _sm.AuditInRun(tx, correction ? AuditKinds.YearCorrection : AuditKinds.EnrollmentChange, actor, S(enrollmentId), "success",
                    (correction ? "write " : "") + "enrollment" + (input.SetSensitive ? " sensitive" : "") + (input.ConfirmDefaults ? " defaults-confirmed" : ""));
                return enrollmentId;
            });
        }

        // ------------------------------------------------------------------ recycle bin (soft deletion only; no purge in v1)

        /// <summary>Removes one annual enrollment (the identity stays). Restorable.</summary>
        public SchoolResult RemoveEnrollment(SessionToken token, Guid enrollmentId) => SetEnrollmentRemoved(token, enrollmentId, true);
        public SchoolResult RestoreEnrollment(SessionToken token, Guid enrollmentId) => SetEnrollmentRemoved(token, enrollmentId, false);

        private SchoolResult SetEnrollmentRemoved(SessionToken token, Guid enrollmentId, bool remove) => Do(token, Permissions.StudentDeleteRestore, (c, tx, actor) =>
        {
            var yearId = G(One(c, tx, "SELECT academic_year_id FROM enrollment WHERE id=$i;", ("$i", S(enrollmentId))) ?? throw new SchoolException(SchoolErrors.NotFound));
            bool correction = EnsureWritable(c, tx, yearId);
            int n = remove
                ? Exec(c, tx, "UPDATE enrollment SET removed_utc=$t, removed_by=$a WHERE id=$i AND removed_utc IS NULL;", ("$t", Now()), ("$a", S(actor)), ("$i", S(enrollmentId)))
                : Exec(c, tx, "UPDATE enrollment SET removed_utc=NULL, removed_by=NULL WHERE id=$i AND removed_utc IS NOT NULL;", ("$i", S(enrollmentId)));
            if (n != 1) throw new SchoolException(SchoolErrors.NotAllowed);
            _sm.AuditInRun(tx, correction ? AuditKinds.YearCorrection : AuditKinds.EnrollmentChange, actor, S(enrollmentId), "success",
                (correction ? "write " : "") + (remove ? "removed" : "restored"));
            return enrollmentId;
        });

        /// <summary>
        /// Moves the identity to the recycle bin. Refused while the student has a current (not removed) enrollment in a year that is
        /// not closed: remove that enrollment first. Closed-year history is never touched.
        /// </summary>
        public SchoolResult DeleteStudent(SessionToken token, Guid studentId) => Do(token, Permissions.StudentDeleteRestore, (c, tx, actor) =>
        {
            if (Count(c, tx, "SELECT count(*) FROM student WHERE id=$i AND deleted_utc IS NULL;", ("$i", S(studentId))) != 1) throw new SchoolException(SchoolErrors.NotFound);
            if (Count(c, tx, "SELECT count(*) FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id WHERE e.student_id=$i AND e.removed_utc IS NULL AND y.state <> 2;",
                ("$i", S(studentId))) != 0) throw new SchoolException(SchoolErrors.HasCurrentEnrollment);
            Exec(c, tx, "UPDATE student SET deleted_utc=$t, deleted_by=$a, updated_utc=$t WHERE id=$i;", ("$t", Now()), ("$a", S(actor)), ("$i", S(studentId)));
            _sm.AuditInRun(tx, AuditKinds.StudentDelete, actor, S(studentId), "success", "recycle-bin");
            return studentId;
        });

        public SchoolResult RestoreStudent(SessionToken token, Guid studentId) => Do(token, Permissions.StudentDeleteRestore, (c, tx, actor) =>
        {
            if (Exec(c, tx, "UPDATE student SET deleted_utc=NULL, deleted_by=NULL, updated_utc=$t WHERE id=$i AND deleted_utc IS NOT NULL;", ("$t", Now()), ("$i", S(studentId))) != 1)
                throw new SchoolException(SchoolErrors.NotFound);
            _sm.AuditInRun(tx, AuditKinds.StudentRestore, actor, S(studentId), "success", "restored");
            return studentId;
        });

        public StudentPage RecycleBin(SessionToken token, int page = 0, int pageSize = 50)
        {
            bool fullId = _sm.IsAuthorized(token, Permissions.StudentIdentifierView);
            int size = Math.Max(1, Math.Min(MaxPageSize, pageSize));
            page = Math.Max(0, page);
            return _sm.Run(token, Permissions.StudentDeleteRestore, (c, tx, actor) => new StudentPage
            {
                Total = Count(c, tx, "SELECT count(*) FROM student WHERE deleted_utc IS NOT NULL;"),
                Items = Query(c, tx, "SELECT id, full_name, national_id, deleted_utc FROM student WHERE deleted_utc IS NOT NULL ORDER BY deleted_utc DESC, id LIMIT $n OFFSET $o;",
                    r => new StudentListItem
                    {
                        StudentId = G(r.GetString(0)), DisplayName = r.GetString(1), NationalIdDisplay = r.IsDBNull(2) ? null : fullId ? r.GetString(2) : Mask(r.GetString(2)),
                        DeletedUtc = DateTime.Parse(r.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal),
                    }, ("$n", size), ("$o", page * size)),
                Page = page, PageSize = size,
            });
        }

        // ------------------------------------------------------------------ promotion (preview, then one atomic, idempotent commit)

        public PromotionPreview PreviewPromotion(SessionToken token, Guid sourceYearId, Guid targetYearId, IList<PromotionRequestInput> requests)
        {
            try { return _sm.Run(token, Permissions.YearPromote, (c, tx, actor) => Plan(c, tx, sourceYearId, targetYearId, requests).Preview); }
            catch (SchoolException e) { return new PromotionPreview { Items = new PromotionPreviewItem[0], Error = e.Code }; }
        }

        /// <summary>
        /// Applies a promotion in one transaction. <paramref name="operationId"/> makes it idempotent: repeating the same operation
        /// returns the recorded result and writes nothing. Any conflict refuses the whole batch. The new enrollment copies the
        /// guardians, follow-up guardian and priority as pending defaults (to be confirmed for the new year); the target group starts
        /// unspecified; assessments, notes, talent selections and attachments are never copied. Source-year rows are not modified.
        /// </summary>
        public PromotionCommitResult CommitPromotion(SessionToken token, Guid operationId, Guid sourceYearId, Guid targetYearId, IList<PromotionRequestInput> requests)
        {
            if (operationId == Guid.Empty) return new PromotionCommitResult { Error = SchoolErrors.PromotionEmpty };
            try
            {
                return _sm.Run(token, Permissions.YearPromote, (c, tx, actor) =>
                {
                    var recorded = Query(c, tx, "SELECT i.source_enrollment_id, i.decision, o.source_year_id, o.target_year_id FROM promotion_item i JOIN promotion_operation o ON o.op_id = i.op_id WHERE i.op_id=$o;",
                        r => new { Source = G(r.GetString(0)), Decision = r.GetInt32(1), From = G(r.GetString(2)), To = G(r.GetString(3)) }, ("$o", S(operationId)));
                    if (recorded.Count != 0)
                    {
                        bool same = recorded.All(x => x.From == sourceYearId && x.To == targetYearId) && requests != null && recorded.Count == requests.Count
                            && requests.All(q => recorded.Any(x => x.Source == q.SourceEnrollmentId && x.Decision == (int)q.Decision));
                        if (!same) throw new SchoolException(SchoolErrors.PromotionOperationMismatch);
                        return new PromotionCommitResult { Ok = true, AlreadyCommitted = true };
                    }
                    var plan = Plan(c, tx, sourceYearId, targetYearId, requests);
                    if (plan.Preview.HasConflicts) return new PromotionCommitResult { Error = SchoolErrors.PromotionConflicts, Preview = plan.Preview };
                    Exec(c, tx, "INSERT INTO promotion_operation(op_id, source_year_id, target_year_id, created_by, created_utc, item_count) VALUES ($o,$s,$t,$a,$c,$n);",
                        ("$o", S(operationId)), ("$s", S(sourceYearId)), ("$t", S(targetYearId)), ("$a", S(actor)), ("$c", Now()), ("$n", plan.Items.Count));
                    var result = new PromotionCommitResult { Ok = true, Preview = plan.Preview };
                    foreach (var item in plan.Items)
                    {
                        Guid? target = null;
                        if (item.Outcome == PromotionItemOutcome.Create)
                        {
                            target = item.Target.Id;
                            CopyEnrollment(c, tx, item.Request.Source.Id, item.Target);
                            result.Created++;
                        }
                        else if (item.Outcome == PromotionItemOutcome.AlreadyApplied) { target = item.Target.Id; result.AlreadyApplied++; }
                        else result.WithoutTarget++;
                        Exec(c, tx, "INSERT INTO promotion_item(op_id, student_id, source_enrollment_id, decision, target_enrollment_id) VALUES ($o,$s,$e,$d,$t);",
                            ("$o", S(operationId)), ("$s", S(item.Request.Source.StudentId)), ("$e", S(item.Request.Source.Id)), ("$d", (int)item.Request.Decision),
                            ("$t", target.HasValue ? (object)S(target.Value) : DBNull.Value));
                    }
                    _sm.AuditInRun(tx, AuditKinds.PromotionCommit, actor, S(operationId), "success",
                        string.Format(CultureInfo.InvariantCulture, "items {0} created {1} existing {2} without-target {3}", plan.Items.Count, result.Created, result.AlreadyApplied, result.WithoutTarget));
                    return result;
                });
            }
            catch (SchoolException e) { return new PromotionCommitResult { Error = e.Code }; }
            catch (SqliteException e) when (e.SqliteErrorCode == 19) { return new PromotionCommitResult { Error = MapConstraint(e.Message) }; }
        }

        private sealed class PlanResult
        {
            public IReadOnlyList<PromotionItem> Items;
            public PromotionPreview Preview;
        }

        private PlanResult Plan(SqliteConnection c, SqliteTransaction tx, Guid sourceYearId, Guid targetYearId, IList<PromotionRequestInput> requests)
        {
            if (requests == null || requests.Count == 0) throw new SchoolException(SchoolErrors.PromotionEmpty);
            var source = Year(c, tx, sourceYearId);
            var target = Year(c, tx, targetYearId);
            var domainRequests = new List<PromotionRequest>();
            var names = new Dictionary<Guid, string>();
            foreach (var q in requests)
            {
                var e = LoadEnrollment(c, tx, q.SourceEnrollmentId) ?? throw new SchoolException(SchoolErrors.PromotionSource);
                if (e.Removed || e.StudentDeleted) throw new SchoolException(SchoolErrors.PromotionSource);
                names[e.Enrollment.Id] = e.Enrollment.Snapshot.StudentName;
                domainRequests.Add(new PromotionRequest(e.Enrollment, q.Decision, q.TargetClassId));
            }
            var classes = Query(c, tx, "SELECT id, academic_year_id, grade, code, name, teacher_name FROM classroom WHERE academic_year_id=$y;",
                r => new Classroom(G(r.GetString(0)), G(r.GetString(1)), new GradeLevel(r.GetInt32(2)), r.GetString(3), r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5)),
                ("$y", S(targetYearId)));
            var existing = new List<Enrollment>();
            foreach (var q in domainRequests)
            {
                var id = One(c, tx, "SELECT id FROM enrollment WHERE student_id=$s AND academic_year_id=$y;", ("$s", S(q.Source.StudentId)), ("$y", S(targetYearId)));
                if (id != null) existing.Add(LoadEnrollment(c, tx, G(id)).Enrollment);
            }
            var plan = PromotionPlanner.Plan(source, target, domainRequests, classes, existing, Guid.NewGuid);
            var byClass = classes.ToDictionary(k => k.Id);
            var items = plan.Items.Select(i => new PromotionPreviewItem
            {
                StudentId = i.Request.Source.StudentId, SourceEnrollmentId = i.Request.Source.Id, StudentName = names[i.Request.Source.Id],
                SourceGrade = i.Request.Source.Grade.Value, Decision = i.Request.Decision, Outcome = i.Outcome, ConflictCode = i.ConflictCode,
                TargetGrade = i.Target?.Grade.Value, TargetClassName = i.Target != null && byClass.TryGetValue(i.Target.ClassroomId, out var k) ? k.Name : null,
            }).ToList();
            return new PlanResult { Items = plan.Items, Preview = new PromotionPreview { Items = items, HasConflicts = plan.HasConflicts } };
        }

        private sealed class LoadedEnrollment { public Enrollment Enrollment; public bool Removed; public bool StudentDeleted; }

        private static LoadedEnrollment LoadEnrollment(SqliteConnection c, SqliteTransaction tx, Guid id) =>
            QueryOne(c, tx, "SELECT e.id, e.student_id, e.school_id, e.academic_year_id, e.grade, e.classroom_id, e.status, e.snapshot_student_name, e.snapshot_classroom, " +
                            "e.snapshot_teacher, e.snapshot_school_title, e.removed_utc, s.deleted_utc FROM enrollment e JOIN student s ON s.id = e.student_id WHERE e.id=$i;",
                r => new LoadedEnrollment
                {
                    Enrollment = new Enrollment(G(r.GetString(0)), G(r.GetString(1)), G(r.GetString(2)), G(r.GetString(3)), new GradeLevel(r.GetInt32(4)), G(r.GetString(5)),
                        (EnrollmentStatus)r.GetInt32(6), new EnrollmentSnapshot(r.GetString(7), r.GetString(8), r.IsDBNull(9) ? null : r.GetString(9), r.GetString(10))),
                    Removed = !r.IsDBNull(11), StudentDeleted = !r.IsDBNull(12),
                }, ("$i", S(id)));

        /// <summary>Creates the planned target enrollment with copied defaults marked pending (never confirmed facts of the new year).</summary>
        private void CopyEnrollment(SqliteConnection c, SqliteTransaction tx, Guid sourceId, Enrollment target)
        {
            var src = QueryOne(c, tx, "SELECT e.priority_option_id, e.follow_up_guardian, p.retired FROM enrollment e LEFT JOIN priority_option p ON p.id = e.priority_option_id WHERE e.id=$i;",
                r => new { Priority = r.IsDBNull(0) || (!r.IsDBNull(2) && r.GetInt64(2) == 1) ? null : r.GetString(0), FollowUp = r.IsDBNull(1) ? (int?)null : r.GetInt32(1) },
                ("$i", S(sourceId)));
            int guardians = Count(c, tx, "SELECT count(*) FROM enrollment_guardian WHERE enrollment_id=$i;", ("$i", S(sourceId)));
            bool pending = src.Priority != null || src.FollowUp.HasValue || guardians > 0;
            Exec(c, tx, "INSERT INTO enrollment(id, student_id, school_id, academic_year_id, grade, classroom_id, status, snapshot_student_name, snapshot_classroom, snapshot_teacher, " +
                        "snapshot_school_title, promotion_operation_id, created_utc, target_group, priority_option_id, follow_up_guardian, defaults_pending) " +
                        "VALUES ($i,$s,$sc,$y,$g,$k,$st,(SELECT full_name FROM student WHERE id=$s),$cn,$tn,$title,NULL,$t,2,$p,$f,$pend);",
                ("$i", S(target.Id)), ("$s", S(target.StudentId)), ("$sc", S(target.SchoolId)), ("$y", S(target.AcademicYearId)), ("$g", target.Grade.Value),
                ("$k", S(target.ClassroomId)), ("$st", (int)target.Status), ("$cn", target.Snapshot.ClassroomName),
                ("$tn", (object)target.Snapshot.TeacherName ?? DBNull.Value), ("$title", SchoolTitle()), ("$t", Now()),
                ("$p", (object)src.Priority ?? DBNull.Value), ("$f", (object)src.FollowUp ?? DBNull.Value), ("$pend", pending ? 1 : 0));
            Exec(c, tx, "INSERT INTO enrollment_guardian(enrollment_id, relation, name, education, occupation, mobile) " +
                        "SELECT $t, relation, name, education, occupation, mobile FROM enrollment_guardian WHERE enrollment_id=$s;", ("$t", S(target.Id)), ("$s", S(sourceId)));
        }

        // ------------------------------------------------------------------ helpers

        private sealed class ValidIdentity { public string First, Family, Full, Father, Nid; public bool AckInvalid; }

        /// <summary>Only an account that may edit identities can accept an invalid check digit; the flag is never implied.</summary>
        private bool AckAllowed(SessionToken token, StudentInput s) =>
            s.AcknowledgeInvalidCheckDigit && (_sm.IsAuthorized(token, Permissions.StudentEdit) || _sm.IsAuthorized(token, Permissions.StudentCreate));

        private ValidIdentity ValidateIdentity(SqliteConnection c, SqliteTransaction tx, StudentInput s, Guid? self, bool ack, bool canRestore)
        {
            var v = new ValidIdentity
            {
                First = Name(s.FirstName, 75, SchoolErrors.FirstNameRequired),
                Family = Name(s.FamilyName, 75, SchoolErrors.FamilyNameRequired),
                Father = OptionalText(s.FatherName, 150, SchoolErrors.FatherName),
            };
            v.Full = v.First + " " + v.Family;
            if (s.KeepNationalId && self.HasValue)
            {
                v.Nid = One(c, tx, "SELECT national_id FROM student WHERE id=$i;", ("$i", S(self.Value)));
                return v;
            }
            var raw = s.NationalId?.Trim();
            if (s.NationalIdUnknown || string.IsNullOrEmpty(raw)) { if (!s.NationalIdUnknown) throw new SchoolException(SchoolErrors.NationalIdFormat); return v; }
            if (!NationalId.TryParse(raw, out var nid)) throw new SchoolException(SchoolErrors.NationalIdFormat);
            v.Nid = nid.Digits;
            if (!nid.HasValidCheckDigit)
            {
                if (!ack) { if (self == null) throw new SchoolException(SchoolErrors.NationalIdChecksum); }
                else v.AckInvalid = true;
            }
            // Duplicate known IDs within the school, deleted records included. Never merged; an authorized user may restore.
            var dup = QueryOne(c, tx, "SELECT id, deleted_utc FROM student WHERE national_id=$n AND ($self IS NULL OR id <> $self);",
                r => new { Id = G(r.GetString(0)), Deleted = !r.IsDBNull(1) }, ("$n", v.Nid), ("$self", self.HasValue ? (object)S(self.Value) : DBNull.Value));
            if (dup != null)
                throw dup.Deleted ? new SchoolException(SchoolErrors.NationalIdDuplicateDeleted, canRestore ? dup.Id : Guid.Empty)
                                  : new SchoolException(SchoolErrors.NationalIdDuplicate, dup.Id);
            return v;
        }

        private Guid InsertEnrollment(SqliteConnection c, SqliteTransaction tx, Guid actor, Guid studentId, string studentName, EnrollmentInput input, Guid? promotionOp)
        {
            var k = ClassRow(c, tx, input.ClassId);
            if (input.YearId != Guid.Empty && k.Year != input.YearId) throw new SchoolException(SchoolErrors.ClassWrongYear);
            bool correction = EnsureWritable(c, tx, k.Year);
            if (Count(c, tx, "SELECT count(*) FROM enrollment WHERE student_id=$s AND academic_year_id=$y;", ("$s", S(studentId)), ("$y", S(k.Year))) != 0)
                throw new SchoolException(SchoolErrors.EnrollmentExists);
            var id = Guid.NewGuid();
            var notes = OptionalText(input.Notes, 2000, SchoolErrors.NotesTooLong);
            Exec(c, tx, "INSERT INTO enrollment(id, student_id, school_id, academic_year_id, grade, classroom_id, status, snapshot_student_name, snapshot_classroom, snapshot_teacher, " +
                        "snapshot_school_title, promotion_operation_id, created_utc, target_group, follow_up_guardian, notes) VALUES ($i,$s,$sc,$y,$g,$k,0,$sn,$cn,$tn,$title,$op,$t,2,$f,$n);",
                ("$i", S(id)), ("$s", S(studentId)), ("$sc", S(SchoolId(c, tx))), ("$y", S(k.Year)), ("$g", k.Grade), ("$k", S(input.ClassId)), ("$sn", studentName),
                ("$cn", k.Name), ("$tn", (object)k.Teacher ?? DBNull.Value), ("$title", SchoolTitle()), ("$op", promotionOp.HasValue ? (object)S(promotionOp.Value) : DBNull.Value),
                ("$t", Now()), ("$f", input.FollowUpGuardian.HasValue ? (object)(int)input.FollowUpGuardian.Value : DBNull.Value), ("$n", (object)notes ?? DBNull.Value));
            if (input.SetSensitive) SetSensitive(c, tx, id, input);
            ReplaceGuardians(c, tx, id, input.Guardians);
            if (correction) _sm.AuditInRun(tx, AuditKinds.YearCorrection, actor, S(id), "success", "write enrollment-created");
            return id;
        }

        private static void SetSensitive(SqliteConnection c, SqliteTransaction tx, Guid enrollmentId, EnrollmentInput input)
        {
            if (input.PriorityId.HasValue && Count(c, tx, "SELECT count(*) FROM priority_option WHERE id=$p AND retired=0;", ("$p", S(input.PriorityId.Value))) != 1)
                throw new SchoolException(SchoolErrors.PriorityInvalid);
            Exec(c, tx, "UPDATE enrollment SET target_group=$g, priority_option_id=$p WHERE id=$i;",
                ("$g", (int)input.TargetGroup), ("$p", input.PriorityId.HasValue ? (object)S(input.PriorityId.Value) : DBNull.Value), ("$i", S(enrollmentId)));
        }

        private static void ReplaceGuardians(SqliteConnection c, SqliteTransaction tx, Guid enrollmentId, IList<GuardianInput> guardians)
        {
            var list = guardians ?? new List<GuardianInput>();
            if (list.GroupBy(g => g.Relation).Any(g => g.Count() > 1) || list.Any(g => !Enum.IsDefined(typeof(GuardianRelation), g.Relation))) throw new SchoolException(SchoolErrors.GuardianInput);
            Exec(c, tx, "DELETE FROM enrollment_guardian WHERE enrollment_id=$e;", ("$e", S(enrollmentId)));
            foreach (var g in list)
            {
                var name = g.Relation == GuardianRelation.Father ? null : OptionalText(g.Name, 150, SchoolErrors.GuardianInput);
                if (g.Relation == GuardianRelation.Father && !string.IsNullOrWhiteSpace(g.Name)) throw new SchoolException(SchoolErrors.GuardianInput);
                var edu = OptionalText(g.Education, 100, SchoolErrors.GuardianInput);
                var job = OptionalText(g.Occupation, 100, SchoolErrors.GuardianInput);
                var mobile = Mobile(g.Mobile);
                if (name == null && edu == null && job == null && mobile == null) continue; // nothing to store; every field is optional
                Exec(c, tx, "INSERT INTO enrollment_guardian(enrollment_id, relation, name, education, occupation, mobile) VALUES ($e,$r,$n,$ed,$o,$m);",
                    ("$e", S(enrollmentId)), ("$r", (int)g.Relation), ("$n", (object)name ?? DBNull.Value), ("$ed", (object)edu ?? DBNull.Value),
                    ("$o", (object)job ?? DBNull.Value), ("$m", (object)mobile ?? DBNull.Value));
            }
        }

        private static string Mobile(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var sb = new StringBuilder();
            foreach (var ch in text)
            {
                if (ch == ' ' || ch == '-' || ch == '‌') continue;
                int d = NationalId.DigitValue(ch);
                if (d < 0) throw new SchoolException(SchoolErrors.GuardianMobile);
                sb.Append((char)('0' + d));
            }
            if (sb.Length < 4 || sb.Length > 15) throw new SchoolException(SchoolErrors.GuardianMobile);
            return sb.ToString();
        }

        /// <summary>
        /// Closed years are written only during this session's open Owner correction of exactly that year (the triggers
        /// additionally require the open correction row). Returns true when the write happens under a correction.
        /// </summary>
        private bool EnsureWritable(SqliteConnection c, SqliteTransaction tx, Guid yearId)
        {
            var y = Year(c, tx, yearId);
            if (y.IsWritable) return false;
            if (!_sm.HasCorrectionFor(yearId)) throw new SchoolException(SchoolErrors.YearClosed);
            return true;
        }

        private sealed class ClassData { public Guid Year; public int Grade; public string Name; public string Teacher; }

        private static ClassData ClassRow(SqliteConnection c, SqliteTransaction tx, Guid classId) =>
            QueryOne(c, tx, "SELECT academic_year_id, grade, name, teacher_name FROM classroom WHERE id=$i;",
                r => new ClassData { Year = G(r.GetString(0)), Grade = r.GetInt32(1), Name = r.GetString(2), Teacher = r.IsDBNull(3) ? null : r.GetString(3) }, ("$i", S(classId)))
            ?? throw new SchoolException(SchoolErrors.ClassInput);

        private static string Mask(string digits) => digits.Length == 10 ? "********" + digits.Substring(8) : "**********";

        private static string LikeEscape(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
    }
}
