using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;
using ParvNegar.Application.Security;
using ParvNegar.Domain;

namespace ParvNegar.Application.School
{
    /// <summary>
    /// Phase 4 annual student records: the educational assessment sheet, seasonal status, the two visit texts of the profile form
    /// and the talent/activity form. Identity, enrollment and guardians stay in the Phase 3B tables and are not duplicated.
    /// <para>
    /// Each section has its own view and edit permission; an edit needs the view permission as well and <see cref="Permissions.StudentView"/>.
    /// A record is writable only while its year is active, its enrollment current and its student not deleted (also enforced by
    /// schema 5 triggers). The Owner's correction of a closed year does not reach these records. Every save names the version it was
    /// based on and a stale save is refused. Audit details carry ids, section names and versions only.
    /// </para>
    /// </summary>
    public sealed partial class SchoolService
    {
        public const int MaxCellsPerSave = 2000;

        private static string[] Read(string view) => new[] { Permissions.StudentView, view };
        private static string[] Write(string view, string edit) => new[] { Permissions.StudentView, view, edit };

        // ------------------------------------------------------------------ assessment sheet

        public AssessmentSheet GetAssessment(SessionToken token, Guid enrollmentId)
        {
            bool deletedVisible = _sm.IsAuthorized(token, Permissions.StudentDeleteRestore);
            return Get(() => _sm.RunAll(token, Read(Permissions.AssessmentView), (c, tx, actor) =>
            {
                var ctx = Context(c, tx, enrollmentId, deletedVisible);
                var sheet = new AssessmentSheet { Context = ctx, Version = SectionVersion(c, tx, enrollmentId, RecordSection.Assessment) };
                sheet.Cells = Query(c, tx, "SELECT offering_id, period_id, level FROM assessment_entry WHERE enrollment_id=$e;",
                    r => new AssessmentCell { OfferingId = G(r.GetString(0)), PeriodId = G(r.GetString(1)), Level = (AssessmentLevel)r.GetInt32(2) }, ("$e", S(enrollmentId)));
                foreach (var (o, t) in Query(c, tx, "SELECT offering_id, remark FROM assessment_remark WHERE enrollment_id=$e;", r => (G(r.GetString(0)), r.GetString(1)), ("$e", S(enrollmentId))))
                    sheet.Remarks[o] = t;
                var sum = QueryOne(c, tx, "SELECT behavior_text, analysis_text FROM assessment_summary WHERE enrollment_id=$e;",
                    r => new[] { r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1) }, ("$e", S(enrollmentId)));
                sheet.Behavior = sum?[0]; sheet.Analysis = sum?[1];

                var usedOfferings = new HashSet<Guid>(sheet.Cells.Select(x => x.OfferingId).Concat(sheet.Remarks.Keys));
                var usedPeriods = new HashSet<Guid>(sheet.Cells.Select(x => x.PeriodId));
                sheet.Subjects = Query(c, tx, "SELECT id, subject_id, academic_year_id, grade, display_name, display_order, applicable, version, retired FROM subject_offering " +
                                              "WHERE academic_year_id=$y AND grade=$g ORDER BY retired, display_order, version;",
                    r => new SubjectOfferingInfo
                    {
                        Id = G(r.GetString(0)), SubjectId = G(r.GetString(1)), YearId = G(r.GetString(2)), Grade = r.GetInt32(3), Name = r.GetString(4),
                        Order = r.GetInt32(5), Applicable = r.GetInt64(6) == 1, Version = r.GetInt32(7), Retired = r.GetInt64(8) == 1,
                    }, ("$y", S(ctx.YearId)), ("$g", ctx.Grade)).Where(o => !o.Retired || usedOfferings.Contains(o.Id)).ToList();
                sheet.Periods = Periods(c, tx, ctx.YearId, true).Where(p => !p.Retired || usedPeriods.Contains(p.Id))
                    .OrderBy(p => p.Retired ? 1 : 0).ThenBy(p => p.Order).ThenBy(p => p.Version).ToList();
                return sheet;
            }));
        }

        public SchoolResult SaveAssessment(SessionToken token, Guid enrollmentId, AssessmentSheetInput input) =>
            Save(token, Write(Permissions.AssessmentView, Permissions.AssessmentEdit), enrollmentId, RecordSection.Assessment, input?.ExpectedVersion, (c, tx, ctx) =>
        {
            if (input.Cells == null || input.Remarks == null || input.Cells.Count > MaxCellsPerSave || input.Remarks.Count > MaxCellsPerSave)
                throw new SchoolException(SchoolErrors.RecordInput);
            var offerings = new HashSet<Guid>(Strings(c, tx, "SELECT id FROM subject_offering WHERE academic_year_id=$y AND grade=$g AND applicable=1 AND retired=0;",
                ("$y", S(ctx.YearId)), ("$g", ctx.Grade)).Select(G));
            var periods = new HashSet<Guid>(Strings(c, tx, "SELECT id FROM assessment_period WHERE academic_year_id=$y AND retired=0;", ("$y", S(ctx.YearId))).Select(G));
            var wanted = new Dictionary<(Guid, Guid), int>();
            foreach (var cell in input.Cells)
            {
                if (cell == null || !StudentRecordRules.IsLevel((int)cell.Level)) throw new SchoolException(SchoolErrors.RecordInput);
                if (!offerings.Contains(cell.OfferingId) || !periods.Contains(cell.PeriodId)) throw new SchoolException(SchoolErrors.RecordReference);
                if (wanted.ContainsKey((cell.OfferingId, cell.PeriodId))) throw new SchoolException(SchoolErrors.RecordInput);
                wanted[(cell.OfferingId, cell.PeriodId)] = (int)cell.Level;
            }
            var remarks = new Dictionary<Guid, string>();
            foreach (var kv in input.Remarks)
            {
                if (!offerings.Contains(kv.Key)) throw new SchoolException(SchoolErrors.RecordReference);
                var t = Text(kv.Value, StudentRecordRules.MaxRemark);
                if (t != null) remarks[kv.Key] = t;
            }
            var behavior = Text(input.Behavior, StudentRecordRules.MaxBehavior);
            var analysis = Text(input.Analysis, StudentRecordRules.MaxAnalysis);

            // Current cells: delete what is no longer wanted, then upsert. Rows of retired versions are history and stay as they are.
            var current = Query(c, tx, "SELECT a.offering_id, a.period_id FROM assessment_entry a JOIN subject_offering o ON o.id = a.offering_id " +
                                       "JOIN assessment_period p ON p.id = a.period_id WHERE a.enrollment_id=$e AND o.retired=0 AND o.applicable=1 AND p.retired=0;",
                r => (G(r.GetString(0)), G(r.GetString(1))), ("$e", S(ctx.EnrollmentId)));
            foreach (var k in current.Where(k => !wanted.ContainsKey(k)))
                Exec(c, tx, "DELETE FROM assessment_entry WHERE enrollment_id=$e AND offering_id=$o AND period_id=$p;", ("$e", S(ctx.EnrollmentId)), ("$o", S(k.Item1)), ("$p", S(k.Item2)));
            foreach (var kv in wanted)
                Exec(c, tx, "INSERT INTO assessment_entry(enrollment_id, offering_id, period_id, level) VALUES ($e,$o,$p,$l) " +
                            "ON CONFLICT(enrollment_id, offering_id, period_id) DO UPDATE SET level=excluded.level WHERE level <> excluded.level;",
                    ("$e", S(ctx.EnrollmentId)), ("$o", S(kv.Key.Item1)), ("$p", S(kv.Key.Item2)), ("$l", kv.Value));

            var currentRemarks = Strings(c, tx, "SELECT r.offering_id FROM assessment_remark r JOIN subject_offering o ON o.id = r.offering_id " +
                                                "WHERE r.enrollment_id=$e AND o.retired=0 AND o.applicable=1;", ("$e", S(ctx.EnrollmentId))).Select(G);
            foreach (var o in currentRemarks.Where(o => !remarks.ContainsKey(o)).ToList())
                Exec(c, tx, "DELETE FROM assessment_remark WHERE enrollment_id=$e AND offering_id=$o;", ("$e", S(ctx.EnrollmentId)), ("$o", S(o)));
            foreach (var kv in remarks)
                Exec(c, tx, "INSERT INTO assessment_remark(enrollment_id, offering_id, remark) VALUES ($e,$o,$r) " +
                            "ON CONFLICT(enrollment_id, offering_id) DO UPDATE SET remark=excluded.remark WHERE remark <> excluded.remark;",
                    ("$e", S(ctx.EnrollmentId)), ("$o", S(kv.Key)), ("$r", kv.Value));

            if (behavior == null && analysis == null)
                Exec(c, tx, "DELETE FROM assessment_summary WHERE enrollment_id=$e;", ("$e", S(ctx.EnrollmentId)));
            else
                Exec(c, tx, "INSERT INTO assessment_summary(enrollment_id, behavior_text, analysis_text) VALUES ($e,$b,$a) " +
                            "ON CONFLICT(enrollment_id) DO UPDATE SET behavior_text=excluded.behavior_text, analysis_text=excluded.analysis_text;",
                    ("$e", S(ctx.EnrollmentId)), ("$b", (object)behavior ?? DBNull.Value), ("$a", (object)analysis ?? DBNull.Value));
        });

        // ------------------------------------------------------------------ seasonal status

        public SeasonRecord GetSeasons(SessionToken token, Guid enrollmentId)
        {
            bool deletedVisible = _sm.IsAuthorized(token, Permissions.StudentDeleteRestore);
            return Get(() => _sm.RunAll(token, Read(Permissions.SeasonView), (c, tx, actor) =>
            {
                var ctx = Context(c, tx, enrollmentId, deletedVisible);
                return new SeasonRecord
                {
                    Context = ctx, Version = SectionVersion(c, tx, enrollmentId, RecordSection.Seasons),
                    Entries = Query(c, tx, "SELECT season, state, status_text FROM season_status WHERE enrollment_id=$e ORDER BY season;",
                        r => new SeasonEntry { Season = (Season)r.GetInt32(0), NotApplicable = r.GetInt32(1) == 2, Text = r.IsDBNull(2) ? null : r.GetString(2) },
                        ("$e", S(enrollmentId))),
                };
            }));
        }

        /// <summary>Seasons not listed (or listed with empty text and not "not applicable") become unset.</summary>
        public SchoolResult SaveSeasons(SessionToken token, Guid enrollmentId, SeasonInput input) =>
            Save(token, Write(Permissions.SeasonView, Permissions.SeasonEdit), enrollmentId, RecordSection.Seasons, input?.ExpectedVersion, (c, tx, ctx) =>
        {
            if (input.Entries == null || input.Entries.Count > 3) throw new SchoolException(SchoolErrors.RecordInput);
            var wanted = new Dictionary<int, (int state, string text)>();
            foreach (var e in input.Entries)
            {
                if (e == null || !StudentRecordRules.IsSeason((int)e.Season) || wanted.ContainsKey((int)e.Season)) throw new SchoolException(SchoolErrors.RecordInput);
                if (e.NotApplicable) { if (!string.IsNullOrWhiteSpace(e.Text)) throw new SchoolException(SchoolErrors.RecordInput); wanted[(int)e.Season] = (2, null); continue; }
                var t = Text(e.Text, StudentRecordRules.MaxSeasonText);
                if (t != null) wanted[(int)e.Season] = (1, t);
            }
            for (int season = 1; season <= 3; season++)
            {
                if (!wanted.TryGetValue(season, out var v))
                    Exec(c, tx, "DELETE FROM season_status WHERE enrollment_id=$e AND season=$s;", ("$e", S(ctx.EnrollmentId)), ("$s", season));
                else
                    Exec(c, tx, "INSERT INTO season_status(enrollment_id, season, state, status_text) VALUES ($e,$s,$st,$t) " +
                                "ON CONFLICT(enrollment_id, season) DO UPDATE SET state=excluded.state, status_text=excluded.status_text;",
                        ("$e", S(ctx.EnrollmentId)), ("$s", season), ("$st", v.state), ("$t", (object)v.text ?? DBNull.Value));
            }
        });

        // ------------------------------------------------------------------ visits

        public VisitRecord GetVisits(SessionToken token, Guid enrollmentId)
        {
            bool deletedVisible = _sm.IsAuthorized(token, Permissions.StudentDeleteRestore);
            return Get(() => _sm.RunAll(token, Read(Permissions.VisitView), (c, tx, actor) =>
            {
                var ctx = Context(c, tx, enrollmentId, deletedVisible);
                var v = QueryOne(c, tx, "SELECT follow_up_text, visit_text FROM visit_record WHERE enrollment_id=$e;",
                    r => new[] { r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1) }, ("$e", S(enrollmentId)));
                return new VisitRecord { Context = ctx, Version = SectionVersion(c, tx, enrollmentId, RecordSection.Visits), FollowUp = v?[0], Visit = v?[1] };
            }));
        }

        public SchoolResult SaveVisits(SessionToken token, Guid enrollmentId, VisitInput input) =>
            Save(token, Write(Permissions.VisitView, Permissions.VisitEdit), enrollmentId, RecordSection.Visits, input?.ExpectedVersion, (c, tx, ctx) =>
        {
            var follow = Text(input.FollowUp, StudentRecordRules.MaxVisitText);
            var visit = Text(input.Visit, StudentRecordRules.MaxVisitText);
            if (follow == null && visit == null)
                Exec(c, tx, "DELETE FROM visit_record WHERE enrollment_id=$e;", ("$e", S(ctx.EnrollmentId)));
            else
                Exec(c, tx, "INSERT INTO visit_record(enrollment_id, follow_up_text, visit_text) VALUES ($e,$f,$v) " +
                            "ON CONFLICT(enrollment_id) DO UPDATE SET follow_up_text=excluded.follow_up_text, visit_text=excluded.visit_text;",
                    ("$e", S(ctx.EnrollmentId)), ("$f", (object)follow ?? DBNull.Value), ("$v", (object)visit ?? DBNull.Value));
        });

        // ------------------------------------------------------------------ talent form

        public TalentRecord GetTalents(SessionToken token, Guid enrollmentId)
        {
            bool deletedVisible = _sm.IsAuthorized(token, Permissions.StudentDeleteRestore);
            return Get(() => _sm.RunAll(token, Read(Permissions.TalentView), (c, tx, actor) =>
            {
                var ctx = Context(c, tx, enrollmentId, deletedVisible);
                var rec = new TalentRecord
                {
                    Context = ctx, Version = SectionVersion(c, tx, enrollmentId, RecordSection.Talents),
                    Completed = Count(c, tx, "SELECT count(*) FROM talent_form WHERE enrollment_id=$e;", ("$e", S(enrollmentId))) == 1,
                    Selected = new HashSet<Guid>(Strings(c, tx, "SELECT option_id FROM talent_selection WHERE enrollment_id=$e;", ("$e", S(enrollmentId))).Select(G)),
                };
                rec.Catalog = TalentCatalog(c, tx, true)
                    .Select(k => { k.Options = k.Options.Where(o => (!o.Retired && !k.Retired) || rec.Selected.Contains(o.Id)).ToList(); return k; })
                    .Where(k => k.Options.Count > 0 || !k.Retired).ToList();
                return rec;
            }));
        }

        /// <summary>
        /// <see cref="TalentInput.Completed"/> = false returns the form to "not started" (only possible while it holds no selection of a
        /// retired value). True records a completed form, with or without selections. Selections of retired values are kept.
        /// </summary>
        public SchoolResult SaveTalents(SessionToken token, Guid enrollmentId, TalentInput input) =>
            Save(token, Write(Permissions.TalentView, Permissions.TalentEdit), enrollmentId, RecordSection.Talents, input?.ExpectedVersion, (c, tx, ctx) =>
        {
            if (input.Selected == null || input.Selected.Count > MaxCellsPerSave) throw new SchoolException(SchoolErrors.RecordInput);
            var wanted = new HashSet<Guid>(input.Selected);
            if (wanted.Count != input.Selected.Count || (!input.Completed && wanted.Count > 0)) throw new SchoolException(SchoolErrors.RecordInput);
            var current = new HashSet<Guid>(Strings(c, tx, "SELECT o.id FROM talent_option o JOIN talent_category k ON k.id = o.category_id WHERE o.retired=0 AND k.retired=0;").Select(G));
            if (wanted.Any(o => !current.Contains(o))) throw new SchoolException(SchoolErrors.RecordReference);

            var held = Strings(c, tx, "SELECT option_id FROM talent_selection WHERE enrollment_id=$e;", ("$e", S(ctx.EnrollmentId))).Select(G).ToList();
            foreach (var o in held.Where(o => current.Contains(o) && !wanted.Contains(o)))
                Exec(c, tx, "DELETE FROM talent_selection WHERE enrollment_id=$e AND option_id=$o;", ("$e", S(ctx.EnrollmentId)), ("$o", S(o)));
            if (!input.Completed)
            {
                if (held.Any(o => !current.Contains(o))) throw new SchoolException(SchoolErrors.RecordReference);
                Exec(c, tx, "DELETE FROM talent_form WHERE enrollment_id=$e;", ("$e", S(ctx.EnrollmentId)));
                return;
            }
            Exec(c, tx, "INSERT INTO talent_form(enrollment_id, completed_utc) VALUES ($e,$t) ON CONFLICT(enrollment_id) DO NOTHING;", ("$e", S(ctx.EnrollmentId)), ("$t", Now()));
            foreach (var o in wanted.Where(o => !held.Contains(o)))
                Exec(c, tx, "INSERT INTO talent_selection(enrollment_id, option_id) VALUES ($e,$o);", ("$e", S(ctx.EnrollmentId)), ("$o", S(o)));
        });

        // ------------------------------------------------------------------ talent catalog (Owner)

        private static readonly string[] TalentCatalogReaders = { Permissions.TalentView, Permissions.TalentCatalog };

        public IReadOnlyList<TalentCategoryInfo> ListTalentCatalog(SessionToken token, bool includeRetired = false) => _sm.RunAny(token, TalentCatalogReaders, (c, tx, actor) =>
            TalentCatalog(c, tx, includeRetired));

        public SchoolResult AddTalentCategory(SessionToken token, string label) => Do(token, Permissions.TalentCatalog, (c, tx, actor) =>
        {
            var id = InsertCategory(c, tx, Name(label, StudentRecordRules.MaxTalentCategoryLabel, SchoolErrors.NameRequired));
            _sm.AuditInRun(tx, AuditKinds.TalentCatalog, actor, S(id), "success", "category-added");
            return id;
        });

        public SchoolResult AddTalentOption(SessionToken token, Guid categoryId, string label) => Do(token, Permissions.TalentCatalog, (c, tx, actor) =>
        {
            Require(Count(c, tx, "SELECT count(*) FROM talent_category WHERE id=$i AND retired=0;", ("$i", S(categoryId))) == 1);
            var id = InsertOption(c, tx, categoryId, Name(label, StudentRecordRules.MaxTalentLabel, SchoolErrors.NameRequired));
            _sm.AuditInRun(tx, AuditKinds.TalentCatalog, actor, S(id), "success", "option-added");
            return id;
        });

        /// <summary>A referenced value keeps its label (also a trigger): retire it and add a new one instead.</summary>
        public SchoolResult RenameTalentCategory(SessionToken token, Guid id, string label) => Do(token, Permissions.TalentCatalog, (c, tx, actor) =>
        {
            var l = Name(label, StudentRecordRules.MaxTalentCategoryLabel, SchoolErrors.NameRequired);
            if (Count(c, tx, "SELECT count(*) FROM talent_selection s JOIN talent_option o ON o.id = s.option_id WHERE o.category_id=$i;", ("$i", S(id))) > 0)
                throw new SchoolException(SchoolErrors.CatalogReferenced);
            Require(Exec(c, tx, "UPDATE talent_category SET label=$l, updated_utc=$t WHERE id=$i AND retired=0;", ("$l", l), ("$t", Now()), ("$i", S(id))) == 1);
            _sm.AuditInRun(tx, AuditKinds.TalentCatalog, actor, S(id), "success", "category-renamed");
            return id;
        });

        public SchoolResult RenameTalentOption(SessionToken token, Guid id, string label) => Do(token, Permissions.TalentCatalog, (c, tx, actor) =>
        {
            var l = Name(label, StudentRecordRules.MaxTalentLabel, SchoolErrors.NameRequired);
            if (Count(c, tx, "SELECT count(*) FROM talent_selection WHERE option_id=$i;", ("$i", S(id))) > 0) throw new SchoolException(SchoolErrors.CatalogReferenced);
            Require(Exec(c, tx, "UPDATE talent_option SET label=$l, updated_utc=$t WHERE id=$i AND retired=0;", ("$l", l), ("$t", Now()), ("$i", S(id))) == 1);
            _sm.AuditInRun(tx, AuditKinds.TalentCatalog, actor, S(id), "success", "option-renamed");
            return id;
        });

        public SchoolResult RetireTalentCategory(SessionToken token, Guid id) => Do(token, Permissions.TalentCatalog, (c, tx, actor) =>
        {
            Require(Exec(c, tx, "UPDATE talent_category SET retired=1, updated_utc=$t WHERE id=$i AND retired=0;", ("$t", Now()), ("$i", S(id))) == 1);
            _sm.AuditInRun(tx, AuditKinds.TalentCatalog, actor, S(id), "success", "category-retired");
            return id;
        });

        public SchoolResult RetireTalentOption(SessionToken token, Guid id) => Do(token, Permissions.TalentCatalog, (c, tx, actor) =>
        {
            Require(Exec(c, tx, "UPDATE talent_option SET retired=1, updated_utc=$t WHERE id=$i AND retired=0;", ("$t", Now()), ("$i", S(id))) == 1);
            _sm.AuditInRun(tx, AuditKinds.TalentCatalog, actor, S(id), "success", "option-retired");
            return id;
        });

        public SchoolResult MoveTalentCategory(SessionToken token, Guid id, int newOrder) => Do(token, Permissions.TalentCatalog, (c, tx, actor) =>
        {
            Require(Count(c, tx, "SELECT count(*) FROM talent_category WHERE id=$i AND retired=0;", ("$i", S(id))) == 1);
            Reorder(c, tx, "talent_category", "retired=0", null, id, newOrder);
            _sm.AuditInRun(tx, AuditKinds.TalentCatalog, actor, S(id), "success", "category-moved");
            return id;
        });

        public SchoolResult MoveTalentOption(SessionToken token, Guid id, int newOrder) => Do(token, Permissions.TalentCatalog, (c, tx, actor) =>
        {
            var cat = One(c, tx, "SELECT category_id FROM talent_option WHERE id=$i AND retired=0;", ("$i", S(id)));
            Require(cat != null);
            Reorder(c, tx, "talent_option", "retired=0 AND category_id=$y", G(cat), id, newOrder);
            _sm.AuditInRun(tx, AuditKinds.TalentCatalog, actor, S(id), "success", "option-moved");
            return id;
        });

        /// <summary>
        /// Applies the SRS §6 transcription as an editable starting point. Only into an empty catalog: it never merges with or
        /// replaces values the Owner has already configured.
        /// </summary>
        public SchoolResult ApplyTalentPreset(SessionToken token) => Do(token, Permissions.TalentCatalog, (c, tx, actor) =>
        {
            if (Count(c, tx, "SELECT count(*) FROM talent_category;") != 0) throw new SchoolException(SchoolErrors.CatalogNotEmpty);
            Guid first = Guid.Empty;
            foreach (var (category, options) in TalentCatalogPreset.SourceTranscription)
            {
                var k = InsertCategory(c, tx, category);
                if (first == Guid.Empty) first = k;
                foreach (var o in options) InsertOption(c, tx, k, o);
            }
            _sm.AuditInRun(tx, AuditKinds.TalentCatalog, actor, null, "success", "preset-applied");
            return first;
        });

        // ------------------------------------------------------------------ helpers

        /// <summary>Reads return null for an unknown enrollment (or one of a student in the recycle bin the caller may not see).</summary>
        private static T Get<T>(Func<T> read) where T : class
        {
            try { return read(); }
            catch (SchoolException e) when (e.Code == SchoolErrors.NotFound) { return null; }
        }

        private Guid InsertCategory(SqliteConnection c, SqliteTransaction tx, string label)
        {
            var id = Guid.NewGuid();
            Exec(c, tx, "INSERT INTO talent_category(id, school_id, label, display_order, retired, created_utc, updated_utc) VALUES ($i,$s,$l,$o,0,$t,$t);",
                ("$i", S(id)), ("$s", S(SchoolId(c, tx))), ("$l", label), ("$o", NextOrder(c, tx, "talent_category", "1=1", null)), ("$t", Now()));
            return id;
        }

        private Guid InsertOption(SqliteConnection c, SqliteTransaction tx, Guid categoryId, string label)
        {
            var id = Guid.NewGuid();
            Exec(c, tx, "INSERT INTO talent_option(id, category_id, label, display_order, retired, created_utc, updated_utc) VALUES ($i,$k,$l,$o,0,$t,$t);",
                ("$i", S(id)), ("$k", S(categoryId)), ("$l", label), ("$o", NextOrder(c, tx, "talent_option", "category_id=$y", categoryId)), ("$t", Now()));
            return id;
        }

        private static List<TalentCategoryInfo> TalentCatalog(SqliteConnection c, SqliteTransaction tx, bool includeRetired)
        {
            var cats = Query(c, tx, "SELECT id, label, display_order, retired FROM talent_category WHERE ($all = 1 OR retired = 0) ORDER BY retired, display_order, id;",
                r => new TalentCategoryInfo { Id = G(r.GetString(0)), Label = r.GetString(1), Order = r.GetInt32(2), Retired = r.GetInt64(3) == 1 }, ("$all", includeRetired ? 1 : 0));
            var byId = cats.ToDictionary(k => k.Id);
            foreach (var o in Query(c, tx, "SELECT o.id, o.category_id, o.label, o.display_order, o.retired, EXISTS (SELECT 1 FROM talent_selection s WHERE s.option_id = o.id) " +
                                           "FROM talent_option o WHERE ($all = 1 OR o.retired = 0) ORDER BY o.retired, o.display_order, o.id;",
                r => new TalentOptionInfo
                {
                    Id = G(r.GetString(0)), CategoryId = G(r.GetString(1)), Label = r.GetString(2), Order = r.GetInt32(3), Retired = r.GetInt64(4) == 1, Referenced = r.GetInt64(5) == 1,
                }, ("$all", includeRetired ? 1 : 0)))
                if (byId.TryGetValue(o.CategoryId, out var k)) k.Options.Add(o);
            return cats;
        }

        /// <summary>
        /// Shared save path: every listed permission, a writable context, the optimistic version check, the section content, the version
        /// bump and one audit record, all in one transaction. Any failure rolls the whole save back.
        /// </summary>
        private SchoolResult Save(SessionToken token, string[] permissions, Guid enrollmentId, RecordSection section, int? expectedVersion,
                                  Action<SqliteConnection, SqliteTransaction, RecordContext> write)
        {
            if (!expectedVersion.HasValue) return SchoolResult.Fail(SchoolErrors.RecordInput);
            int saved = 0;
            try
            {
                var id = _sm.RunAll(token, permissions, (c, tx, actor) =>
                {
                    var ctx = Context(c, tx, enrollmentId, false);
                    if (ctx.LockReason != null) throw new SchoolException(ctx.LockReason);
                    int current = SectionVersion(c, tx, enrollmentId, section);
                    if (current != expectedVersion.Value) throw new SchoolException(SchoolErrors.RecordStale);
                    write(c, tx, ctx);
                    saved = current + 1;
                    Exec(c, tx, "INSERT INTO record_section(enrollment_id, section, version, updated_utc, updated_by) VALUES ($e,$s,$v,$t,$a) " +
                                "ON CONFLICT(enrollment_id, section) DO UPDATE SET version=excluded.version, updated_utc=excluded.updated_utc, updated_by=excluded.updated_by " +
                                "WHERE version = $old;",
                        ("$e", S(enrollmentId)), ("$s", (int)section), ("$v", saved), ("$t", Now()), ("$a", S(actor)), ("$old", current));
                    if (SectionVersion(c, tx, enrollmentId, section) != saved) throw new SchoolException(SchoolErrors.RecordStale);
                    _sm.AuditInRun(tx, AuditKinds.RecordChange, actor, S(enrollmentId), "success", SectionName(section) + " saved v" + saved);
                    return enrollmentId;
                });
                return SchoolResult.Saved(id, saved);
            }
            catch (SchoolException e) { return SchoolResult.Fail(e.Code, e.Id); }
            catch (DomainException e) { return SchoolResult.Fail(MapDomain(e.Code)); }
            catch (SqliteException e) when (e.SqliteErrorCode == 19) { return SchoolResult.Fail(MapConstraint(e.Message)); }
        }

        private static string SectionName(RecordSection s) =>
            s == RecordSection.Assessment ? "assessment" : s == RecordSection.Seasons ? "seasons" : s == RecordSection.Visits ? "visits" : "talents";

        private static int SectionVersion(SqliteConnection c, SqliteTransaction tx, Guid enrollmentId, RecordSection section) =>
            Count(c, tx, "SELECT COALESCE((SELECT version FROM record_section WHERE enrollment_id=$e AND section=$s), 0);", ("$e", S(enrollmentId)), ("$s", (int)section));

        /// <summary>
        /// The enrollment the record belongs to. A record of a student in the recycle bin is visible only to accounts that may restore
        /// students; to everyone else it does not exist.
        /// </summary>
        private static RecordContext Context(SqliteConnection c, SqliteTransaction tx, Guid enrollmentId, bool deletedVisible)
        {
            var ctx = QueryOne(c, tx, "SELECT e.id, e.student_id, e.academic_year_id, e.grade, y.state, e.removed_utc IS NOT NULL, s.deleted_utc IS NOT NULL " +
                                      "FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id WHERE e.id=$e;",
                r => new RecordContext
                {
                    EnrollmentId = G(r.GetString(0)), StudentId = G(r.GetString(1)), YearId = G(r.GetString(2)), Grade = r.GetInt32(3),
                    YearState = (AcademicYearState)r.GetInt32(4), EnrollmentRemoved = r.GetInt64(5) == 1, StudentDeleted = r.GetInt64(6) == 1,
                }, ("$e", S(enrollmentId))) ?? throw new SchoolException(SchoolErrors.NotFound);
            if (ctx.StudentDeleted && !deletedVisible) throw new SchoolException(SchoolErrors.NotFound);
            ctx.LockReason = ctx.StudentDeleted ? SchoolErrors.StudentDeleted
                : ctx.EnrollmentRemoved ? SchoolErrors.EnrollmentRemoved
                : ctx.YearState == AcademicYearState.Closed ? SchoolErrors.YearClosed
                : ctx.YearState != AcademicYearState.Active ? SchoolErrors.RecordYearNotActive : null;
            return ctx;
        }

        private static string Text(string text, int max)
        {
            var t = PersianText.NormalizeMultiline(text);
            if (t != null && t.Length > max) throw new SchoolException(SchoolErrors.RecordTextTooLong);
            return t;
        }
    }
}
