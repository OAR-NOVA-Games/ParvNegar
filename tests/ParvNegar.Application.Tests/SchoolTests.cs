using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using ParvNegar.Application.School;
using ParvNegar.Application.Security;
using ParvNegar.Domain;
using ParvNegar.Storage;
using ParvNegar.Tests.Shared;
using Xunit;

namespace ParvNegar.Application.Tests
{
    internal sealed class FixedProfile : ISchoolProfileSource
    {
        public static readonly Guid SchoolId = new Guid("5a1d0c3e-0000-4000-8000-000000000001");
        public SchoolProfile Load() => new SchoolProfile(SchoolId, "مدرسه آزمایشی", Fixtures.SchoolTitle, null);
    }

    /// <summary>Synthetic school data for Phase 3B tests. Names are invented; national IDs come from <see cref="Fixtures"/>.</summary>
    internal sealed class Sch
    {
        public readonly Harness H;
        public readonly SchoolService Svc;
        public Guid Year, Class1, Class2, Class1b;

        public Sch(Harness h) { H = h; Svc = new SchoolService(h.Sm, new FixedProfile(), h.Clock); }

        public SessionToken T => H.Sm.Token;

        /// <summary>An active 1405 year with classes for grades 1 and 2.</summary>
        public Sch Seed()
        {
            Year = Ok(Svc.CreateYear(T, 1405));
            Ok(Svc.ActivateYear(T, Year));
            var teacher = Ok(Svc.AddTeacher(T, "آموزگار آزمايشي")); // Arabic Yeh on input
            Class1 = Ok(Svc.CreateClass(T, Year, 1, "101", "اول الف", teacher));
            Class1b = Ok(Svc.CreateClass(T, Year, 1, "102", "اول ب", null));
            Class2 = Ok(Svc.CreateClass(T, Year, 2, "201", "دوم الف", null));
            return this;
        }

        public static Guid Ok(SchoolResult r) { Assert.True(r.Ok, r.Error); return r.Id; }

        public static StudentInput Person(string first, string family, string nid = null, bool ack = false) => new StudentInput
        {
            FirstName = first, FamilyName = family, FatherName = "پدر " + first, NationalId = nid, NationalIdUnknown = nid == null, AcknowledgeInvalidCheckDigit = ack,
        };

        public EnrollmentInput In(Guid cls, Guid? year = null) => new EnrollmentInput { YearId = year ?? Year, ClassId = cls };

        public Guid Add(string first, string family, Guid cls, string nid = null) => Ok(Svc.CreateStudent(T, Person(first, family, nid, nid != null), In(cls)));

        public Guid EnrollmentOf(Guid student, Guid year) => Svc.GetStudent(T, student).Enrollments.Single(e => e.YearId == year).Id;

        public string Sql1(string sql) => H.Sm.Run(T, Permissions.StudentView, (c, tx, a) => Convert.ToString(new SqliteCommand(sql, c, tx).ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture));

        /// <summary>A direct write that bypasses the services (persistence-boundary checks).</summary>
        public string RawWrite(string sql, params (string, object)[] p)
        {
            try
            {
                H.Sm.Run(T, Permissions.StudentEdit, (c, tx, a) => AccountStore.Exec(c, tx, sql, p));
                return null;
            }
            catch (SqliteException e) { return e.Message; }
        }
    }

    public class SchoolTests
    {
        public SchoolTests() { TestEnvironment.AssertExpectedArchitecture(); }

        // ------------------------------------------------------------------ identity and required fields

        [Fact]
        public void Required_fields_are_first_name_family_name_and_a_class_of_the_year()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                Assert.Equal(SchoolErrors.FirstNameRequired, s.Svc.CreateStudent(s.T, Sch.Person("  ", "رضایی"), s.In(s.Class1)).Error);
                Assert.Equal(SchoolErrors.FamilyNameRequired, s.Svc.CreateStudent(s.T, Sch.Person("علی", ""), s.In(s.Class1)).Error);
                Assert.Equal(SchoolErrors.ClassInput, s.Svc.CreateStudent(s.T, Sch.Person("علی", "رضایی"), s.In(Guid.NewGuid())).Error);
                var other = Sch.Ok(s.Svc.CreateYear(s.T, 1406));
                Assert.Equal(SchoolErrors.ClassWrongYear, s.Svc.CreateStudent(s.T, Sch.Person("علی", "رضایی"), s.In(s.Class1, other)).Error);
                // Guardian, parents, photo, national ID and sensitive values are optional.
                var id = Sch.Ok(s.Svc.CreateStudent(s.T, Sch.Person("علی", "رضایی"), new EnrollmentInput { YearId = s.Year, ClassId = s.Class1 }));
                var d = s.Svc.GetStudent(s.T, id);
                Assert.Equal("علی رضایی", d.FullName);
                Assert.True(d.NationalIdUnknown);
                var e = d.Enrollments.Single();
                Assert.Equal(1, e.Grade);
                Assert.Equal(Fixtures.SchoolTitle, e.SnapshotSchoolTitle); // byte for byte
                Assert.Equal("آموزگار آزمایشی", e.TeacherName);           // Arabic Yeh normalized to Persian Yeh
                Assert.Equal("0", s.Sql1("SELECT count(*) FROM school_profile WHERE home_title <> '" + Fixtures.SchoolTitle + "';"));
            }
        }

        [Fact]
        public void Names_are_normalized_to_Persian_letters_and_searchable_with_either_form()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                var id = Sch.Ok(s.Svc.CreateStudent(s.T, Sch.Person("  كيان ", "  مهدوي  "), s.In(s.Class1)));
                Assert.Equal("کیان مهدوی", s.Svc.GetStudent(s.T, id).FullName);
                Assert.Single(s.Svc.Search(s.T, new StudentQuery { Text = "كيان" }).Items);   // Arabic Kaf/Yeh query
                Assert.Single(s.Svc.Search(s.T, new StudentQuery { Text = "مهدوی" }).Items);  // Persian
                Assert.Empty(s.Svc.Search(s.T, new StudentQuery { Text = "%" }).Items);       // LIKE wildcards are literal
            }
        }

        // ------------------------------------------------------------------ national ID

        [Fact]
        public void National_id_needs_ten_digits_and_an_invalid_check_digit_needs_an_explicit_acknowledgement()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                var bad = Fixtures.InvalidCheckDigitNationalId(4711);
                Assert.Equal(SchoolErrors.NationalIdFormat, s.Svc.CreateStudent(s.T, new StudentInput { FirstName = "الف", FamilyName = "ب", NationalId = "12345" }, s.In(s.Class1)).Error);
                Assert.Equal(SchoolErrors.NationalIdFormat, s.Svc.CreateStudent(s.T, new StudentInput { FirstName = "الف", FamilyName = "ب", NationalId = "" }, s.In(s.Class1)).Error);
                Assert.Equal(SchoolErrors.NationalIdChecksum, s.Svc.CreateStudent(s.T, Sch.Person("الف", "ب", bad, ack: false), s.In(s.Class1)).Error);
                Assert.Equal("0", s.Sql1("SELECT count(*) FROM student;")); // nothing written
                // Persian digits are normalized; leading zeros survive.
                var id = Sch.Ok(s.Svc.CreateStudent(s.T, Sch.Person("الف", "ب", Fixtures.ToPersianDigits(bad), ack: true), s.In(s.Class1)));
                var d = s.Svc.GetStudent(s.T, id);
                Assert.Equal(bad, d.NationalIdDisplay); // the Owner holds student.identifier.view
                Assert.True(d.CheckDigitInvalid);
                Assert.True(d.CheckDigitAcknowledged);
                var lead = Fixtures.InvalidCheckDigitNationalId(12);
                Assert.StartsWith("0000000", lead);
                var id2 = Sch.Ok(s.Svc.CreateStudent(s.T, Sch.Person("ج", "د", lead, ack: true), s.In(s.Class1)));
                Assert.Equal(lead, s.Svc.GetStudent(s.T, id2).NationalIdDisplay);
                // A valid check digit needs no acknowledgement.
                var id3 = Sch.Ok(s.Svc.CreateStudent(s.T, Sch.Person("ه", "و", Fixtures.RepeatedDigitsNationalId, ack: false), s.In(s.Class1)));
                Assert.False(s.Svc.GetStudent(s.T, id3).CheckDigitInvalid);
                // Changing to another invalid ID needs a new acknowledgement; the same ID keeps the earlier one.
                Assert.True(s.Svc.UpdateStudent(s.T, id, Sch.Person("الف", "ب تغییر", bad, ack: false)).Ok);
                Assert.Equal(SchoolErrors.NationalIdChecksum, s.Svc.UpdateStudent(s.T, id, Sch.Person("الف", "ب", Fixtures.InvalidCheckDigitNationalId(4712), ack: false)).Error);
            }
        }

        [Fact]
        public void Duplicate_known_ids_are_refused_including_deleted_records_and_unknown_ids_never_collide()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                var nid = Fixtures.InvalidCheckDigitNationalId(901);
                var a = s.Add("نام", "یک", s.Class1, nid);
                var dup = s.Svc.CreateStudent(s.T, Sch.Person("نام", "دو", nid, ack: true), s.In(s.Class1));
                Assert.Equal(SchoolErrors.NationalIdDuplicate, dup.Error);
                Assert.Equal(a, dup.Id);
                // Same names never merge or block: identity is never inferred from names.
                s.Add("نام", "یک", s.Class1);
                s.Add("نام", "یک", s.Class1);
                // Deleted records still own their ID; an authorized user is offered the restore.
                Assert.True(s.Svc.RemoveEnrollment(s.T, s.EnrollmentOf(a, s.Year)).Ok);
                Assert.True(s.Svc.DeleteStudent(s.T, a).Ok);
                var again = s.Svc.CreateStudent(s.T, Sch.Person("نام", "سه", nid, ack: true), s.In(s.Class1));
                Assert.Equal(SchoolErrors.NationalIdDuplicateDeleted, again.Error);
                Assert.Equal(a, again.Id);
                Assert.True(s.Svc.RestoreStudent(s.T, a).Ok);
                Assert.Equal(3, s.Svc.Search(s.T, new StudentQuery()).Total);
            }
        }

        // ------------------------------------------------------------------ sensitive data and permissions

        [Fact]
        public void Sensitive_values_and_full_ids_need_their_own_permissions_and_existing_delegates_gain_nothing()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                var prio = Sch.Ok(s.Svc.AddPriority(s.T, "مقدار آزمایشی یک"));
                var nid = Fixtures.InvalidCheckDigitNationalId(55);
                var id = Sch.Ok(s.Svc.CreateStudent(s.T, Sch.Person("دانا", "آزمون", nid, true),
                    new EnrollmentInput { YearId = s.Year, ClassId = s.Class1, SetSensitive = true, TargetGroup = TargetGroupState.Yes, PriorityId = prio }));
                // The Owner may opt in; default lists never carry the sensitive columns.
                Assert.Null(s.Svc.Search(s.T, new StudentQuery()).Items.Single().TargetGroup);
                var withSensitive = s.Svc.Search(s.T, new StudentQuery { IncludeSensitive = true }).Items.Single();
                Assert.Equal(TargetGroupState.Yes, withSensitive.TargetGroup);
                Assert.Equal("مقدار آزمایشی یک", withSensitive.Priority);

                // A delegate created before Phase 3B permissions existed keeps exactly the grants given.
                SecurityFlowTestsAccess.AddSignedInDelegate(h, Permissions.StudentView, Permissions.StudentCreate, Permissions.StudentEdit);
                var d = s.Svc.GetStudent(s.T, id);
                Assert.Equal("********" + nid.Substring(8), d.NationalIdDisplay);
                Assert.False(d.NationalIdFullyVisible);
                Assert.Null(d.Enrollments.Single().TargetGroup);
                Assert.Null(d.Enrollments.Single().Priority);
                var row = s.Svc.Search(s.T, new StudentQuery { IncludeSensitive = true }).Items.Single();
                Assert.Null(row.TargetGroup);
                Assert.Null(row.Priority);
                Assert.Equal("********" + nid.Substring(8), row.NationalIdDisplay);
                // Searching by the exact ID still works (result masked).
                Assert.Single(s.Svc.Search(s.T, new StudentQuery { Text = nid }).Items);
                Assert.Throws<UnauthorizedOperationException>(() => s.Svc.CreateStudent(s.T, Sch.Person("ب", "پ"),
                    new EnrollmentInput { YearId = s.Year, ClassId = s.Class1, SetSensitive = true, TargetGroup = TargetGroupState.No }));
                Assert.Throws<UnauthorizedOperationException>(() => s.Svc.UpdateEnrollment(s.T, s.EnrollmentOf(id, s.Year),
                    new EnrollmentInput { YearId = s.Year, ClassId = s.Class1, SetSensitive = true, TargetGroup = TargetGroupState.No }));
                Assert.Throws<UnauthorizedOperationException>(() => s.Svc.ListPriorities(s.T));
                Assert.Throws<UnauthorizedOperationException>(() => s.Svc.AddPriority(s.T, "x"));
                Assert.Throws<UnauthorizedOperationException>(() => s.Svc.AddPeriod(s.T, s.Year, "x", AcademicCalendar.StartDate(1405), AcademicCalendar.StartDate(1405)));
                Assert.Throws<UnauthorizedOperationException>(() => s.Svc.DeleteStudent(s.T, id));
                Assert.Throws<UnauthorizedOperationException>(() => s.Svc.CreateYear(s.T, 1407));
                Assert.Throws<UnauthorizedOperationException>(() => s.Svc.CommitPromotion(s.T, Guid.NewGuid(), s.Year, s.Year, new List<PromotionRequestInput>()));
                // A masked ID can be kept while names change; it is never resent or revealed.
                Assert.True(s.Svc.UpdateStudent(s.T, id, new StudentInput { FirstName = "دانا", FamilyName = "تازه", KeepNationalId = true }).Ok);
                Assert.Equal("1", s.Sql1("SELECT count(*) FROM student WHERE national_id='" + nid + "' AND family_name='تازه';"));
                // Editing non-sensitive facts keeps the sensitive values.
                Assert.True(s.Svc.UpdateEnrollment(s.T, s.EnrollmentOf(id, s.Year), new EnrollmentInput { YearId = s.Year, ClassId = s.Class1b, Notes = "یادداشت" }).Ok);
                Assert.Equal("1", s.Sql1("SELECT target_group FROM enrollment;"));
                Assert.Equal(new[] { Permissions.StudentCreate, Permissions.StudentEdit, Permissions.StudentView }, h.Sm.EffectivePermissions().OrderBy(x => x, StringComparer.Ordinal).ToArray());
            }
        }

        [Fact]
        public void Restricted_states_and_missing_sessions_never_reach_school_data()
        {
            using (var h = new Harness().Setup(confirmRecovery: false))
            {
                var s = new Sch(h);
                Assert.Throws<UnauthorizedOperationException>(() => s.Svc.CreateYear(s.T, 1405)); // recovery key not yet confirmed
                h.Sm.Lock(LockReason.Logout);
                Assert.Throws<SessionExpiredException>(() => s.Svc.ListYears(null));
            }
        }

        // ------------------------------------------------------------------ academic years and closure

        [Fact]
        public void Years_move_draft_active_closed_with_one_active_year_and_no_reopen()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                var next = Sch.Ok(s.Svc.CreateYear(s.T, 1406));
                Assert.Equal(SchoolErrors.YearExists, s.Svc.CreateYear(s.T, 1406).Error);
                Assert.Equal(SchoolErrors.SingleActiveYear, s.Svc.ActivateYear(s.T, next).Error);
                Assert.Equal(SchoolErrors.InvalidTransition, s.Svc.CloseYear(s.T, next).Error); // a draft cannot close
                Assert.True(s.Svc.CloseYear(s.T, s.Year).Ok);
                Assert.True(s.Svc.ActivateYear(s.T, next).Ok);
                Assert.Equal(SchoolErrors.InvalidTransition, s.Svc.ActivateYear(s.T, s.Year).Error);
                var y = s.Svc.ListYears(s.T).Single(x => x.Id == s.Year);
                Assert.Equal(AcademicYearState.Closed, y.State);
                Assert.Equal(new DateTime(2026, 9, 23), y.StartDate); // 1 Mehr 1405
                // The persistence boundary refuses a reopen even without the services.
                Assert.Contains("year_closed_or_invalid_transition", s.RawWrite("UPDATE academic_year SET state=1 WHERE id=$i;", ("$i", s.Year.ToString("D"))));
                Assert.Contains("year_not_draft", s.RawWrite("DELETE FROM academic_year WHERE id=$i;", ("$i", s.Year.ToString("D"))));
            }
        }

        [Fact]
        public void A_closed_year_is_read_only_in_services_and_at_the_persistence_boundary()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                var st = s.Add("بسته", "سال", s.Class1);
                var e = s.EnrollmentOf(st, s.Year);
                Assert.True(s.Svc.CloseYear(s.T, s.Year).Ok);
                Assert.Equal(SchoolErrors.YearClosed, s.Svc.UpdateEnrollment(s.T, e, new EnrollmentInput { ClassId = s.Class1, Notes = "x" }).Error);
                Assert.Equal(SchoolErrors.YearClosed, s.Svc.RemoveEnrollment(s.T, e).Error);
                Assert.Equal(SchoolErrors.YearClosed, s.Svc.CreateClass(s.T, s.Year, 3, "301", "سوم", null).Error);
                Assert.Equal(SchoolErrors.YearClosed, s.Svc.UpdateClass(s.T, s.Class1, "101", "نام جدید", null).Error);
                Assert.Equal(SchoolErrors.YearClosed, s.Svc.AddSubject(s.T, s.Year, 1, "درس", true).Error);
                Assert.Equal(SchoolErrors.YearClosed, s.Svc.CreateStudent(s.T, Sch.Person("تازه", "وارد"), s.In(s.Class1)).Error);
                Assert.Contains("year_closed", s.RawWrite("UPDATE enrollment SET notes='x' WHERE id=$i;", ("$i", e.ToString("D"))));
                Assert.Contains("year_closed", s.RawWrite("UPDATE classroom SET name='x' WHERE id=$i;", ("$i", s.Class1.ToString("D"))));
                Assert.Contains("year_closed", s.RawWrite("INSERT INTO enrollment_guardian(enrollment_id, relation, education) VALUES ($i, 2, 'x');", ("$i", e.ToString("D"))));
                Assert.Contains("soft_delete_only", s.RawWrite("DELETE FROM enrollment WHERE id=$i;", ("$i", e.ToString("D"))));
                Assert.Contains("soft_delete_only", s.RawWrite("DELETE FROM student WHERE id=$i;", ("$i", st.ToString("D"))));
                // Identity stays editable: names are not year data; history uses the snapshot.
                Assert.True(s.Svc.UpdateStudent(s.T, st, Sch.Person("بسته", "نام تازه")).Ok);
                Assert.Equal("بسته سال", s.Svc.GetStudent(s.T, st).Enrollments.Single().SnapshotStudentName);
            }
        }

        // ------------------------------------------------------------------ scoped correction

        [Fact]
        public void Owner_correction_needs_fresh_reauthentication_a_reason_and_ends_on_expiry()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                var st = s.Add("اصلاح", "شونده", s.Class1);
                var e = s.EnrollmentOf(st, s.Year);
                Assert.True(s.Svc.CloseYear(s.T, s.Year).Ok);
                Assert.Equal(YearCorrectionResult.InvalidTicket, h.Sm.BeginYearCorrection(s.T, null, s.Year, "اصلاح نام کلاس"));
                Assert.Equal(YearCorrectionResult.InvalidTicket, h.Sm.BeginYearCorrection(s.T, Gen.Ticket(h, SecurityIntent.Rotation), s.Year, "اصلاح نام کلاس"));
                Assert.Equal(YearCorrectionResult.ReasonRequired, h.Sm.BeginYearCorrection(s.T, Gen.Ticket(h, SecurityIntent.YearCorrection), s.Year, " "));
                var stale = Gen.Ticket(h, SecurityIntent.YearCorrection);
                h.Clock.Advance(SessionManager.ReauthenticationWindow + TimeSpan.FromSeconds(1));
                Assert.Equal(YearCorrectionResult.InvalidTicket, h.Sm.BeginYearCorrection(s.T, stale, s.Year, "اصلاح یادداشت"));
                Assert.Equal(YearCorrectionResult.Success, h.Sm.BeginYearCorrection(s.T, Gen.Ticket(h, SecurityIntent.YearCorrection), s.Year, "اصلاح یادداشت"));
                Assert.Equal(s.Year, h.Sm.ActiveCorrectionYear(s.T));
                Assert.True(s.Svc.UpdateEnrollment(s.T, e, new EnrollmentInput { ClassId = s.Class1, Notes = "اصلاح شده" }).Ok);
                Assert.Equal("2", s.Sql1("SELECT state FROM academic_year WHERE id='" + s.Year.ToString("D") + "';")); // still closed
                // Catalogs of a closed year stay immutable even during a correction.
                Assert.Equal(SchoolErrors.YearClosed, s.Svc.UpdateClass(s.T, s.Class1, "101", "نام دیگر", null).Error);
                // 30 minutes later the correction has ended; no second active year exists.
                h.Clock.Advance(TimeSpan.FromMinutes(14));
                Assert.True(s.Svc.UpdateEnrollment(s.T, e, new EnrollmentInput { ClassId = s.Class1, Notes = "دوم" }).Ok);
                h.Clock.Advance(TimeSpan.FromMinutes(14));
                Assert.True(s.Svc.UpdateEnrollment(s.T, e, new EnrollmentInput { ClassId = s.Class1, Notes = "سوم" }).Ok);
                h.Clock.Advance(TimeSpan.FromMinutes(3));
                Assert.Equal(SchoolErrors.YearClosed, s.Svc.UpdateEnrollment(s.T, e, new EnrollmentInput { ClassId = s.Class1, Notes = "پس از پایان" }).Error);
                Assert.Null(h.Sm.ActiveCorrectionYear(s.T));
                Assert.Equal("expired", s.Sql1("SELECT end_reason FROM year_correction;"));
                Assert.Contains("year_closed", s.RawWrite("UPDATE enrollment SET notes='x' WHERE id=$i;", ("$i", e.ToString("D"))));
                var audit = h.Sm.ReadAudit(s.T, 200);
                Assert.Contains(audit, a => a.Kind == AuditKinds.YearCorrection && a.Outcome == "opened");
                Assert.Equal(3, audit.Count(a => a.Kind == AuditKinds.YearCorrection && a.Detail != null && a.Detail.StartsWith("write", StringComparison.Ordinal)));
                Assert.DoesNotContain(audit, a => (a.Detail ?? "").Contains("اصلاح"));
            }
        }

        [Fact]
        public void A_delegate_cannot_open_a_correction_and_lock_logout_and_restart_end_it()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                Assert.True(s.Svc.CloseYear(s.T, s.Year).Ok);
                Assert.Equal(YearCorrectionResult.Success, h.Sm.BeginYearCorrection(s.T, Gen.Ticket(h, SecurityIntent.YearCorrection), s.Year, "دلیل آزمایشی"));
                h.Sm.Lock(LockReason.Explicit);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Null(h.Sm.ActiveCorrectionYear(s.T));
                Assert.Equal("lock", s.Sql1("SELECT end_reason FROM year_correction;"));

                // A crash leaves the row open (a graceful exit closes it): simulate it with a direct insert, then restart.
                var crashed = Guid.NewGuid().ToString("D");
                Assert.Null(s.RawWrite("INSERT INTO year_correction(id, academic_year_id, granted_to, reason, started_utc, expires_utc) " +
                                       "SELECT $i, $y, id, 'crash', 't', 't' FROM account WHERE role = 1;", ("$i", crashed), ("$y", s.Year.ToString("D"))));
                h.Restart();
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                var s2 = new Sch(h) { Year = s.Year };
                Assert.Equal("0", s2.Sql1("SELECT count(*) FROM year_correction WHERE ended_utc IS NULL;"));
                Assert.Equal("restart", s2.Sql1("SELECT end_reason FROM year_correction WHERE id='" + crashed + "';"));

                Assert.Equal(YearCorrectionResult.Success, h.Sm.BeginYearCorrection(s2.T, Gen.Ticket(h, SecurityIntent.YearCorrection), s.Year, "دلیل سوم"));
                var third = s2.Sql1("SELECT id FROM year_correction WHERE ended_utc IS NULL;");
                h.Sm.Lock(LockReason.Logout);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal("logout", s2.Sql1("SELECT end_reason FROM year_correction WHERE id='" + third + "';"));

                SecurityFlowTestsAccess.AddSignedInDelegate(h, Permissions.YearManage, Permissions.StudentEdit);
                Assert.Equal(YearCorrectionResult.Unauthorized, h.Sm.BeginYearCorrection(s2.T, null, s.Year, "دلیل"));
                Assert.Equal(AuthResult.WrongState, h.Sm.Reauthenticate(s2.T, SecurityFlowTestsAccess.NewPw, SecurityIntent.YearCorrection, out _).Result);
            }
        }

        // ------------------------------------------------------------------ catalogs

        [Fact]
        public void Subject_offerings_are_per_year_and_grade_and_active_year_edits_create_versions()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                var draft = Sch.Ok(s.Svc.CreateYear(s.T, 1406));
                var d1 = Sch.Ok(s.Svc.AddSubject(s.T, draft, 1, "درس آزمایشی", true));
                Assert.Equal(d1, Sch.Ok(s.Svc.EditSubject(s.T, d1, "درس آزمایشی ویرایش", true))); // in place while draft
                var a1 = Sch.Ok(s.Svc.AddSubject(s.T, s.Year, 1, "درس الف", true));
                var na = Sch.Ok(s.Svc.AddSubject(s.T, s.Year, 1, "درس ب", false)); // explicit not applicable
                var a2 = Sch.Ok(s.Svc.EditSubject(s.T, a1, "درس الف (نسخه دو)", true));
                Assert.NotEqual(a1, a2);
                var all = s.Svc.ListSubjects(s.T, s.Year, 1, includeRetired: true);
                Assert.True(all.Single(x => x.Id == a1).Retired);
                Assert.Equal(2, all.Single(x => x.Id == a2).Version);
                Assert.Equal(all.Single(x => x.Id == a1).SubjectId, all.Single(x => x.Id == a2).SubjectId);
                Assert.False(s.Svc.ListSubjects(s.T, s.Year, 1).Single(x => x.Id == na).Applicable);
                Assert.True(s.Svc.MoveSubject(s.T, na, 1).Ok);
                Assert.Equal(na, s.Svc.ListSubjects(s.T, s.Year, 1).First().Id);
                Assert.Empty(s.Svc.ListSubjects(s.T, s.Year, 2)); // no curriculum is invented
                Assert.Contains("catalog_retire_only", s.RawWrite("DELETE FROM subject_offering WHERE id=$i;", ("$i", a2.ToString("D"))));
                Assert.True(s.Svc.CopySubjects(s.T, s.Year, Sch.Ok(s.Svc.CreateYear(s.T, 1407))).Ok);
            }
        }

        [Fact]
        public void Priority_values_are_owner_configured_retired_not_deleted_and_referenced_labels_never_change()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                Assert.Empty(s.Svc.ListPriorities(s.T, includeRetired: true)); // no official categories are seeded
                var p1 = Sch.Ok(s.Svc.AddPriority(s.T, "مقدار يك")); // Arabic letters normalized
                var p2 = Sch.Ok(s.Svc.AddPriority(s.T, "مقدار دو"));
                Assert.Equal("مقدار یک", s.Svc.ListPriorities(s.T).First().Label);
                Assert.True(s.Svc.RenamePriority(s.T, p2, "مقدار دو ویرایش").Ok); // unreferenced
                s.Svc.CreateStudent(s.T, Sch.Person("الف", "ب"), new EnrollmentInput { YearId = s.Year, ClassId = s.Class1, SetSensitive = true, PriorityId = p1 });
                Assert.Equal(SchoolErrors.PriorityReferenced, s.Svc.RenamePriority(s.T, p1, "نام دیگر").Error);
                Assert.True(s.Svc.RetirePriority(s.T, p1).Ok);
                Assert.Equal(SchoolErrors.PriorityInvalid, s.Svc.CreateStudent(s.T, Sch.Person("ج", "د"),
                    new EnrollmentInput { YearId = s.Year, ClassId = s.Class1, SetSensitive = true, PriorityId = p1 }).Error);
                Assert.Contains("catalog_retire_only", s.RawWrite("DELETE FROM priority_option WHERE id=$i;", ("$i", p2.ToString("D"))));
                Assert.True(s.Svc.MovePriority(s.T, p2, 1).Ok);
                var all = s.Svc.ListPriorities(s.T, includeRetired: true);
                Assert.True(all.Single(x => x.Id == p1).Referenced);
                Assert.Equal("مقدار یک", all.Single(x => x.Id == p1).Label);
            }
        }

        // ------------------------------------------------------------------ assessment periods (EDU-03 / O-02)

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(5)]
        public void Any_number_of_non_overlapping_periods_inside_the_year_is_valid(int count)
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                var start = AcademicCalendar.StartDate(1405);
                var days = (AcademicCalendar.EndDate(1405) - start).Days + 1;
                for (int i = 0; i < count; i++)
                {
                    var a = start.AddDays(days * i / count);
                    var b = start.AddDays(days * (i + 1) / count - 1);
                    Sch.Ok(s.Svc.AddPeriod(s.T, s.Year, "دوره " + (i + 1), a, b));
                }
                var list = s.Svc.ListPeriods(s.T, s.Year);
                Assert.Equal(count, list.Count);
                Assert.Equal(Enumerable.Range(1, count), list.Select(p => p.Order));
                Assert.Equal(AcademicCalendar.EndDate(1405), list.Last().End);
            }
        }

        [Fact]
        public void Periods_validate_range_overlap_and_year_and_presets_are_editable_starting_points()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                var y0 = AcademicCalendar.StartDate(1405);
                Assert.Equal(AssessmentPeriodRules.ErrorRange, s.Svc.AddPeriod(s.T, s.Year, "x", y0.AddDays(10), y0).Error);
                Assert.Equal(AssessmentPeriodRules.ErrorOutsideYear, s.Svc.AddPeriod(s.T, s.Year, "x", y0.AddDays(-1), y0.AddDays(5)).Error);
                Assert.Equal(AssessmentPeriodRules.ErrorName, s.Svc.AddPeriod(s.T, s.Year, " ", y0, y0).Error);
                Assert.True(s.Svc.ApplyPeriodPreset(s.T, s.Year, AssessmentPreset.SourceTwoPeriods).Ok);
                var two = s.Svc.ListPeriods(s.T, s.Year);
                Assert.Equal(new[] { "مهر تا آذر", "دی تا اسفند" }, two.Select(p => p.Name));
                Assert.Equal(SchoolErrors.PeriodNotEmpty, s.Svc.ApplyPeriodPreset(s.T, s.Year, AssessmentPreset.ThreeSeasons).Error);
                Assert.Equal(AssessmentPeriodRules.ErrorOverlap, s.Svc.AddPeriod(s.T, s.Year, "x", two[1].Start, two[1].Start).Error);
                // The persistence boundary refuses overlaps too.
                Assert.Contains("period_out_of_year_or_overlap", s.RawWrite(
                    "INSERT INTO assessment_period(id, academic_year_id, name, display_order, start_date, end_date, created_utc) VALUES ($i,$y,'x',9,$a,$a,'t');",
                    ("$i", Guid.NewGuid().ToString("D")), ("$y", s.Year.ToString("D")), ("$a", AssessmentPeriodRules.IsoDate(two[0].Start))));
                // A third period after the two source periods: nothing truncates or fixes the count.
                var third = Sch.Ok(s.Svc.AddPeriod(s.T, s.Year, "فروردین تا خرداد", two[1].End.AddDays(1), AcademicCalendar.EndDate(1405)));
                Assert.Equal(3, s.Svc.ListPeriods(s.T, s.Year).Count);
                // Active year: rename is a versioned replacement; reorder is presentation only.
                var v2 = Sch.Ok(s.Svc.EditPeriod(s.T, third, "نوبت سوم", two[1].End.AddDays(1), AcademicCalendar.EndDate(1405)));
                var allP = s.Svc.ListPeriods(s.T, s.Year, includeRetired: true);
                Assert.True(allP.Single(p => p.Id == third).Retired);
                Assert.Equal(third, allP.Single(p => p.Id == v2).ReplacesId);
                Assert.True(s.Svc.MovePeriod(s.T, v2, 1).Ok);
                Assert.Equal(v2, s.Svc.ListPeriods(s.T, s.Year).First().Id);
                Assert.True(s.Svc.RetirePeriod(s.T, two[0].Id).Ok);
                Assert.Contains("catalog_retire_only", s.RawWrite("DELETE FROM assessment_period WHERE id=$i;", ("$i", v2.ToString("D"))));
                // Three-season preset in another year; closed years cannot change.
                var next = Sch.Ok(s.Svc.CreateYear(s.T, 1406));
                Assert.True(s.Svc.ApplyPeriodPreset(s.T, next, AssessmentPreset.ThreeSeasons).Ok);
                Assert.Equal(new[] { "پاییز", "زمستان", "بهار" }, s.Svc.ListPeriods(s.T, next).Select(p => p.Name));
                Assert.True(s.Svc.CloseYear(s.T, s.Year).Ok);
                Assert.Equal(SchoolErrors.YearClosed, s.Svc.EditPeriod(s.T, v2, "x", two[1].End.AddDays(1), AcademicCalendar.EndDate(1405)).Error);
                Assert.Contains("year_closed", s.RawWrite("UPDATE assessment_period SET name='x' WHERE id=$i;", ("$i", v2.ToString("D"))));
            }
        }

        // ------------------------------------------------------------------ promotion

        [Fact]
        public void Promotion_previews_conflicts_commits_atomically_and_is_idempotent()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                var prio = Sch.Ok(s.Svc.AddPriority(s.T, "مقدار آزمایشی"));
                var a = Sch.Ok(s.Svc.CreateStudent(s.T, Sch.Person("ارتقا", "یک"), new EnrollmentInput
                {
                    YearId = s.Year, ClassId = s.Class1, SetSensitive = true, TargetGroup = TargetGroupState.Yes, PriorityId = prio, Notes = "یادداشت سال قبل",
                    FollowUpGuardian = GuardianRelation.Mother,
                    Guardians = { new GuardianInput { Relation = GuardianRelation.Mother, Name = "مادر آزمایشی", Mobile = "۰۹۱۲۰۰۰۰۰۰۰" }, new GuardianInput { Relation = GuardianRelation.Father, Education = "دیپلم" } },
                }));
                var b = s.Add("تکرار", "پایه", s.Class1);
                var c = s.Add("انتقال", "خروج", s.Class2);
                var next = Sch.Ok(s.Svc.CreateYear(s.T, 1406));
                var n2 = Sch.Ok(s.Svc.CreateClass(s.T, next, 2, "201", "دوم الف", null));
                var n1 = Sch.Ok(s.Svc.CreateClass(s.T, next, 1, "101", "اول الف", null));
                var ea = s.EnrollmentOf(a, s.Year); var eb = s.EnrollmentOf(b, s.Year); var ec = s.EnrollmentOf(c, s.Year);
                var wrong = new List<PromotionRequestInput>
                {
                    new PromotionRequestInput { SourceEnrollmentId = ea, Decision = PromotionDecision.Promote, TargetClassId = n1 }, // grade mismatch
                    new PromotionRequestInput { SourceEnrollmentId = eb, Decision = PromotionDecision.Repeat, TargetClassId = n1 },
                };
                var preview = s.Svc.PreviewPromotion(s.T, s.Year, next, wrong);
                Assert.True(preview.HasConflicts);
                Assert.Equal(PromotionPlanner.ConflictClassGradeMismatch, preview.Items[0].ConflictCode);
                var refused = s.Svc.CommitPromotion(s.T, Guid.NewGuid(), s.Year, next, wrong);
                Assert.Equal(SchoolErrors.PromotionConflicts, refused.Error);
                Assert.Equal("0", s.Sql1("SELECT count(*) FROM enrollment WHERE academic_year_id='" + next.ToString("D") + "';")); // atomic: nothing written
                var before = SourceYearRows(s);

                var ok = new List<PromotionRequestInput>
                {
                    new PromotionRequestInput { SourceEnrollmentId = ea, Decision = PromotionDecision.Promote, TargetClassId = n2 },
                    new PromotionRequestInput { SourceEnrollmentId = eb, Decision = PromotionDecision.Repeat, TargetClassId = n1 },
                    new PromotionRequestInput { SourceEnrollmentId = ec, Decision = PromotionDecision.TransferOut },
                };
                var op = Guid.NewGuid();
                var r1 = s.Svc.CommitPromotion(s.T, op, s.Year, next, ok);
                Assert.True(r1.Ok, r1.Error);
                Assert.Equal(2, r1.Created);
                Assert.Equal(1, r1.WithoutTarget);
                var r2 = s.Svc.CommitPromotion(s.T, op, s.Year, next, ok);
                Assert.True(r2.Ok);
                Assert.True(r2.AlreadyCommitted);
                Assert.Equal(SchoolErrors.PromotionOperationMismatch, s.Svc.CommitPromotion(s.T, op, s.Year, next, ok.Take(1).ToList()).Error);
                // A new operation with the same placements creates nothing (unique enrollment per year).
                var r3 = s.Svc.CommitPromotion(s.T, Guid.NewGuid(), s.Year, next, ok);
                Assert.True(r3.Ok, r3.Error);
                Assert.Equal(0, r3.Created);
                Assert.Equal(2, r3.AlreadyApplied);
                Assert.Equal("2", s.Sql1("SELECT count(*) FROM enrollment WHERE academic_year_id='" + next.ToString("D") + "';"));
                Assert.Equal(before, SourceYearRows(s)); // source year unchanged

                var promoted = s.Svc.GetStudent(s.T, a).Enrollments.Single(e => e.YearId == next);
                Assert.Equal(2, promoted.Grade);
                Assert.True(promoted.DefaultsPending);
                Assert.Equal(TargetGroupState.Unspecified, promoted.TargetGroup); // never inferred
                Assert.Equal(prio, promoted.PriorityId);                          // copied, pending confirmation
                Assert.Null(promoted.Notes);                                      // notes are not copied
                Assert.Equal(GuardianRelation.Mother, promoted.FollowUpGuardian);
                Assert.Equal("09120000000", promoted.Guardians.Single(g => g.Relation == GuardianRelation.Mother).Mobile);
                Assert.Equal(Fixtures.SchoolTitle, promoted.SnapshotSchoolTitle);
                Assert.True(s.Svc.UpdateEnrollment(s.T, promoted.Id, new EnrollmentInput { ClassId = n2, ConfirmDefaults = true, FollowUpGuardian = GuardianRelation.Mother }).Ok);
                Assert.False(s.Svc.GetStudent(s.T, a).Enrollments.Single(e => e.YearId == next).DefaultsPending);
                Assert.Equal(EnrollmentStatus.Repeating, s.Svc.GetStudent(s.T, b).Enrollments.Single(e => e.YearId == next).Status);
                Assert.Single(s.Svc.GetStudent(s.T, c).Enrollments); // transfer out: no target enrollment
                Assert.Equal("4", s.Sql1("SELECT decision FROM promotion_item WHERE source_enrollment_id='" + ec.ToString("D") + "' LIMIT 1;"));
                Assert.Contains("journal_immutable", s.RawWrite("DELETE FROM promotion_item;"));
            }
        }

        [Fact]
        public void Grade_six_completes_and_never_becomes_grade_seven_and_closed_targets_are_refused()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                var k6 = Sch.Ok(s.Svc.CreateClass(s.T, s.Year, 6, "601", "ششم", null));
                var st = s.Add("پایه", "شش", k6);
                var e = s.EnrollmentOf(st, s.Year);
                var next = Sch.Ok(s.Svc.CreateYear(s.T, 1406));
                var nk = Sch.Ok(s.Svc.CreateClass(s.T, next, 6, "601", "ششم", null));
                var p = s.Svc.PreviewPromotion(s.T, s.Year, next, new List<PromotionRequestInput> { new PromotionRequestInput { SourceEnrollmentId = e, Decision = PromotionDecision.Promote, TargetClassId = nk } });
                Assert.Equal(PromotionPlanner.ConflictFinalGrade, p.Items.Single().ConflictCode);
                var done = s.Svc.CommitPromotion(s.T, Guid.NewGuid(), s.Year, next, new List<PromotionRequestInput> { new PromotionRequestInput { SourceEnrollmentId = e, Decision = PromotionDecision.Complete } });
                Assert.True(done.Ok, done.Error);
                Assert.Equal(1, done.WithoutTarget);
                Assert.Equal("0", s.Sql1("SELECT count(*) FROM enrollment WHERE grade > 6 OR academic_year_id='" + next.ToString("D") + "';"));
                // Closed source is allowed; a closed target is refused.
                Assert.True(s.Svc.CloseYear(s.T, s.Year).Ok);
                Assert.True(s.Svc.ActivateYear(s.T, next).Ok);
                Assert.True(s.Svc.CloseYear(s.T, next).Ok);
                var refused = s.Svc.PreviewPromotion(s.T, s.Year, next, new List<PromotionRequestInput> { new PromotionRequestInput { SourceEnrollmentId = e, Decision = PromotionDecision.Repeat, TargetClassId = nk } });
                Assert.Equal(PromotionPlanner.ConflictTargetYearClosed, refused.Items.Single().ConflictCode);
            }
        }

        private static string SourceYearRows(Sch s) => s.H.Sm.Run(s.T, Permissions.StudentView, (c, tx, a) =>
            DatabaseDigestProbe.Rows(c, tx, "SELECT * FROM enrollment WHERE academic_year_id='" + s.Year.ToString("D") + "' ORDER BY id;")
            + DatabaseDigestProbe.Rows(c, tx, "SELECT g.* FROM enrollment_guardian g JOIN enrollment e ON e.id = g.enrollment_id WHERE e.academic_year_id='" + s.Year.ToString("D") + "' ORDER BY g.enrollment_id, g.relation;"));

        // ------------------------------------------------------------------ recycle bin

        [Fact]
        public void Soft_deletion_separates_enrollment_removal_from_identity_deletion_and_everything_is_restorable()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                var st = s.Add("حذف", "نرم", s.Class1);
                var e = s.EnrollmentOf(st, s.Year);
                Assert.Equal(SchoolErrors.HasCurrentEnrollment, s.Svc.DeleteStudent(s.T, st).Error);
                Assert.True(s.Svc.RemoveEnrollment(s.T, e).Ok);
                Assert.Empty(s.Svc.Search(s.T, new StudentQuery { YearId = s.Year }).Items);
                Assert.Single(s.Svc.Search(s.T, new StudentQuery()).Items); // identity still listed
                Assert.True(s.Svc.DeleteStudent(s.T, st).Ok);
                Assert.Empty(s.Svc.Search(s.T, new StudentQuery()).Items);
                Assert.Single(s.Svc.RecycleBin(s.T).Items);
                Assert.Equal(SchoolErrors.StudentDeleted, s.Svc.UpdateStudent(s.T, st, Sch.Person("x", "y")).Error);
                Assert.True(s.Svc.RestoreStudent(s.T, st).Ok);
                Assert.True(s.Svc.RestoreEnrollment(s.T, e).Ok);
                Assert.Single(s.Svc.Search(s.T, new StudentQuery { YearId = s.Year }).Items);
                Assert.Equal(SchoolErrors.NotFound, s.Svc.RestoreStudent(s.T, st).Error);
                // A student whose only enrollment is in a closed year can be deleted; the closed-year history stays.
                Assert.True(s.Svc.CloseYear(s.T, s.Year).Ok);
                Assert.True(s.Svc.DeleteStudent(s.T, st).Ok);
                Assert.Equal("1", s.Sql1("SELECT count(*) FROM enrollment WHERE removed_utc IS NULL;"));
            }
        }

        [Fact]
        public void Search_pages_are_bounded_and_filters_by_grade_and_class()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                for (int i = 0; i < 7; i++) s.Add("دانش‌آموز", "شماره " + i, i % 2 == 0 ? s.Class1 : s.Class2);
                var p0 = s.Svc.Search(s.T, new StudentQuery { YearId = s.Year, PageSize = 3 });
                Assert.Equal(7, p0.Total);
                Assert.Equal(3, p0.Items.Count);
                Assert.Single(s.Svc.Search(s.T, new StudentQuery { YearId = s.Year, PageSize = 3, Page = 2 }).Items);
                Assert.Equal(SchoolService.MaxPageSize, s.Svc.Search(s.T, new StudentQuery { PageSize = 100000 }).PageSize);
                Assert.Equal(4, s.Svc.Search(s.T, new StudentQuery { YearId = s.Year, Grade = 1 }).Total);
                Assert.Equal(3, s.Svc.Search(s.T, new StudentQuery { YearId = s.Year, ClassId = s.Class2 }).Total);
            }
        }

        // ------------------------------------------------------------------ privacy, rotation, backup and digest coverage

        [Fact]
        public void Audit_records_ids_and_actions_only_never_names_ids_or_notes()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                var nid = Fixtures.InvalidCheckDigitNationalId(31337);
                var st = Sch.Ok(s.Svc.CreateStudent(s.T, Sch.Person("نامی", "خانوادگی", nid, true), new EnrollmentInput
                {
                    YearId = s.Year, ClassId = s.Class1, Notes = "یادداشت محرمانه",
                    Guardians = { new GuardianInput { Relation = GuardianRelation.Other, Name = "سرپرست آزمایشی", Mobile = "09120000001" } },
                }));
                s.Svc.UpdateStudent(s.T, st, Sch.Person("نامی", "دیگر", nid, true));
                s.Svc.RemoveEnrollment(s.T, s.EnrollmentOf(st, s.Year));
                s.Svc.DeleteStudent(s.T, st);
                s.Svc.RestoreStudent(s.T, st);
                var audit = h.Sm.ReadAudit(s.T, 500);
                Assert.Contains(audit, a => a.Kind == AuditKinds.StudentCreate && a.Subject == st.ToString("D"));
                foreach (var a in audit)
                    foreach (var secret in new[] { nid, "نامی", "خانوادگی", "یادداشت", "سرپرست", "09120000001" })
                        Assert.DoesNotContain(secret, (a.Subject ?? "") + "|" + (a.Detail ?? "") + "|" + (a.Outcome ?? ""));
                h.Sm.Lock(LockReason.Logout);
                Gen.AssertNoPlaintext(h, nid, "یادداشت محرمانه", "سرپرست آزمایشی", "09120000001");
            }
        }

        [Fact]
        public void Rotation_carries_every_school_table_unchanged()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                PopulateEverything(s);
                var rows = Snapshot(s);
                Gen.Rotate(h); // the rotation itself verifies the full-database digest before it commits
                Gen.Finish(h);
                Assert.Equal(rows, Snapshot(new Sch(h)));
            }
        }

        [Fact]
        public void A_fresh_backup_contains_the_school_tables_and_restores_them_equal()
        {
            using (var h = new Harness().Setup())
            {
                var s = new Sch(h).Seed();
                PopulateEverything(s);
                var rows = Snapshot(s);
                Gen.Rotate(h);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                using (var outDir = new TempDir("p3b-bk"))
                {
                    var arc = outDir.File("fresh.pnbk");
                    Assert.Equal(SessionManager.BackupOfferResult.Created, h.Sm.CreateFreshBackup(h.Sm.Token, arc, "fresh backup passphrase 1405 ok"));
                    using (var stage = new TempDir("p3b-stage"))
                    using (var info = BackupArchive.RestoreToStaging(arc, Encoding.UTF8.GetBytes("fresh backup passphrase 1405 ok"), stage.File("s"), null))
                    {
                        Assert.Equal(5, info.SchemaVersion);
                        using (var lmk = ParvNegar.Security.LocalMasterKey.FromBytes(info.GetKeyEntry("keys/lmk")))
                        using (var c = EncryptedDatabase.Open(Path.Combine(stage.File("s"), "database", "parvnegar.db"), lmk.DatabaseKey()))
                        {
                            Assert.Equal(rows, SnapshotOf(c, null));
                            // The logical digest (rotation and backup verification) covers every school table: removing one row
                            // of any of them changes it.
                            new SqliteCommand("PRAGMA foreign_keys = OFF;", c).ExecuteNonQuery();
                            var last = DatabaseDigest.Compute(c);
                            foreach (var t in SchoolTables)
                            {
                                foreach (var trg in DatabaseDigestProbe.Column(c, null, "SELECT name FROM sqlite_master WHERE type='trigger' AND tbl_name='" + t + "';"))
                                    new SqliteCommand("DROP TRIGGER \"" + trg + "\";", c).ExecuteNonQuery();
                                Assert.Equal(1, new SqliteCommand("DELETE FROM " + t + " WHERE rowid = (SELECT max(rowid) FROM " + t + ");", c).ExecuteNonQuery());
                                var now = DatabaseDigest.Compute(c);
                                Assert.NotEqual(last, now);
                                last = now;
                            }
                        }
                    }
                }
                Assert.Equal(rows, Snapshot(new Sch(h)));
            }
        }

        // ------------------------------------------------------------------ helpers

        private static readonly string[] SchoolTables =
        {
            "school_profile", "academic_year", "classroom", "teacher", "student", "enrollment", "enrollment_guardian", "priority_option", "subject",
            "subject_offering", "assessment_period", "promotion_operation", "promotion_item", "year_correction",
            // schema 5 (Phase 4)
            "talent_category", "talent_option", "record_section", "assessment_entry", "assessment_remark", "assessment_summary",
            "season_status", "visit_record", "talent_form", "talent_selection",
        };

        private static void PopulateEverything(Sch s)
        {
            var prio = Sch.Ok(s.Svc.AddPriority(s.T, "مقدار"));
            Sch.Ok(s.Svc.AddSubject(s.T, s.Year, 1, "درس", true));
            Assert.True(s.Svc.ApplyPeriodPreset(s.T, s.Year, AssessmentPreset.SourceTwoPeriods).Ok);
            var a = Sch.Ok(s.Svc.CreateStudent(s.T, Sch.Person("پر", "داده", Fixtures.InvalidCheckDigitNationalId(77), true), new EnrollmentInput
            {
                YearId = s.Year, ClassId = s.Class1, SetSensitive = true, TargetGroup = TargetGroupState.Yes, PriorityId = prio,
                Guardians = { new GuardianInput { Relation = GuardianRelation.Mother, Name = "مادر", Education = "لیسانس" } },
            }));
            // Phase 4 records of the active year (every schema 5 table gets at least one row).
            var e = s.EnrollmentOf(a, s.Year);
            var subject = s.Svc.ListSubjects(s.T, s.Year, 1)[0].Id;
            var period = s.Svc.ListPeriods(s.T, s.Year)[0].Id;
            Assert.True(s.Svc.ApplyTalentPreset(s.T).Ok);
            Assert.True(s.Svc.SaveAssessment(s.T, e, new AssessmentSheetInput
            {
                ExpectedVersion = 0, Cells = { new AssessmentCell { OfferingId = subject, PeriodId = period, Level = AssessmentLevel.Good } },
                Remarks = { [subject] = "ملاحظه" }, Behavior = "تربیتی", Analysis = "تحلیل",
            }).Ok);
            Assert.True(s.Svc.SaveSeasons(s.T, e, new SeasonInput { ExpectedVersion = 0, Entries = { new SeasonEntry { Season = Season.Fall, Text = "پاییز" } } }).Ok);
            Assert.True(s.Svc.SaveVisits(s.T, e, new VisitInput { ExpectedVersion = 0, FollowUp = "پیگیری", Visit = "دیدار" }).Ok);
            Assert.True(s.Svc.SaveTalents(s.T, e, new TalentInput { ExpectedVersion = 0, Completed = true, Selected = { s.Svc.ListTalentCatalog(s.T)[0].Options[0].Id } }).Ok);
            var next = Sch.Ok(s.Svc.CreateYear(s.T, 1406));
            var k = Sch.Ok(s.Svc.CreateClass(s.T, next, 2, "201", "دوم", null));
            Assert.True(s.Svc.CommitPromotion(s.T, Guid.NewGuid(), s.Year, next, new List<PromotionRequestInput>
                { new PromotionRequestInput { SourceEnrollmentId = s.EnrollmentOf(a, s.Year), Decision = PromotionDecision.Promote, TargetClassId = k } }).Ok);
            Assert.True(s.Svc.CloseYear(s.T, s.Year).Ok);
            Assert.Equal(YearCorrectionResult.Success, s.H.Sm.BeginYearCorrection(s.T, Gen.Ticket(s.H, SecurityIntent.YearCorrection), s.Year, "دلیل"));
            Assert.True(s.H.Sm.EndYearCorrection(s.T));
            foreach (var t in SchoolTables) Assert.NotEqual("0", s.Sql1("SELECT count(*) FROM " + t + ";"));
        }

        private static string Snapshot(Sch s) => s.H.Sm.Run(s.T, Permissions.StudentView, (c, tx, a) => SnapshotOf(c, tx));

        private static string SnapshotOf(SqliteConnection c, SqliteTransaction tx) =>
            string.Concat(SchoolTables.Select(t => t + ":" + DatabaseDigestProbe.Rows(c, tx, "SELECT * FROM " + t + " ORDER BY rowid;")));
    }

    /// <summary>Row dumps for equality checks in tests.</summary>
    internal static class DatabaseDigestProbe
    {
        public static string Rows(SqliteConnection c, SqliteTransaction tx, string sql)
        {
            var sb = new StringBuilder();
            using (var cmd = new SqliteCommand(sql, c, tx))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                {
                    for (int i = 0; i < r.FieldCount; i++) sb.Append(r.IsDBNull(i) ? "∅" : Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)).Append('|');
                    sb.Append('\n');
                }
            return sb.ToString();
        }

        public static List<string> Column(SqliteConnection c, SqliteTransaction tx, string sql)
        {
            var list = new List<string>();
            using (var cmd = new SqliteCommand(sql, c, tx))
            using (var r = cmd.ExecuteReader()) while (r.Read()) list.Add(r.GetString(0));
            return list;
        }
    }

    /// <summary>Signs in a fresh delegate (temporary password changed) with exactly the given permissions.</summary>
    internal static class SecurityFlowTestsAccess
    {
        public const string Pw = "delegate initial password 2026 ok";
        public const string NewPw = "delegate own new password 1405 ok";

        public static Guid AddSignedInDelegate(Harness h, params string[] permissions)
        {
            var id = h.AddDelegate("deputy.school", Pw, permissions);
            h.Sm.Lock(LockReason.Logout);
            Assert.True(h.Sm.Login("deputy.school", Pw).Ok);
            Assert.True(h.Sm.ChangePassword(Pw, NewPw).Ok);
            return id;
        }
    }
}
