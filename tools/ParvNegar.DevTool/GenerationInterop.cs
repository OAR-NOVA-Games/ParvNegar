using System;
using System.IO;
using System.Linq;
using System.Text;
using ParvNegar.Application.Security;
using ParvNegar.Licensing;
using ParvNegar.Security;

namespace ParvNegar.DevTool
{
    /// <summary>
    /// Cross-edition Phase 3A checks (PHASE-03A-DESIGN §14): every build creates, rotates, interrupts, resumes,
    /// transfers and verifies key generations of installations made by the other builds. Synthetic installations
    /// under the artifacts folder only, a test trust anchor created for the run, real DPAPI LocalMachine and real
    /// device signals of this computer. Passwords are read from synthetic files written by the script.
    /// Output: one tab-separated line per check, "GEN_&lt;step&gt;\tPASS|FAIL\tdetail". Exit code = failures.
    /// </summary>
    internal static class GenerationInterop
    {
        private const string OwnerUser = "owner.synthetic";
        private const string DeputyUser = "deputy.synthetic";
        private const string HeirUser = "heir.synthetic";

        private static string Edition => Program.Edition.StartsWith("legacy", StringComparison.Ordinal) ? "legacy" : "modern";

        private static SessionManager Open(string root, string anchors)
        {
            var bytes = File.ReadAllBytes(anchors);
            // Test anchors (cross-edition runs) or the development anchors of the UI smoke build (Config/trust/Development.json).
            TrustStore trust;
            try { trust = TrustStore.Load(bytes, TrustEnvironment.Test); }
            catch (LicenseFormatException) { trust = TrustStore.Load(bytes, TrustEnvironment.Development); }
            return new SessionManager(new InstallationPaths(root), trust, new WindowsDeviceSignals(), new DpapiLocalMachineProtector(), new SystemClock(),
                new SessionOptions { Edition = Edition, Architecture = Environment.Is64BitProcess ? "x64" : "x86", Kdf = Program.Kdf });
        }

        /// <summary>Sign-in that honours the product's throttle once (a failed attempt leaves a short, whole-second wait).</summary>
        private static AuthOutcome LoginWait(SessionManager sm, string user, string pw)
        {
            var r = sm.Login(user, pw);
            if (r.Result != AuthResult.Throttled || r.RetryAfter > TimeSpan.FromSeconds(10)) return r;
            System.Threading.Thread.Sleep(r.RetryAfter + TimeSpan.FromMilliseconds(200));
            return sm.Login(user, pw);
        }

        private static string Read(string f) => File.ReadAllText(f, Encoding.UTF8).Trim();

        private static int Line(string step, bool ok, string detail)
        {
            Console.WriteLine("GEN_" + step + "\t" + (ok ? "PASS" : "FAIL") + "\t" + Program.Edition + " " + detail);
            return ok ? 0 : 1;
        }

        public static int Run(string[] a)
        {
            var cmd = a[0];
            var root = Path.GetFullPath(a[1]);
            var anchors = Path.GetFullPath(a[2]);
            using (var sm = Open(root, anchors))
            {
                switch (cmd)
                {
                    case "gen-request":
                    {
                        File.WriteAllBytes(a[3], sm.GenerateActivationRequest(out var req));
                        return Line("REQUEST", true, req.RequestId);
                    }
                    case "gen-setup":
                    {
                        // a: root anchors license provisioning bootstrapFile ownerPwFile deputyPwFile rkOut
                        var lic = sm.ImportLicense(File.ReadAllBytes(a[3]));
                        if (!lic.IsValid) return Line("SETUP", false, "license " + lic.Status);
                        if (!sm.LoadProvisioning(File.ReadAllBytes(a[4])).Ok) return Line("SETUP", false, "provisioning");
                        var r = sm.CompleteSetup(Read(a[5]), Read(a[6]));
                        if (!r.Ok) return Line("SETUP", false, "setup " + r.Result);
                        if (!sm.ConfirmRecoveryKeySaved(r.RecoveryKeyCode.Split('-').Last())) return Line("SETUP", false, "confirm");
                        File.WriteAllText(a[8], r.RecoveryKeyCode);
                        sm.Run(sm.Token, Permissions.StudentCreate, (c, tx, actor) =>
                        {
                            for (int i = 0; i < 50; i++)
                                AccountStore.Exec(c, tx, "INSERT INTO student(id, full_name, full_name_key, father_name, national_id, is_target_group, is_archived, created_utc, updated_utc) VALUES ($i,$n,$k,NULL,NULL,0,0,$t,$t);",
                                    ("$i", Guid.NewGuid().ToString("D")), ("$n", Program.StudentName + " " + i), ("$k", "synthetic-" + i), ("$t", "2026-12-04T08:00:00.000Z"));
                            return 0;
                        });
                        var school = SeedSchool(sm, Read(a[6]));
                        if (school != null) return Line("SETUP", false, "school " + school);
                        if (!sm.CreateDelegate(sm.Token, DeputyUser, "معاون نمونه", Read(a[7]), out var dep).Ok) return Line("SETUP", false, "delegate");
                        sm.SetPermissions(sm.Token, dep, new[] { Permissions.StudentView });
                        return Line("SETUP", true, "generation 1 digest " + Digest(sm));
                    }
                    case "gen-rotate":
                    {
                        // a: root anchors ownerUser ownerPwFile rkOut
                        if (!LoginWait(sm, a[3], Read(a[4])).Ok) return Line("ROTATE", false, "login");
                        if (!sm.Reauthenticate(sm.Token, Read(a[4]), SecurityIntent.Rotation, out var t).Ok) return Line("ROTATE", false, "reauth");
                        var b = sm.BeginRotation(sm.Token, t);
                        if (!b.Ok) return Line("ROTATE", false, "begin " + b.Result);
                        var c = sm.ConfirmOperationRecoveryKey(b.RecoveryKeyCode.Split('-').Last());
                        if (!c.Ok) return Line("ROTATE", false, "commit " + c.Result);
                        File.WriteAllText(a[5], b.RecoveryKeyCode);
                        if (!LoginWait(sm, a[3], Read(a[4])).Ok || sm.State != AppState.SecurityMaintenance) return Line("ROTATE", false, "maintenance login");
                        if (!sm.DeclineFreshBackup(sm.Token)) return Line("ROTATE", false, "decline");
                        return Line("ROTATE", sm.State == AppState.Authenticated, "generation " + sm.GetSecurityStatus(sm.Token).GenerationNumber);
                    }
                    case "gen-interrupt":
                    {
                        // a: root anchors ownerUser ownerPwFile. Prepares a rotation and ends the process without confirming
                        // (no Dispose, no lock): the next process must roll back.
                        if (!LoginWait(sm, a[3], Read(a[4])).Ok) return Line("INTERRUPT", false, "login");
                        if (!sm.Reauthenticate(sm.Token, Read(a[4]), SecurityIntent.Rotation, out var t).Ok) return Line("INTERRUPT", false, "reauth");
                        var b = sm.BeginRotation(sm.Token, t);
                        Line("INTERRUPT", b.Ok, "prepared, process ends before confirmation");
                        Console.Out.Flush();
                        Environment.Exit(b.Ok ? 0 : 1);
                        return 1;
                    }
                    case "gen-interrupt-commit":
                    {
                        // a: root anchors ownerUser ownerPwFile rkOut [heirPwFile [heirUser]]. Prepares a rotation (or a transfer
                        // to a new heir account), confirms the new key and kills this process right after P6: the staging folder has
                        // its final name, the marker still selects the source (ADR-P3A-05, state S3′). Real process death.
                        if (!LoginWait(sm, a[3], Read(a[4])).Ok) return Line("INTERRUPT_COMMIT", false, "login");
                        bool transfer = a.Length > 6;
                        if (!sm.Reauthenticate(sm.Token, Read(a[4]), transfer ? SecurityIntent.Transfer : SecurityIntent.Rotation, out var t).Ok) return Line("INTERRUPT_COMMIT", false, "reauth");
                        var b = transfer
                            ? sm.BeginTransfer(sm.Token, t, new TransferRecipient { NewUsername = a.Length > 7 ? a[7] : HeirUser, NewDisplayName = "مالک تازه نمونه", NewPassword = Read(a[6]) })
                            : sm.BeginRotation(sm.Token, t);
                        if (!b.Ok) return Line("INTERRUPT_COMMIT", false, "begin " + b.Result);
                        File.WriteAllText(a[5], b.RecoveryKeyCode);
                        FaultPoints.Hook = p =>
                        {
                            if (p != FaultPoints.RotationAfterStagingRename) return;
                            Line("INTERRUPT_COMMIT", true, (transfer ? "transfer" : "rotation") + " killed at " + p);
                            Console.Out.Flush();
                            System.Diagnostics.Process.GetCurrentProcess().Kill();
                            System.Threading.Thread.Sleep(System.Threading.Timeout.Infinite);
                        };
                        var c = sm.ConfirmOperationRecoveryKey(b.RecoveryKeyCode.Split('-').Last());
                        return Line("INTERRUPT_COMMIT", false, "kill point not reached: " + c.Result);
                    }
                    case "gen-ambiguous":
                    {
                        // a: root anchors user pwFile: sign-in fails closed with GenerationAmbiguous, no session, offer shown.
                        var r = LoginWait(sm, a[3], Read(a[4]));
                        bool ok = r.Result == AuthResult.GenerationAmbiguous && !sm.HasSession && sm.InterruptedGenerationCompletionAvailable;
                        return Line("AMBIGUOUS", ok, r.Result + " session " + sm.HasSession + " offer " + sm.InterruptedGenerationCompletionAvailable);
                    }
                    case "gen-complete":
                    {
                        // a: root anchors sourceRkFile successor targetRkFile newPwFile rkOut: dual-key forward completion,
                        // replacement key confirmed, maintenance (P8) finished by declining the backup offer.
                        var v = sm.ValidateInterruptedGeneration(Read(a[3]), a[4], Read(a[5]));
                        if (v.Result == InterruptedGenerationResult.Throttled && v.RetryAfter <= TimeSpan.FromSeconds(10))
                        {
                            System.Threading.Thread.Sleep(v.RetryAfter + TimeSpan.FromMilliseconds(200));
                            v = sm.ValidateInterruptedGeneration(Read(a[3]), a[4], Read(a[5]));
                        }
                        if (!v.Ok) return Line("COMPLETE", false, "validate " + v.Result);
                        var c = sm.CompleteInterruptedGeneration(Read(a[6]));
                        if (!c.Ok) return Line("COMPLETE", false, "complete " + c.Result);
                        if (!sm.ConfirmRecoveryKeySaved(c.RecoveryKeyCode.Split('-').Last())) return Line("COMPLETE", false, "confirm");
                        File.WriteAllText(a[7], c.RecoveryKeyCode);
                        if (sm.State != AppState.SecurityMaintenance || !sm.DeclineFreshBackup(sm.Token)) return Line("COMPLETE", false, "maintenance " + sm.State);
                        return Line("COMPLETE", sm.State == AppState.Authenticated, v.Summary.OperationKind + " generation " + sm.GetSecurityStatus(sm.Token).GenerationNumber);
                    }
                    case "gen-resume":
                    {
                        var r = LoginWait(sm, a[3], Read(a[4]));
                        return Line("RESUME", r.Result == AuthResult.InterruptedOperationRolledBack && sm.State == AppState.Authenticated, r.Result.ToString());
                    }
                    case "gen-transfer":
                    {
                        // a: root anchors ownerUser ownerPwFile heirPwFile rkOut
                        if (!LoginWait(sm, a[3], Read(a[4])).Ok) return Line("TRANSFER", false, "login");
                        if (!sm.Reauthenticate(sm.Token, Read(a[4]), SecurityIntent.Transfer, out var t).Ok) return Line("TRANSFER", false, "reauth");
                        var b = sm.BeginTransfer(sm.Token, t, new TransferRecipient { NewUsername = HeirUser, NewDisplayName = "مالک تازه نمونه", NewPassword = Read(a[5]) });
                        if (!b.Ok) return Line("TRANSFER", false, "begin " + b.Result);
                        if (!sm.ConfirmOperationRecoveryKey(b.RecoveryKeyCode.Split('-').Last()).Ok) return Line("TRANSFER", false, "commit");
                        File.WriteAllText(a[6], b.RecoveryKeyCode);
                        if (LoginWait(sm, a[3], Read(a[4])).Result != AuthResult.InvalidCredentials) return Line("TRANSFER", false, "outgoing owner still signs in");
                        if (!LoginWait(sm, HeirUser, Read(a[5])).Ok || !sm.DeclineFreshBackup(sm.Token)) return Line("TRANSFER", false, "heir maintenance");
                        return Line("TRANSFER", sm.State == AppState.Authenticated, "owner " + HeirUser);
                    }
                    case "gen-reenrol":
                    {
                        // a: root anchors ownerUser ownerPwFile deputyTempFile deputyOwnFile
                        if (!LoginWait(sm, a[3], Read(a[4])).Ok) return Line("REENROL", false, "login");
                        var dep = sm.ListAccounts(sm.Token).Single(x => x.Username == DeputyUser);
                        if (dep.HasPassword) return Line("REENROL", false, "delegate still has an envelope after rotation");
                        if (!sm.ResetDelegatePassword(sm.Token, dep.Id, Read(a[5])).Ok) return Line("REENROL", false, "reset");
                        sm.Lock(LockReason.Logout);
                        if (!LoginWait(sm, DeputyUser, Read(a[5])).Ok || sm.State != AppState.PasswordChangeRequired) return Line("REENROL", false, "temp login");
                        if (!sm.ChangePassword(Read(a[5]), Read(a[6])).Ok) return Line("REENROL", false, "change");
                        var view = sm.IsAuthorized(sm.Token, Permissions.StudentView);
                        return Line("REENROL", view, "permissions kept");
                    }
                    case "gen-verify":
                    {
                        // a: root anchors user pwFile expectedGeneration expectedDigest
                        var r = LoginWait(sm, a[3], Read(a[4]));
                        if (!r.Ok || sm.State != AppState.Authenticated) return Line("VERIFY", false, "login " + r.Result + " " + sm.State);
                        var st = sm.GetSecurityStatus(sm.Token);
                        var v = sm.VerifyAudit(sm.Token);
                        var digest = Digest(sm);
                        var owners = sm.ListAccounts(sm.Token).Count(x => x.Role == AccountRole.Owner && x.Status == AccountStatus.Active);
                        bool ok = st.GenerationNumber.ToString() == a[5] && v.Intact && digest == a[6] && owners == 1;
                        return Line("VERIFY", ok, "generation " + st.GenerationNumber + " audit " + (v.Intact ? "intact" : v.Problem) + " segments " + v.Segments + " owners " + owners + " digest " + (digest == a[6] ? "equal" : "DIFFERENT"));
                    }
                    case "gen-digest":
                    {
                        if (!LoginWait(sm, a[3], Read(a[4])).Ok) return Line("DIGEST", false, "login");
                        Console.WriteLine("DIGEST\t" + Digest(sm));
                        return 0;
                    }
                    case "gen-legacy-digest":
                    {
                        // a: root anchors user pwFile expectedLegacyDigest. Upgrade check (Phase 3A -> 3B): the student rows a
                        // Phase 3A build digested (gen-digest of that build) are unchanged after the schema 4 migration.
                        // An optional sixth argument "phase3b" selects the Phase 3B gen-digest formula (the 14 school tables of schema 4),
                        // for the Phase 3B -> 4 upgrade check: those rows are unchanged after the schema 5 migration.
                        var r = LoginWait(sm, a[3], Read(a[4]));
                        if (!r.Ok || sm.State != AppState.Authenticated) return Line("LEGACY", false, "login " + r.Result + " " + sm.State);
                        var legacy = a.Length > 6 && a[6] == "phase3b" ? TableDigest(sm, Phase3BTables) : LegacyDigest(sm);
                        var schema = sm.Run(sm.Token, Permissions.StudentView, (c, tx, actor) =>
                        {
                            using (var cmd = c.CreateCommand()) { cmd.Transaction = tx; cmd.CommandText = "SELECT max(version) FROM schema_migrations;"; return Convert.ToInt32(cmd.ExecuteScalar()); }
                        });
                        var v = sm.VerifyAudit(sm.Token);
                        return Line("LEGACY", legacy == a[5] && schema == ParvNegar.Storage.MigrationRunner.Embedded().Count && v.Intact,
                            "schema " + schema + " audit " + (v.Intact ? "intact" : v.Problem) + " generation " + sm.GetSecurityStatus(sm.Token).GenerationNumber + (a.Length > 6 && a[6] == "phase3b" ? " school records " : " students ") + (legacy == a[5] ? "equal" : "DIFFERENT"));
                    }
                    case "gen-oldkey":
                    {
                        // a: root anchors ownerUser oldRecoveryFile: an earlier recovery key must not work any more.
                        var r = sm.RecoverOwner(a[3], Read(a[4]), "never valid synthetic password 1405");
                        return Line("OLDKEY", r.Result == AuthResult.InvalidCredentials, r.Result.ToString());
                    }
                    default: Console.Error.WriteLine("unknown command"); return 64;
                }
            }
        }

        /// <summary>The school tables of schema 4 (Phase 3B), in the order the Phase 3B gen-digest used them.</summary>
        private static readonly string[] Phase3BTables =
        {
            "school_profile", "academic_year", "teacher", "classroom", "student", "enrollment", "enrollment_guardian", "priority_option", "subject",
            "subject_offering", "assessment_period", "promotion_operation", "promotion_item", "year_correction",
        };

        /// <summary>Every row of every school and student-record table (schema 5), so rotation, transfer and recovery across editions carry them all.</summary>
        private static readonly string[] SchoolTables = Phase3BTables.Concat(new[]
        {
            "talent_category", "talent_option", "record_section", "assessment_entry", "assessment_remark", "assessment_summary",
            "season_status", "visit_record", "talent_form", "talent_selection",
        }).ToArray();

        private static string Digest(SessionManager sm) => TableDigest(sm, SchoolTables);

        private static string TableDigest(SessionManager sm, string[] tables) => sm.Run(sm.Token, Permissions.StudentView, (c, tx, actor) =>
        {
            var sb = new StringBuilder();
            foreach (var t in tables)
                using (var cmd = c.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "SELECT * FROM " + t + " ORDER BY rowid;";
                    sb.Append('#').Append(t).Append('\n');
                    using (var r = cmd.ExecuteReader())
                        while (r.Read())
                        {
                            for (int i = 0; i < r.FieldCount; i++)
                                sb.Append(r.IsDBNull(i) ? "\u2205" : Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)).Append('|');
                            sb.Append('\n');
                        }
                }
            return Bytes.ToHex(Bytes.Sha256(Encoding.UTF8.GetBytes(sb.ToString()))).Substring(0, 16);
        });

        /// <summary>The Phase 3A gen-digest formula (student id, name and search key), kept for the upgrade check.</summary>
        private static string LegacyDigest(SessionManager sm) => sm.Run(sm.Token, Permissions.StudentView, (c, tx, actor) =>
        {
            var sb = new StringBuilder();
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT id, full_name, full_name_key FROM student ORDER BY id;";
                using (var r = cmd.ExecuteReader()) while (r.Read()) sb.Append(r.GetString(0)).Append('|').Append(r.GetString(1)).Append('|').Append(r.GetString(2)).Append('\n');
            }
            return Bytes.ToHex(Bytes.Sha256(Encoding.UTF8.GetBytes(sb.ToString()))).Substring(0, 16);
        });

        private sealed class Profile : ParvNegar.Application.ISchoolProfileSource
        {
            public ParvNegar.Domain.SchoolProfile Load() => new ParvNegar.Domain.SchoolProfile(new Guid("11111111-1111-4111-8111-111111111111"), "مدرسه آزمایشی", Program.Title, null);
        }

        /// <summary>Synthetic school records through the real service: years, classes, catalogs, periods, students, guardians, promotion and a correction.</summary>
        private static string SeedSchool(SessionManager sm, string ownerPassword)
        {
            var svc = new ParvNegar.Application.School.SchoolService(sm, new Profile(), new SystemClock());
            var t = sm.Token;
            Guid Ok(ParvNegar.Application.School.SchoolResult r) { if (!r.Ok) throw new InvalidOperationException(r.Error); return r.Id; }
            try
            {
                var y1 = Ok(svc.CreateYear(t, 1405)); Ok(svc.ActivateYear(t, y1));
                var teacher = Ok(svc.AddTeacher(t, "آموزگار آزمایشی"));
                var k1 = Ok(svc.CreateClass(t, y1, 5, "501", "پنجم الف", teacher));
                Ok(svc.AddSubject(t, y1, 5, "درس آزمایشی", true));
                Ok(svc.ApplyPeriodPreset(t, y1, ParvNegar.Domain.AssessmentPreset.ThreeSeasons));
                var prio = Ok(svc.AddPriority(t, "گزینه آزمایشی"));
                var students = new System.Collections.Generic.List<Guid>();
                for (int i = 0; i < 5; i++)
                    students.Add(Ok(svc.CreateStudent(t, new ParvNegar.Application.School.StudentInput { FirstName = "دانش‌آموز", FamilyName = "مدرسه " + i, NationalIdUnknown = true },
                        new ParvNegar.Application.School.EnrollmentInput
                        {
                            YearId = y1, ClassId = k1, SetSensitive = true, TargetGroup = ParvNegar.Application.School.TargetGroupState.Yes, PriorityId = prio,
                            Guardians = { new ParvNegar.Application.School.GuardianInput { Relation = ParvNegar.Application.School.GuardianRelation.Mother, Name = "مادر آزمایشی " + i } },
                        })));
                // Phase 4 records of the active year: assessment sheet, seasons, visits and the talent form for every student.
                Ok(svc.ApplyTalentPreset(t));
                var subject = svc.ListSubjects(t, y1, 5)[0].Id;
                var periods = svc.ListPeriods(t, y1);
                var option = svc.ListTalentCatalog(t)[2].Options[1].Id;
                for (int i = 0; i < students.Count; i++)
                {
                    var e = svc.GetStudent(t, students[i]).Enrollments.Single().Id;
                    var sheet = new ParvNegar.Application.School.AssessmentSheetInput { ExpectedVersion = 0, Remarks = { [subject] = "ملاحظه آزمایشی " + i }, Behavior = "تربیتی آزمایشی", Analysis = "تحلیل آزمایشی" };
                    foreach (var p in periods)
                        sheet.Cells.Add(new ParvNegar.Application.School.AssessmentCell { OfferingId = subject, PeriodId = p.Id, Level = (ParvNegar.Domain.AssessmentLevel)(1 + (i + p.Order) % 4) });
                    Ok(svc.SaveAssessment(t, e, sheet));
                    Ok(svc.SaveSeasons(t, e, new ParvNegar.Application.School.SeasonInput { ExpectedVersion = 0, Entries =
                        { new ParvNegar.Application.School.SeasonEntry { Season = ParvNegar.Domain.Season.Fall, Text = "پاییز آزمایشی" },
                          new ParvNegar.Application.School.SeasonEntry { Season = ParvNegar.Domain.Season.Spring, NotApplicable = true } } }));
                    Ok(svc.SaveVisits(t, e, new ParvNegar.Application.School.VisitInput { ExpectedVersion = 0, FollowUp = "پیگیری آزمایشی", Visit = "دیدار آزمایشی" }));
                    var talents = new ParvNegar.Application.School.TalentInput { ExpectedVersion = 0, Completed = true };
                    if (i % 2 == 0) talents.Selected.Add(option);
                    Ok(svc.SaveTalents(t, e, talents));
                }
                var y2 = Ok(svc.CreateYear(t, 1406));
                var k2 = Ok(svc.CreateClass(t, y2, 6, "601", "ششم الف", teacher));
                var req = svc.Search(t, new ParvNegar.Application.School.StudentQuery { YearId = y1 }).Items.Select(x => new ParvNegar.Application.School.PromotionRequestInput
                    { SourceEnrollmentId = x.EnrollmentId.Value, Decision = ParvNegar.Domain.PromotionDecision.Promote, TargetClassId = k2 }).ToList();
                var pr = svc.CommitPromotion(t, Guid.NewGuid(), y1, y2, req);
                if (!pr.Ok || pr.Created != 5) return "promotion " + pr.Error;
                Ok(svc.CloseYear(t, y1));
                if (!sm.Reauthenticate(t, ownerPassword, SecurityIntent.YearCorrection, out var ticket).Ok) return "reauth";
                if (sm.BeginYearCorrection(t, ticket, y1, "اصلاح آزمایشی") != YearCorrectionResult.Success) return "correction";
                if (!sm.EndYearCorrection(t)) return "correction end";
                return null;
            }
            catch (InvalidOperationException e) { return e.Message; }
        }
    }
}
