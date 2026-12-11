using System;
using System.Collections.Generic;
using System.Linq;
using ParvNegar.Application.School;
using ParvNegar.Application.Security;
using ParvNegar.Domain;
using ParvNegar.Tests.Shared;
using Xunit;

namespace ParvNegar.Application.Tests
{
    /// <summary>Synthetic Phase 4 data on top of <see cref="Sch"/>: grade-1 subjects, the source two-period preset and one student.</summary>
    internal sealed class Rec
    {
        public readonly Sch S;
        public Guid Student, Enrollment, Quran, Math, Na;
        public List<Guid> Periods;

        public Rec(Harness h, AssessmentPreset? preset = AssessmentPreset.SourceTwoPeriods)
        {
            S = new Sch(h).Seed();
            Quran = Sch.Ok(S.Svc.AddSubject(T, S.Year, 1, "قرآن", true));
            Math = Sch.Ok(S.Svc.AddSubject(T, S.Year, 1, "رياضيات", true));
            Na = Sch.Ok(S.Svc.AddSubject(T, S.Year, 1, "فناوری", false));
            if (preset.HasValue) Assert.True(S.Svc.ApplyPeriodPreset(T, S.Year, preset.Value).Ok);
            Periods = S.Svc.ListPeriods(T, S.Year).Select(p => p.Id).ToList();
            Student = S.Add("دانش‌آموز", "نمونه", S.Class1);
            Enrollment = S.EnrollmentOf(Student, S.Year);
        }

        public SessionToken T => S.H.Sm.Token;
        public SchoolService Svc => S.Svc;

        public static AssessmentCell Cell(Guid o, Guid p, AssessmentLevel l) => new AssessmentCell { OfferingId = o, PeriodId = p, Level = l };

        public SchoolResult SaveSheet(int version, params AssessmentCell[] cells) =>
            Svc.SaveAssessment(T, Enrollment, new AssessmentSheetInput { ExpectedVersion = version, Cells = cells.ToList() });
    }

    public class StudentRecordTests
    {
        public StudentRecordTests() { TestEnvironment.AssertExpectedArchitecture(); }

        // ------------------------------------------------------------------ assessment sheet

        [Fact]
        public void Assessment_sheet_keeps_levels_remarks_and_texts_and_separates_unrecorded_from_not_applicable()
        {
            using (var h = new Harness().Setup())
            {
                var r = new Rec(h);
                var empty = r.Svc.GetAssessment(r.T, r.Enrollment);
                Assert.Equal(0, empty.Version);
                Assert.True(empty.Context.Writable);
                Assert.Empty(empty.Cells);
                Assert.Equal(new[] { r.Quran, r.Math, r.Na }, empty.Subjects.Select(x => x.Id));
                Assert.False(empty.Subjects.Single(x => x.Id == r.Na).Applicable);

                var saved = r.Svc.SaveAssessment(r.T, r.Enrollment, new AssessmentSheetInput
                {
                    ExpectedVersion = 0,
                    Cells = { Rec.Cell(r.Quran, r.Periods[0], AssessmentLevel.VeryGood), Rec.Cell(r.Math, r.Periods[0], AssessmentLevel.NeedsMoreEffort),
                              Rec.Cell(r.Math, r.Periods[1], AssessmentLevel.NotApplicable) },
                    Remarks = { [r.Quran] = "  ملاحظه  اول  " },
                    Behavior = "متن تربيتي\r\n\r\nخط دوم ",
                    Analysis = null,
                });
                Assert.True(saved.Ok, saved.Error);
                Assert.Equal(1, saved.Version);

                var s = r.Svc.GetAssessment(r.T, r.Enrollment);
                Assert.Equal(1, s.Version);
                Assert.Equal(3, s.Cells.Count);
                Assert.DoesNotContain(s.Cells, c => c.OfferingId == r.Quran && c.PeriodId == r.Periods[1]); // unrecorded: no value at all
                Assert.Equal(AssessmentLevel.NotApplicable, s.Cells.Single(c => c.OfferingId == r.Math && c.PeriodId == r.Periods[1]).Level);
                Assert.Equal("ملاحظه اول", s.Remarks[r.Quran]);
                Assert.Equal("متن تربیتی\n\nخط دوم", s.Behavior); // Persian Yeh, LF line breaks, nothing else changed
                Assert.Null(s.Analysis);

                // A save is the whole editable state: a cell left out becomes unrecorded, an empty remark is removed.
                Assert.True(r.Svc.SaveAssessment(r.T, r.Enrollment, new AssessmentSheetInput
                {
                    ExpectedVersion = 1, Cells = { Rec.Cell(r.Quran, r.Periods[0], AssessmentLevel.Good) }, Remarks = { [r.Quran] = " " },
                }).Ok);
                s = r.Svc.GetAssessment(r.T, r.Enrollment);
                Assert.Equal(AssessmentLevel.Good, s.Cells.Single().Level);
                Assert.Empty(s.Remarks);
                Assert.Null(s.Behavior);
                Assert.Equal("0", r.S.Sql1("SELECT count(*) FROM assessment_summary;"));
            }
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(5)]
        public void Any_number_of_periods_is_shown_and_saved_without_truncation(int count)
        {
            using (var h = new Harness().Setup())
            {
                var r = new Rec(h, null);
                var y = AcademicCalendar.StartDate(1405);
                for (int i = 0; i < count; i++)
                    Assert.True(r.Svc.AddPeriod(r.T, r.S.Year, "دوره " + (i + 1), y.AddDays(i * 40), y.AddDays(i * 40 + 30)).Ok);
                var periods = r.Svc.ListPeriods(r.T, r.S.Year).Select(p => p.Id).ToList();
                Assert.Equal(count, periods.Count);
                Assert.True(r.SaveSheet(0, periods.Select(p => Rec.Cell(r.Quran, p, AssessmentLevel.Acceptable)).ToArray()).Ok);
                var s = r.Svc.GetAssessment(r.T, r.Enrollment);
                Assert.Equal(periods, s.Periods.Select(p => p.Id));
                Assert.Equal(count, s.Cells.Count);
                var plan = AssessmentPrintLayout.Plan(s.Periods.Select(p => p.Id).ToList(), s.Subjects.Count);
                Assert.Equal(periods, plan.SelectMany(p => p.Periods).Distinct());
            }
        }

        [Fact]
        public void Retired_versions_stay_readable_and_unchanged_and_new_cells_use_the_current_version()
        {
            using (var h = new Harness().Setup())
            {
                var r = new Rec(h);
                Assert.True(r.Svc.SaveAssessment(r.T, r.Enrollment, new AssessmentSheetInput
                {
                    ExpectedVersion = 0, Cells = { Rec.Cell(r.Quran, r.Periods[0], AssessmentLevel.VeryGood), Rec.Cell(r.Math, r.Periods[1], AssessmentLevel.Good) },
                    Remarks = { [r.Quran] = "قدیمی" },
                }).Ok);
                // Active year: renaming the subject and changing the period dates create new versions; the old ones retire.
                var quran2 = Sch.Ok(r.Svc.EditSubject(r.T, r.Quran, "قرآن کریم", true));
                var p = r.Svc.ListPeriods(r.T, r.S.Year).Single(x => x.Id == r.Periods[1]);
                var p2 = Sch.Ok(r.Svc.EditPeriod(r.T, p.Id, p.Name + " (اصلاح)", p.Start, p.End.AddDays(-1)));
                Assert.NotEqual(r.Quran, quran2);
                Assert.NotEqual(p.Id, p2);

                var s = r.Svc.GetAssessment(r.T, r.Enrollment);
                Assert.Contains(s.Subjects, x => x.Id == r.Quran && x.Retired);
                Assert.Contains(s.Subjects, x => x.Id == quran2 && !x.Retired);
                Assert.Contains(s.Periods, x => x.Id == p.Id && x.Retired);
                Assert.Equal(AssessmentLevel.VeryGood, s.Cells.Single(c => c.OfferingId == r.Quran).Level);
                Assert.Equal("قدیمی", s.Remarks[r.Quran]);

                // New cells must use current versions; a save never changes the history of retired versions.
                Assert.Equal(SchoolErrors.RecordReference, r.SaveSheet(1, Rec.Cell(r.Quran, r.Periods[0], AssessmentLevel.Good)).Error);
                Assert.Equal(SchoolErrors.RecordReference, r.SaveSheet(1, Rec.Cell(r.Math, p.Id, AssessmentLevel.Good)).Error);
                Assert.True(r.SaveSheet(1, Rec.Cell(quran2, p2, AssessmentLevel.Acceptable)).Ok);
                s = r.Svc.GetAssessment(r.T, r.Enrollment);
                Assert.Equal(3, s.Cells.Count);
                Assert.Equal("قدیمی", s.Remarks[r.Quran]);

                // Persistence boundary: history rows of retired versions do not change, even by a direct write.
                Assert.Contains("record_reference", r.S.RawWrite("UPDATE assessment_entry SET level=4 WHERE offering_id=$o;", ("$o", r.Quran.ToString("D"))));
                Assert.Contains("record_reference", r.S.RawWrite("DELETE FROM assessment_remark WHERE offering_id=$o;", ("$o", r.Quran.ToString("D"))));
            }
        }

        [Fact]
        public void References_must_match_the_enrollment_year_and_grade_and_an_applicable_subject()
        {
            using (var h = new Harness().Setup())
            {
                var r = new Rec(h);
                var grade2 = Sch.Ok(r.Svc.AddSubject(r.T, r.S.Year, 2, "قرآن", true));
                var other = Sch.Ok(r.Svc.CreateYear(r.T, 1406));
                Assert.True(r.Svc.ApplyPeriodPreset(r.T, other, AssessmentPreset.SourceTwoPeriods).Ok);
                var otherPeriod = r.Svc.ListPeriods(r.T, other).First().Id;
                Assert.Equal(SchoolErrors.RecordReference, r.SaveSheet(0, Rec.Cell(grade2, r.Periods[0], AssessmentLevel.Good)).Error);
                Assert.Equal(SchoolErrors.RecordReference, r.SaveSheet(0, Rec.Cell(r.Quran, otherPeriod, AssessmentLevel.Good)).Error);
                Assert.Equal(SchoolErrors.RecordReference, r.SaveSheet(0, Rec.Cell(r.Na, r.Periods[0], AssessmentLevel.Good)).Error);
                Assert.Equal(SchoolErrors.RecordInput, r.SaveSheet(0, Rec.Cell(r.Quran, r.Periods[0], (AssessmentLevel)5)).Error);
                Assert.Equal(SchoolErrors.RecordInput, r.SaveSheet(0, Rec.Cell(r.Quran, r.Periods[0], AssessmentLevel.Good), Rec.Cell(r.Quran, r.Periods[0], AssessmentLevel.Acceptable)).Error);
                Assert.Equal(SchoolErrors.RecordReference, r.Svc.SaveAssessment(r.T, r.Enrollment, new AssessmentSheetInput { Remarks = { [grade2] = "x" } }).Error);

                string Insert(Guid o, Guid p) => r.S.RawWrite("INSERT INTO assessment_entry(enrollment_id, offering_id, period_id, level) VALUES ($e,$o,$p,1);",
                    ("$e", r.Enrollment.ToString("D")), ("$o", o.ToString("D")), ("$p", p.ToString("D")));
                Assert.Contains("record_reference", Insert(grade2, r.Periods[0]));
                Assert.Contains("record_reference", Insert(r.Quran, otherPeriod));
                Assert.Contains("record_reference", Insert(r.Na, r.Periods[0]));
                Assert.Null(Insert(r.Quran, r.Periods[0]));
                Assert.Contains("CHECK", r.S.RawWrite("UPDATE assessment_entry SET level=7;"));
                Assert.Equal("0", r.S.Sql1("SELECT count(*) FROM record_section;"));
            }
        }

        [Fact]
        public void A_failing_save_writes_nothing_and_a_stale_save_is_refused()
        {
            using (var h = new Harness().Setup())
            {
                var r = new Rec(h);
                Assert.True(r.SaveSheet(0, Rec.Cell(r.Quran, r.Periods[0], AssessmentLevel.Good)).Ok);
                var before = r.S.Sql1("SELECT group_concat(offering_id || period_id || level) FROM assessment_entry;");
                // Valid cells together with one over-long remark: the whole save is refused and nothing changes.
                var bad = r.Svc.SaveAssessment(r.T, r.Enrollment, new AssessmentSheetInput
                {
                    ExpectedVersion = 1, Cells = { Rec.Cell(r.Math, r.Periods[0], AssessmentLevel.VeryGood) }, Remarks = { [r.Math] = new string('م', 501) },
                });
                Assert.Equal(SchoolErrors.RecordTextTooLong, bad.Error);
                Assert.Equal(before, r.S.Sql1("SELECT group_concat(offering_id || period_id || level) FROM assessment_entry;"));
                Assert.Equal(1, r.Svc.GetAssessment(r.T, r.Enrollment).Version);

                // Two editors read version 1; the first save wins, the second is refused instead of overwriting it.
                Assert.True(r.SaveSheet(1, Rec.Cell(r.Math, r.Periods[0], AssessmentLevel.VeryGood)).Ok);
                Assert.Equal(SchoolErrors.RecordStale, r.SaveSheet(1, Rec.Cell(r.Quran, r.Periods[1], AssessmentLevel.Good)).Error);
                Assert.Equal(SchoolErrors.RecordStale, r.Svc.SaveVisits(r.T, r.Enrollment, new VisitInput { ExpectedVersion = 3, Visit = "x" }).Error);
                Assert.Equal(SchoolErrors.RecordInput, r.Svc.SaveAssessment(r.T, r.Enrollment, null).Error);
                Assert.Single(r.Svc.GetAssessment(r.T, r.Enrollment).Cells);
                // A save after the session ended is refused.
                h.Sm.Lock(LockReason.Logout);
                Assert.Throws<SessionExpiredException>(() => r.SaveSheet(2));
            }
        }

        // ------------------------------------------------------------------ seasons, visits, talents

        [Fact]
        public void Seasons_are_entered_independently_and_never_derived_from_the_assessment_sheet()
        {
            using (var h = new Harness().Setup())
            {
                var r = new Rec(h, AssessmentPreset.ThreeSeasons);
                Assert.True(r.SaveSheet(0, r.Periods.Select(p => Rec.Cell(r.Quran, p, AssessmentLevel.VeryGood)).ToArray()).Ok);
                var seasons = r.Svc.GetSeasons(r.T, r.Enrollment);
                Assert.Empty(seasons.Entries); // nothing is aggregated or inferred
                Assert.Equal(0, seasons.Version);

                Assert.True(r.Svc.SaveSeasons(r.T, r.Enrollment, new SeasonInput
                {
                    ExpectedVersion = 0,
                    Entries = { new SeasonEntry { Season = Season.Fall, Text = "وضعیت پاییز" }, new SeasonEntry { Season = Season.Spring, NotApplicable = true },
                                new SeasonEntry { Season = Season.Winter, Text = "  " } },
                }).Ok);
                seasons = r.Svc.GetSeasons(r.T, r.Enrollment);
                Assert.Equal(2, seasons.Entries.Count); // winter: blank text is unset
                Assert.Equal("وضعیت پاییز", seasons.Entries.Single(e => e.Season == Season.Fall).Text);
                Assert.True(seasons.Entries.Single(e => e.Season == Season.Spring).NotApplicable);
                Assert.Equal(1, r.Svc.GetAssessment(r.T, r.Enrollment).Version); // the sheet is untouched

                Assert.Equal(SchoolErrors.RecordInput, r.Svc.SaveSeasons(r.T, r.Enrollment, new SeasonInput
                    { ExpectedVersion = 1, Entries = { new SeasonEntry { Season = Season.Fall, NotApplicable = true, Text = "متن" } } }).Error);
                Assert.Equal(SchoolErrors.RecordInput, r.Svc.SaveSeasons(r.T, r.Enrollment, new SeasonInput
                    { ExpectedVersion = 1, Entries = { new SeasonEntry { Season = (Season)4, Text = "x" } } }).Error);
                Assert.Equal(SchoolErrors.RecordTextTooLong, r.Svc.SaveSeasons(r.T, r.Enrollment, new SeasonInput
                    { ExpectedVersion = 1, Entries = { new SeasonEntry { Season = Season.Fall, Text = new string('ب', 201) } } }).Error);
                Assert.Contains("CHECK", r.S.RawWrite("UPDATE season_status SET status_text=NULL WHERE season=1;"));
            }
        }

        [Fact]
        public void The_two_visit_sections_stay_separate()
        {
            using (var h = new Harness().Setup())
            {
                var r = new Rec(h);
                Assert.Null(r.Svc.GetVisits(r.T, r.Enrollment).FollowUp);
                Assert.True(r.Svc.SaveVisits(r.T, r.Enrollment, new VisitInput { ExpectedVersion = 0, FollowUp = "مورد پیگیری\nدوم" }).Ok);
                var v = r.Svc.GetVisits(r.T, r.Enrollment);
                Assert.Equal("مورد پیگیری\nدوم", v.FollowUp);
                Assert.Null(v.Visit);
                Assert.True(r.Svc.SaveVisits(r.T, r.Enrollment, new VisitInput { ExpectedVersion = 1, FollowUp = v.FollowUp, Visit = "دیدار" }).Ok);
                v = r.Svc.GetVisits(r.T, r.Enrollment);
                Assert.Equal("مورد پیگیری\nدوم", v.FollowUp);
                Assert.Equal("دیدار", v.Visit);
                Assert.True(r.Svc.SaveVisits(r.T, r.Enrollment, new VisitInput { ExpectedVersion = 2 }).Ok);
                Assert.Equal("0", r.S.Sql1("SELECT count(*) FROM visit_record;"));
                Assert.Equal(SchoolErrors.RecordTextTooLong, r.Svc.SaveVisits(r.T, r.Enrollment, new VisitInput { ExpectedVersion = 3, Visit = new string('د', 4001) }).Error);
            }
        }

        [Fact]
        public void Talent_form_distinguishes_not_started_from_completed_without_selection_and_keeps_retired_history()
        {
            using (var h = new Harness().Setup())
            {
                var r = new Rec(h);
                Assert.Empty(r.Svc.ListTalentCatalog(r.T)); // nothing is seeded
                Assert.True(r.Svc.ApplyTalentPreset(r.T).Ok);
                Assert.Equal(SchoolErrors.CatalogNotEmpty, r.Svc.ApplyTalentPreset(r.T).Error);
                var catalog = r.Svc.ListTalentCatalog(r.T);
                Assert.Equal(TalentCatalogPreset.SourceTranscription.Select(x => x.Category), catalog.Select(k => k.Label));
                Assert.Equal(new[] { 7, 7, 7, 8, 5, 5 }, catalog.Select(k => k.Options.Count));

                var t = r.Svc.GetTalents(r.T, r.Enrollment);
                Assert.False(t.Completed);
                Assert.True(r.Svc.SaveTalents(r.T, r.Enrollment, new TalentInput { ExpectedVersion = 0, Completed = true }).Ok);
                t = r.Svc.GetTalents(r.T, r.Enrollment);
                Assert.True(t.Completed);
                Assert.Empty(t.Selected);

                var chess = catalog[1].Options[5].Id;
                var swim = catalog[1].Options[0].Id;
                Assert.True(r.Svc.SaveTalents(r.T, r.Enrollment, new TalentInput { ExpectedVersion = 1, Completed = true, Selected = { chess, swim } }).Ok);
                Assert.Equal(SchoolErrors.CatalogReferenced, r.Svc.RenameTalentOption(r.T, chess, "شطرنج پیشرفته").Error);
                Assert.Contains("catalog_referenced", r.S.RawWrite("UPDATE talent_option SET label='x' WHERE id=$i;", ("$i", chess.ToString("D"))));
                Assert.Contains("catalog_retire_only", r.S.RawWrite("DELETE FROM talent_option WHERE id=$i;", ("$i", swim.ToString("D"))));
                Assert.True(r.Svc.RenameTalentOption(r.T, catalog[1].Options[1].Id, "والیبال ساحلی").Ok); // unreferenced: renamed

                Assert.True(r.Svc.RetireTalentOption(r.T, chess).Ok);
                t = r.Svc.GetTalents(r.T, r.Enrollment);
                Assert.Contains(chess, t.Selected);
                Assert.Contains(t.Catalog.SelectMany(k => k.Options), o => o.Id == chess && o.Retired);
                Assert.Equal(SchoolErrors.RecordReference, r.Svc.SaveTalents(r.T, r.Enrollment, new TalentInput { ExpectedVersion = 2, Completed = true, Selected = { chess } }).Error);
                // Unselecting the current option keeps the retired selection; the form cannot go back to "not started" while history remains.
                Assert.True(r.Svc.SaveTalents(r.T, r.Enrollment, new TalentInput { ExpectedVersion = 2, Completed = true }).Ok);
                Assert.Equal(new[] { chess }, r.Svc.GetTalents(r.T, r.Enrollment).Selected);
                Assert.Equal(SchoolErrors.RecordReference, r.Svc.SaveTalents(r.T, r.Enrollment, new TalentInput { ExpectedVersion = 3, Completed = false }).Error);
                Assert.Equal(SchoolErrors.RecordInput, r.Svc.SaveTalents(r.T, r.Enrollment, new TalentInput { ExpectedVersion = 3, Completed = false, Selected = { swim } }).Error);
            }
        }

        // ------------------------------------------------------------------ permissions

        [Fact]
        public void Each_section_needs_its_own_view_and_edit_never_implies_view_and_revocation_applies_at_once()
        {
            using (var h = new Harness().Setup())
            {
                var r = new Rec(h);
                Assert.True(r.Svc.ApplyTalentPreset(r.T).Ok);
                Assert.True(r.SaveSheet(0, Rec.Cell(r.Quran, r.Periods[0], AssessmentLevel.Good)).Ok);
                // Edit without view, and every Phase 3B permission plus the older umbrella grants: no Phase 4 access.
                var id = SecurityFlowTestsAccess.AddSignedInDelegate(h, Permissions.StudentView, Permissions.StudentEdit, Permissions.StudentSensitiveView,
                    Permissions.EducationalRecords, Permissions.PastoralRecords, Permissions.AssessmentEdit, Permissions.SeasonEdit, Permissions.VisitEdit, Permissions.TalentEdit);
                Assert.Throws<UnauthorizedOperationException>(() => r.Svc.GetAssessment(r.T, r.Enrollment));
                Assert.Throws<UnauthorizedOperationException>(() => r.SaveSheet(1));
                Assert.Throws<UnauthorizedOperationException>(() => r.Svc.GetSeasons(r.T, r.Enrollment));
                Assert.Throws<UnauthorizedOperationException>(() => r.Svc.SaveVisits(r.T, r.Enrollment, new VisitInput()));
                Assert.Throws<UnauthorizedOperationException>(() => r.Svc.GetTalents(r.T, r.Enrollment));
                Assert.Throws<UnauthorizedOperationException>(() => r.Svc.ApplyTalentPreset(r.T));

                // View only: reads, but no save. Each section is separate.
                Regrant(h, id, Permissions.StudentView, Permissions.AssessmentView, Permissions.VisitView, Permissions.VisitEdit);
                Assert.Single(r.Svc.GetAssessment(r.T, r.Enrollment).Cells);
                Assert.Throws<UnauthorizedOperationException>(() => r.SaveSheet(1, Rec.Cell(r.Quran, r.Periods[0], AssessmentLevel.VeryGood)));
                Assert.Throws<UnauthorizedOperationException>(() => r.Svc.GetSeasons(r.T, r.Enrollment));
                Assert.True(r.Svc.SaveVisits(r.T, r.Enrollment, new VisitInput { ExpectedVersion = 0, Visit = "دیدار" }).Ok);
                Assert.Throws<UnauthorizedOperationException>(() => r.Svc.ApplyTalentPreset(r.T)); // Owner only

                // Student access is required as well.
                Regrant(h, id, Permissions.AssessmentView, Permissions.AssessmentEdit);
                Assert.Throws<UnauthorizedOperationException>(() => r.Svc.GetAssessment(r.T, r.Enrollment));

                // View and edit together: saves. Revoking edit stops the next save at once.
                Regrant(h, id, Permissions.StudentView, Permissions.AssessmentView, Permissions.AssessmentEdit, Permissions.TalentView);
                Assert.True(r.SaveSheet(1, Rec.Cell(r.Quran, r.Periods[0], AssessmentLevel.VeryGood)).Ok);
                Assert.NotEmpty(r.Svc.ListTalentCatalog(r.T));
                Assert.Throws<UnauthorizedOperationException>(() => r.Svc.SaveTalents(r.T, r.Enrollment, new TalentInput { Completed = true }));
                Regrant(h, id, Permissions.StudentView, Permissions.AssessmentView);
                Assert.Throws<UnauthorizedOperationException>(() => r.SaveSheet(2));
                Assert.Equal(2, r.Svc.GetAssessment(r.T, r.Enrollment).Version);
            }
        }

        [Fact]
        public void Existing_delegates_gain_no_phase_4_permission_and_owner_only_identifiers_cannot_be_granted()
        {
            using (var h = new Harness().Setup())
            {
                var id = h.AddDelegate("deputy.old", SecurityFlowTestsAccess.Pw, Permissions.StudentView, Permissions.EducationalRecords, Permissions.PastoralRecords);
                var phase4 = new[] { Permissions.AssessmentView, Permissions.AssessmentEdit, Permissions.SeasonView, Permissions.SeasonEdit,
                                     Permissions.VisitView, Permissions.VisitEdit, Permissions.TalentView, Permissions.TalentEdit };
                Assert.All(phase4, p => Assert.True(Permissions.IsGrantable(p)));
                Assert.True(Permissions.IsOwnerOnly(Permissions.TalentCatalog));
                Assert.Throws<UnauthorizedOperationException>(() => h.Sm.SetPermissions(h.Sm.Token, id, new[] { Permissions.TalentCatalog }));
                h.Sm.Lock(LockReason.Logout);
                Assert.True(h.Sm.Login("deputy.old", SecurityFlowTestsAccess.Pw).Ok);
                Assert.Empty(h.Sm.EffectivePermissions().Intersect(phase4));
            }
        }

        private static void Regrant(Harness h, Guid id, params string[] permissions)
        {
            h.Sm.Lock(LockReason.Logout);
            Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
            h.Sm.SetPermissions(h.Sm.Token, id, permissions);
            h.Sm.Lock(LockReason.Logout);
            Assert.True(h.Sm.Login("deputy.school", SecurityFlowTestsAccess.NewPw).Ok);
        }

        // ------------------------------------------------------------------ year state, enrollment and identity locks

        [Fact]
        public void A_closed_year_is_read_only_for_records_even_during_an_owner_correction()
        {
            using (var h = new Harness().Setup())
            {
                var r = new Rec(h);
                Assert.True(r.SaveSheet(0, Rec.Cell(r.Quran, r.Periods[0], AssessmentLevel.Good)).Ok);
                Assert.True(r.Svc.CloseYear(r.T, r.S.Year).Ok);
                var s = r.Svc.GetAssessment(r.T, r.Enrollment);
                Assert.False(s.Context.Writable);
                Assert.Equal(SchoolErrors.YearClosed, s.Context.LockReason);
                Assert.Single(s.Cells); // history stays readable

                Assert.Equal(YearCorrectionResult.Success, h.Sm.BeginYearCorrection(r.T, Gen.Ticket(h, SecurityIntent.YearCorrection), r.S.Year, "اصلاح آزمایشی"));
                Assert.Equal(SchoolErrors.YearClosed, r.SaveSheet(1).Error);
                Assert.Equal(SchoolErrors.YearClosed, r.Svc.SaveSeasons(r.T, r.Enrollment, new SeasonInput { ExpectedVersion = 0 }).Error);
                Assert.Equal(SchoolErrors.YearClosed, r.Svc.SaveVisits(r.T, r.Enrollment, new VisitInput { ExpectedVersion = 0, Visit = "x" }).Error);
                Assert.Equal(SchoolErrors.YearClosed, r.Svc.SaveTalents(r.T, r.Enrollment, new TalentInput { ExpectedVersion = 0, Completed = true }).Error);
                var e = r.Enrollment.ToString("D");
                Assert.Contains("record_locked", r.S.RawWrite("INSERT INTO visit_record(enrollment_id, visit_text) VALUES ($e,'x');", ("$e", e)));
                Assert.Contains("record_locked", r.S.RawWrite("UPDATE assessment_entry SET level=1;"));
                Assert.Contains("record_locked", r.S.RawWrite("DELETE FROM assessment_entry;"));
                Assert.Contains("record_locked", r.S.RawWrite("UPDATE record_section SET version=9;"));
                Assert.Null(r.S.RawWrite("UPDATE enrollment SET notes='x' WHERE id=$e;", ("$e", e))); // the correction still covers the enrollment row
                Assert.True(h.Sm.EndYearCorrection(r.T));
                Assert.Single(r.Svc.GetAssessment(r.T, r.Enrollment).Cells);
            }
        }

        [Fact]
        public void Draft_years_removed_enrollments_and_deleted_students_are_not_writable()
        {
            using (var h = new Harness().Setup())
            {
                var r = new Rec(h);
                var next = Sch.Ok(r.Svc.CreateYear(r.T, 1406));
                var k = Sch.Ok(r.Svc.CreateClass(r.T, next, 1, "101", "اول", null));
                var other = Sch.Ok(r.Svc.CreateStudent(r.T, Sch.Person("دیگر", "نمونه"), r.S.In(k, next)));
                var draftEnrollment = r.S.EnrollmentOf(other, next);
                Assert.Equal(SchoolErrors.RecordYearNotActive, r.Svc.SaveVisits(r.T, draftEnrollment, new VisitInput { ExpectedVersion = 0, Visit = "x" }).Error);
                Assert.Contains("record_locked", r.S.RawWrite("INSERT INTO visit_record(enrollment_id, visit_text) VALUES ($e,'x');", ("$e", draftEnrollment.ToString("D"))));

                Assert.True(r.Svc.SaveVisits(r.T, r.Enrollment, new VisitInput { ExpectedVersion = 0, Visit = "پیش از حذف" }).Ok);
                Assert.True(r.Svc.RemoveEnrollment(r.T, r.Enrollment).Ok);
                Assert.Equal(SchoolErrors.EnrollmentRemoved, r.Svc.SaveVisits(r.T, r.Enrollment, new VisitInput { ExpectedVersion = 1 }).Error);
                Assert.Contains("record_locked", r.S.RawWrite("DELETE FROM visit_record;"));
                Assert.Equal("پیش از حذف", r.Svc.GetVisits(r.T, r.Enrollment).Visit);

                Assert.True(r.Svc.DeleteStudent(r.T, r.Student).Ok);
                Assert.Equal(SchoolErrors.StudentDeleted, r.Svc.GetVisits(r.T, r.Enrollment).Context.LockReason);
                Assert.True(r.Svc.RestoreStudent(r.T, r.Student).Ok);
                Assert.True(r.Svc.RestoreEnrollment(r.T, r.Enrollment).Ok);
                Assert.True(r.Svc.SaveVisits(r.T, r.Enrollment, new VisitInput { ExpectedVersion = 1, Visit = "پس از بازگردانی" }).Ok);

                // A record of a student in the recycle bin is not visible to an account that may not restore students.
                Assert.True(r.Svc.RemoveEnrollment(r.T, r.Enrollment).Ok);
                Assert.True(r.Svc.DeleteStudent(r.T, r.Student).Ok);
                SecurityFlowTestsAccess.AddSignedInDelegate(h, Permissions.StudentView, Permissions.VisitView);
                Assert.Null(r.Svc.GetVisits(r.T, r.Enrollment));
                Assert.Null(r.Svc.GetVisits(r.T, Guid.NewGuid()));
                Assert.Equal("1", r.S.Sql1("SELECT count(*) FROM visit_record;"));
            }
        }

        [Fact]
        public void Promotion_copies_no_phase_4_record()
        {
            using (var h = new Harness().Setup())
            {
                var r = new Rec(h);
                Assert.True(r.Svc.ApplyTalentPreset(r.T).Ok);
                var option = r.Svc.ListTalentCatalog(r.T)[0].Options[0].Id;
                Assert.True(r.SaveSheet(0, Rec.Cell(r.Quran, r.Periods[0], AssessmentLevel.Good)).Ok);
                Assert.True(r.Svc.SaveSeasons(r.T, r.Enrollment, new SeasonInput { ExpectedVersion = 0, Entries = { new SeasonEntry { Season = Season.Fall, Text = "پاییز" } } }).Ok);
                Assert.True(r.Svc.SaveVisits(r.T, r.Enrollment, new VisitInput { ExpectedVersion = 0, FollowUp = "پیگیری" }).Ok);
                Assert.True(r.Svc.SaveTalents(r.T, r.Enrollment, new TalentInput { ExpectedVersion = 0, Completed = true, Selected = { option } }).Ok);
                var tables = new[] { "record_section", "assessment_entry", "assessment_remark", "assessment_summary", "season_status", "visit_record", "talent_form", "talent_selection" };
                var before = string.Concat(tables.Select(t => r.S.Sql1("SELECT count(*) FROM " + t + ";") + ","));

                var next = Sch.Ok(r.Svc.CreateYear(r.T, 1406));
                var k = Sch.Ok(r.Svc.CreateClass(r.T, next, 2, "201", "دوم", null));
                Assert.True(r.Svc.CommitPromotion(r.T, Guid.NewGuid(), r.S.Year, next, new List<PromotionRequestInput>
                    { new PromotionRequestInput { SourceEnrollmentId = r.Enrollment, Decision = PromotionDecision.Promote, TargetClassId = k } }).Ok);
                var target = r.S.EnrollmentOf(r.Student, next);
                Assert.Equal(before, string.Concat(tables.Select(t => r.S.Sql1("SELECT count(*) FROM " + t + ";") + ",")));
                foreach (var t in tables)
                    Assert.Equal("0", r.S.Sql1("SELECT count(*) FROM " + t + " WHERE enrollment_id='" + target.ToString("D") + "';"));
                Assert.False(r.Svc.GetTalents(r.T, target).Completed);
            }
        }

        // ------------------------------------------------------------------ source fidelity

        [Fact]
        public void Every_source_field_is_mapped_exactly_once_and_unknown_fields_are_isolated_not_invented()
        {
            var doc = FindRepoFile("docs", "phase-00", "SOURCE-FIELD-MAP.md");
            Assert.NotNull(doc); // the map is part of the repository
            var ids = System.IO.File.ReadAllLines(doc)
                .Select(l => System.Text.RegularExpressions.Regex.Match(l, @"^\| (EDU-[A-Z0-9-]+|PRF-[A-Z/-]+|SIG-[A-Z]+|TAL-[A-Z]+) \|"))
                .Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();
            Assert.Equal(39, ids.Count);
            Assert.Equal(ids.OrderBy(x => x, StringComparer.Ordinal), SourceFieldMap.All.Select(m => m.FieldId).OrderBy(x => x, StringComparer.Ordinal));
            Assert.Equal(SourceFieldMap.All.Count, SourceFieldMap.All.Select(m => m.FieldId).Distinct().Count());
            Assert.All(SourceFieldMap.All, m => Assert.False(string.IsNullOrWhiteSpace(m.Target)));
            // Fields whose source cells are empty in every sample are isolated, never given invented options.
            Assert.Equal(new[] { "EDU-BEHAV", "PRF-SEASON-FALL", "PRF-SEASON-SPRING", "PRF-SEASON-WINTER" },
                SourceFieldMap.All.Where(m => m.Status == SourceFieldStatus.Isolated).Select(m => m.FieldId).OrderBy(x => x, StringComparer.Ordinal));
            Assert.Equal(SourceFieldStatus.NotModelled, SourceFieldMap.Find("EDU-T0-R17").Status);
            Assert.Equal(SourceFieldStatus.Deferred, SourceFieldMap.Find("PRF-PHOTO").Status);
            // The two visit sections are separate columns.
            Assert.NotEqual(SourceFieldMap.Find("PRF-VISIT-FOLLOWUP").Target, SourceFieldMap.Find("PRF-VISIT-LOG").Target);
        }

        private static string FindRepoFile(params string[] parts)
        {
            for (var d = new System.IO.DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                var f = System.IO.Path.Combine(new[] { d.FullName }.Concat(parts).ToArray());
                if (System.IO.File.Exists(f)) return f;
            }
            return null;
        }

        // ------------------------------------------------------------------ privacy

        [Fact]
        public void Audit_holds_ids_sections_and_versions_only_and_no_record_text_is_stored_in_plaintext()
        {
            using (var h = new Harness().Setup())
            {
                var r = new Rec(h);
                Assert.True(r.Svc.ApplyTalentPreset(r.T).Ok);
                Assert.True(r.Svc.SaveAssessment(r.T, r.Enrollment, new AssessmentSheetInput
                    { ExpectedVersion = 0, Remarks = { [r.Quran] = "ملاحظه محرمانه" }, Behavior = "رفتار محرمانه", Analysis = "تحلیل محرمانه" }).Ok);
                Assert.True(r.Svc.SaveSeasons(r.T, r.Enrollment, new SeasonInput { ExpectedVersion = 0, Entries = { new SeasonEntry { Season = Season.Winter, Text = "زمستان محرمانه" } } }).Ok);
                Assert.True(r.Svc.SaveVisits(r.T, r.Enrollment, new VisitInput { ExpectedVersion = 0, FollowUp = "پیگیری محرمانه", Visit = "دیدار محرمانه" }).Ok);
                var option = r.Svc.ListTalentCatalog(r.T)[3].Options[2];
                Assert.True(r.Svc.SaveTalents(r.T, r.Enrollment, new TalentInput { ExpectedVersion = 0, Completed = true, Selected = { option.Id } }).Ok);
                var audit = h.Sm.ReadAudit(r.T, 500).Where(a => a.Kind == AuditKinds.RecordChange).ToList();
                Assert.Equal(4, audit.Count);
                Assert.All(audit, a => Assert.Equal(r.Enrollment.ToString("D"), a.Subject));
                Assert.Contains(audit, a => a.Detail == "assessment saved v1");
                var secrets = new[] { "محرمانه", option.Label, "دانش‌آموز" };
                foreach (var a in h.Sm.ReadAudit(r.T, 500))
                    foreach (var secret in secrets)
                        Assert.DoesNotContain(secret, (a.Subject ?? "") + "|" + (a.Detail ?? "") + "|" + (a.Outcome ?? ""));
                h.Sm.Lock(LockReason.Logout);
                Gen.AssertNoPlaintext(h, "ملاحظه محرمانه", "رفتار محرمانه", "تحلیل محرمانه", "زمستان محرمانه", "پیگیری محرمانه", "دیدار محرمانه");
            }
        }
    }
}
