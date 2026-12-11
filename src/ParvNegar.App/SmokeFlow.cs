using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using ParvNegar.App.Services;
using ParvNegar.App.ViewModels;
using ParvNegar.App.Views;
using ParvNegar.Application.Security;

namespace ParvNegar.App
{
    /// <summary>
    /// UI evidence flow: "ParvNegar.exe --smoke &lt;dir&gt; --flow". Requires &lt;dir&gt;\license.pnlic,
    /// owner.pnprov and bootstrap.txt prepared by tools/Run-UiSmoke.ps1 for the synthetic data root
    /// (&lt;dir&gt;\synthetic-root, created by "--smoke &lt;dir&gt; --prepare"). It drives the same view models a user
    /// operates, through the real license, provisioning and login gates, and captures every screen in the
    /// Light and Dark themes. Synthetic credentials only; never the real data folder.
    /// </summary>
    internal static class SmokeFlow
    {
        // Random per run: no credential is compiled into the product binary.
        private static string SyntheticOwnerPassword = RandomPhrase();
        private static readonly string SyntheticDelegatePassword = RandomPhrase();
        private static readonly string SyntheticDelegateOwnPassword = RandomPhrase();

        private static string RandomPhrase() => "smoke " + ParvNegar.Security.Bytes.ToHex(ParvNegar.Security.CryptoRandom.Bytes(12));

        public static bool IsFlow(string[] args) => args.Any(a => a == "--flow");
        public static bool IsAmbiguousFlow(string[] args) => args.Any(a => a == "--flow-ambiguous");

        // Synthetic secrets handed from one smoke process to the next; tools/Run-UiSmoke.ps1 deletes them at the end.
        private const string OwnerPasswordFile = "owner-password.txt", SourceKeyFile = "rk-source.txt", TargetKeyFile = "rk-target.txt";
        public static bool IsPrepare(string[] args) => args.Any(a => a == "--prepare");

        /// <summary>Creates the synthetic root's activation request and copies it to &lt;dir&gt;\request.pnreq.</summary>
        public static int Prepare(SessionManager sm, string dir)
        {
            var bytes = sm.GenerateActivationRequest(out _);
            File.WriteAllBytes(Path.Combine(dir, "request.pnreq"), bytes);
            return 0;
        }

        public static void Run(System.Windows.Application app, MainWindow main, MainViewModel vm, string dir)
        {
            var report = new StringBuilder();
            int failures = 0;
            var shell = vm.Shell;
            void Step(string name, Action action, Window target = null)
            {
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    action?.Invoke();
                    var actionMs = sw.ElapsedMilliseconds;
                    Pump();
                    foreach (var theme in new[] { "light", "dark" })
                    {
                        ThemeManager.Apply(theme);
                        if (target == null) Reposition(main);
                        Pump();
                        var file = Path.Combine(dir, "flow", name + "-" + theme + ".png");
                        try { SmokeRunner.CaptureWindow(target ?? main, file); }
                        catch (InvalidOperationException first)
                        {
                            // One retry after putting the window back; the privacy guard itself is unchanged.
                            report.AppendLine("retry	" + name + "-" + theme + "	" + first.Message);
                            if (target == null) Reposition(main);
                            Pump();
                            SmokeRunner.CaptureWindow(target ?? main, file);
                        }
                    }
                    ThemeManager.Apply("light");
                    var page = shell.Page;
                    report.AppendLine("step\t" + name + "\tOK\t" + (page == null ? "home" : page.GetType().Name) + "\taction_ms=" + actionMs + (page?.HasError == true ? "\tmessage: error shown" : ""));
                }
                catch (Exception ex)
                {
                    failures++;
                    report.AppendLine("step\t" + name + "\tFAIL\t" + ex.GetType().Name + ": " + ex.Message.Replace('\n', ' '));
                }
            }

            main.ContentRendered += (s, e) => main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                Directory.CreateDirectory(Path.Combine(dir, "flow"));
                main.WindowState = WindowState.Normal;
                main.Width = 1100; main.Height = 760;
                WindowFit.ClampToWorkArea(main);
                main.Left = SystemParameters.WorkArea.Left + 10; main.Top = SystemParameters.WorkArea.Top + 10;

                var sm = shell.Security;
                Step("01-home", null);
                Step("02-license-required", () => vm.StartCommand.Execute(null));
                Step("03-license-valid", () => ((LicensePageViewModel)shell.Page).ImportBytes(File.ReadAllBytes(Path.Combine(dir, "license.pnlic"))));
                Step("04-provisioning", () => ((LicensePageViewModel)shell.Page).ContinueCommand.Execute(null));
                Step("05-setup", () => ((ProvisioningPageViewModel)shell.Page).ImportBytes(File.ReadAllBytes(Path.Combine(dir, "owner.pnprov"))));
                Step("06-setup-weak-password", () => ((SetupPageViewModel)shell.Page).Submit(File.ReadAllText(Path.Combine(dir, "bootstrap.txt")).Trim(), "password12345678", "password12345678"));
                Step("07-recovery-key", () =>
                {
                    ((SetupPageViewModel)shell.Page).Submit(File.ReadAllText(Path.Combine(dir, "bootstrap.txt")).Trim(), SyntheticOwnerPassword, SyntheticOwnerPassword);
                    if (shell.Page is RecoveryKeyPageViewModel k) k.RedactForEvidence = true; // public evidence never shows a key, not even a synthetic one
                });
                Step("08-recovery-key-wrong-confirmation", () => ((RecoveryKeyPageViewModel)shell.Page).Confirm("XXXXX"));
                Step("09-workspace", () => { var p = (RecoveryKeyPageViewModel)shell.Page; p.Confirm(p.Code.Split('-').Last()); });
                Step("10-accounts", () =>
                {
                    var ws = (WorkspacePageViewModel)shell.Page;
                    ws.AccountsCommand.Execute(null);
                    var acc = (AccountsViewModel)ws.Section;
                    acc.NewUsername = "deputy.one"; acc.NewDisplayName = "معاون آموزشی (نمونه)";
                    acc.Create(SyntheticDelegatePassword, SyntheticDelegatePassword);
                    foreach (var p in acc.PermissionItems.Take(3)) p.Granted = true;
                });
                Step("11-security-audit", () => ((WorkspacePageViewModel)shell.Page).SecurityCommand.Execute(null));
                Step("12-settings", () => ((WorkspacePageViewModel)shell.Page).SettingsCommand.Execute(null));
                Step("13-license-info", () => ((WorkspacePageViewModel)shell.Page).LicenseCommand.Execute(null));
                // Phase 3B: school structure, catalogs, students and promotion with invented names only.
                WorkspacePageViewModel Ws() => (WorkspacePageViewModel)shell.Page;
                Step("13a-school-years", () =>
                {
                    Ws().SchoolCommand.Execute(null);
                    var y = (SchoolYearsViewModel)Ws().Section;
                    y.NewYear = "۱۴۰۵"; y.CreateYearCommand.Execute(null);
                    y.ActivateCommand.Execute(null);
                    y.NewTeacher = "آموزگار نمونه"; y.AddTeacherCommand.Execute(null);
                    y.NewClassGrade = 1; y.NewClassCode = "101"; y.NewClassName = "اول الف"; y.NewClassTeacher = y.TeacherChoices.Last(); y.CreateClassCommand.Execute(null);
                    y.NewClassGrade = 2; y.NewClassCode = "201"; y.NewClassName = "دوم الف"; y.CreateClassCommand.Execute(null);
                    y.NewYear = "1406"; y.CreateYearCommand.Execute(null);
                    y.SelectedYear = y.Years.First(x => x.Info.StartSolarYear == 1406);
                    y.NewClassGrade = 2; y.NewClassCode = "201"; y.NewClassName = "دوم الف"; y.CreateClassCommand.Execute(null);
                    y.SelectedYear = y.Years.First(x => x.Info.StartSolarYear == 1405);
                    if (y.Classes.Count != 2) throw new InvalidOperationException("classes not created");
                });
                Step("13b-catalogs-periods", () =>
                {
                    Ws().CatalogsCommand.Execute(null);
                    var k = (CatalogsViewModel)Ws().Section;
                    k.PresetTwoCommand.Execute(null);
                    k.PeriodName = "دوره نمونه سوم"; k.PeriodStart = "۱۴۰۶/۰۱/۰۱"; k.PeriodEnd = "1406/03/31"; k.AddPeriodCommand.Execute(null);
                    k.SubjectName = "درس نمونه"; k.AddSubjectCommand.Execute(null);
                    k.SubjectName = "درس بدون کاربرد"; k.Applicable = false; k.AddSubjectCommand.Execute(null);
                    k.PriorityLabel = "گزینه نمونه"; k.AddPriorityCommand.Execute(null);
                    if (k.PeriodList.Count != 3) throw new InvalidOperationException("periods: " + k.PeriodList.Count);
                });
                Step("13c-student-checksum-required", () =>
                {
                    Ws().StudentsCommand.Execute(null);
                    var st = (StudentsViewModel)Ws().Section;
                    st.FirstName = "دانش‌آموز"; st.FamilyName = "نمونه یک"; st.FatherName = "پدر نمونه";
                    st.NationalIdText = "1234567890"; st.AcknowledgeCheckDigit = false; // not a valid check digit: refused without acknowledgement
                    st.SaveCommand.Execute(null);
                    if (!st.HasError) throw new InvalidOperationException("expected the check-digit warning");
                });
                Step("13d-student-saved", () =>
                {
                    var st = (StudentsViewModel)Ws().Section;
                    st.NationalIdText = ""; st.NationalIdUnknown = true;
                    st.MotherName = "مادر نمونه"; st.MotherMobile = "۰۹۰۰۰۰۰۰۰۰۰"; st.FollowUp = st.FollowUps[2];
                    st.TargetGroup = st.TargetGroups[1]; st.Priority = st.PriorityChoices.Last();
                    st.SaveCommand.Execute(null);
                    st.NewCommand.Execute(null);
                    st.FirstName = "دانش‌آموز"; st.FamilyName = "نمونه دو"; st.EnrollClass = st.ClassChoices.First(c => c.Info.Grade == 2);
                    st.SaveCommand.Execute(null);
                    st.SearchCommand.Execute(null);
                    if (st.Rows.Count != 2) throw new InvalidOperationException("students: " + st.Rows.Count);
                    st.Selected = st.Rows.First();
                });
                // Phase 4: talent catalog (Owner preset), then one enrollment's record, section by section.
                Step("13d1-talent-catalog", () =>
                {
                    Ws().CatalogsCommand.Execute(null);
                    var k = (CatalogsViewModel)Ws().Section;
                    k.TalentPresetCommand.Execute(null);
                    if (k.TalentCategoryList.Count != 6) throw new InvalidOperationException("talent categories: " + k.TalentCategoryList.Count);
                });
                StudentRecordViewModel Rec() => (StudentRecordViewModel)Ws().Section;
                Step("13d2-record-assessment", () =>
                {
                    Ws().StudentsCommand.Execute(null);
                    var st = (StudentsViewModel)Ws().Section;
                    st.Selected = st.Rows.First(r => r.Item.EnrollmentId.HasValue && r.Item.Grade == 1);
                    st.OpenRecordCommand.Execute(null);
                    var r = Rec();
                    if (r.Rows.Count == 0 || r.Periods.Count == 0) throw new InvalidOperationException("sheet empty: " + r.Rows.Count + "x" + r.Periods.Count);
                    var row = r.Rows.First(x => x.Editable);
                    row.Cells[0].Level = row.Cells[0].Levels[1];
                    if (row.Cells.Count > 1) row.Cells[1].Level = row.Cells[1].Levels[5]; // not applicable, explicitly entered
                    row.Remark = "ملاحظه نمونه";
                    r.Analysis = "تحلیل نمونه برای آزمون رابط کاربری";
                    r.SaveAssessmentCommand.Execute(null);
                    if (r.HasError || r.AssessmentDirty) throw new InvalidOperationException("assessment not saved");
                });
                Step("13d3-record-unsaved", () =>
                {
                    var r = Rec();
                    r.Behavior = "متن ذخیره‌نشده";
                    if (!r.AssessmentDirty) throw new InvalidOperationException("dirty state not shown");
                });
                Step("13d4-record-seasons", () =>
                {
                    var r = Rec();
                    r.CancelAssessmentCommand.Execute(null);
                    if (r.AssessmentDirty) throw new InvalidOperationException("cancel kept the edit");
                    r.SelectedTab = 1;
                    r.Seasons[0].State = r.Seasons[0].States[1]; r.Seasons[0].Text = "وضعیت نمونه پاییز";
                    r.Seasons[2].State = r.Seasons[2].States[2];
                    r.SaveSeasonsCommand.Execute(null);
                    if (r.HasError) throw new InvalidOperationException("seasons not saved");
                });
                Step("13d5-record-visits", () =>
                {
                    var r = Rec();
                    r.SelectedTab = 2;
                    r.FollowUp = "پیگیری نمونه"; r.Visit = "دیدار نمونه";
                    r.SaveVisitsCommand.Execute(null);
                    if (r.HasError) throw new InvalidOperationException("visits not saved");
                });
                Step("13d6-record-talents", () =>
                {
                    var r = Rec();
                    r.SelectedTab = 3;
                    r.TalentCategories[0].Options[0].Selected = true;
                    r.SaveTalentsCommand.Execute(null);
                    if (r.HasError || !r.TalentCompleted) throw new InvalidOperationException("talents not saved");
                });
                Step("13d7-record-narrow", () =>
                {
                    var r = Rec();
                    r.SelectedTab = 0;
                    main.Width = 800; main.Height = 600; // the window minimum
                });
                Step("13d8-record-scaled-150", () =>
                {
                    // Simulated 150 % scaling of the content (not a physical DPI qualification).
                    main.Width = 1100; main.Height = 760;
                    if (main.Content is FrameworkElement root) root.LayoutTransform = new System.Windows.Media.ScaleTransform(1.5, 1.5);
                });
                Step("13d9-record-back", () =>
                {
                    if (main.Content is FrameworkElement root) root.LayoutTransform = null;
                    Rec().BackCommand.Execute(null);
                    var st = (StudentsViewModel)Ws().Section;
                    if (st.Selected == null) throw new InvalidOperationException("list state not restored");
                });
                Step("13e-promotion-preview", () =>
                {
                    Ws().PromotionCommand.Execute(null);
                    var pr = (PromotionViewModel)Ws().Section;
                    pr.LoadCommand.Execute(null);
                    var second = pr.Rows.First(r => r.Item.Grade == 2);
                    second.Decision = second.Decisions.First(d => d.Value == ParvNegar.Domain.PromotionDecision.Repeat);
                    second.TargetClass = second.Targets.First(c => c.Info.Grade == 2);
                    pr.PreviewCommand.Execute(null);
                    if (pr.HasError) throw new InvalidOperationException("preview conflicts");
                });
                Step("13f-promotion-committed", () =>
                {
                    var pr = (PromotionViewModel)Ws().Section;
                    pr.CommitCommand.Execute(null); // arms the confirmation
                    pr.CommitCommand.Execute(null);
                    if (pr.HasError) throw new InvalidOperationException("commit failed");
                });
                AboutWindow about = null;
                try { about = new AboutWindow(vm) { Owner = main }; about.Show(); Pump(); if (about != null) { SmokeRunner.CaptureWindow(about, Path.Combine(dir, "flow", "14-about-window-light.png")); ThemeManager.Apply("dark"); Pump(); SmokeRunner.CaptureWindow(about, Path.Combine(dir, "flow", "14-about-window-dark.png")); ThemeManager.Apply("light"); about.Close(); } }
                catch (Exception ex) { failures++; report.AppendLine("step\t14-about-window\tFAIL\t" + ex.Message); }
                Step("15-lock-inactivity", () => sm.Lock(LockReason.Inactivity));
                Step("16-login-failed", () => ((LoginPageViewModel)shell.Page).Submit("not the right password at all"));
                Step("17-delegate-must-change-password", () => { var l = (LoginPageViewModel)shell.Page; l.Username = "deputy.one"; l.Submit(SyntheticDelegatePassword); });
                Step("18-delegate-workspace", () => ((ChangePasswordPageViewModel)shell.Page).Submit(SyntheticDelegatePassword, SyntheticDelegateOwnPassword, SyntheticDelegateOwnPassword));
                Step("19-logout-login", () => ((WorkspacePageViewModel)shell.Page).LogoutCommand.Execute(null));
                Step("20-owner-recovery", () => ((LoginPageViewModel)shell.Page).RecoverCommand.Execute(null));

                // Phase 3A: security status, LMK rotation, post-commit maintenance, interrupted-operation notice,
                // ownership transfer and license repair. Real flows through the same view models; the recovery key
                // shown on screen is replaced by a labelled non-functional sample.
                void OwnerLogin() { ((RecoveryPageViewModel)shell.Page).BackCommand.Execute(null); var l = (LoginPageViewModel)shell.Page; l.Username = "owner.synthetic"; l.Submit(SyntheticOwnerPassword); }
                Step("21-security-status", () => { if (shell.Page is RecoveryPageViewModel) OwnerLogin(); ((WorkspacePageViewModel)shell.Page).SecurityCommand.Execute(null); });
                Step("22-rotation-intro", () => ((SecurityViewModel)((WorkspacePageViewModel)shell.Page).Section).RotateMasterKeyCommand.Execute(null));
                Step("23-rotation-confirm", () =>
                {
                    var r = (RotationPageViewModel)shell.Page;
                    r.Start(SyntheticOwnerPassword, null, null, null);
                    WaitUntil(() => r.IsConfirm || r.HasError, 120);
                    r.RedactForEvidence = true;
                });
                Step("24-rotation-committed-login", () =>
                {
                    var r = (RotationPageViewModel)shell.Page;
                    File.WriteAllText(Path.Combine(dir, SourceKeyFile), r.ShownCode, new UTF8Encoding(false)); // synthetic; for the --interrupt phase
                    r.Confirm(r.ShownCode.Split('-').Last());
                    WaitUntil(() => shell.Page is LoginPageViewModel, 120);
                });
                Step("25-maintenance-backup-offer", () => { var l = (LoginPageViewModel)shell.Page; l.Username = "owner.synthetic"; l.Submit(SyntheticOwnerPassword); });
                Step("26-maintenance-done", () => ((MaintenancePageViewModel)shell.Page).DeclineCommand.Execute(null));
                Step("27-interrupted-operation-notice", () =>
                {
                    ((WorkspacePageViewModel)shell.Page).SecurityCommand.Execute(null);
                    ((SecurityViewModel)((WorkspacePageViewModel)shell.Page).Section).RotateMasterKeyCommand.Execute(null);
                    var r = (RotationPageViewModel)shell.Page;
                    r.Start(SyntheticOwnerPassword, null, null, null);
                    WaitUntil(() => r.IsConfirm || r.HasError, 120);
                    sm.Lock(LockReason.WindowsLock); // before the commit: rolled back at the next Owner sign-in
                    Pump();
                    var l = (LoginPageViewModel)shell.Page; l.Username = "owner.synthetic"; l.Submit(SyntheticOwnerPassword);
                });
                Step("28-transfer-intro", () =>
                {
                    ((WorkspacePageViewModel)shell.Page).SecurityCommand.Execute(null);
                    ((SecurityViewModel)((WorkspacePageViewModel)shell.Page).Section).TransferCommand.Execute(null);
                });
                // End-to-end license repair: revision 2 is accepted (floor 2), then the anchor is lost and the older
                // revision 1 is copied back by hand. The Owner signs in and lands in the restricted repair state.
                Step("29-license-repair-state", () =>
                {
                    ((RotationPageViewModel)shell.Page).CancelCommand.Execute(null);
                    var r2 = File.ReadAllBytes(Path.Combine(dir, "license-r2.pnlic"));
                    if (!sm.ImportLicense(r2).IsValid) throw new InvalidOperationException("revision 2 refused");
                    sm.Lock(LockReason.Logout);
                    Pump();
                    File.Delete(LicenseBinding.PathFor(sm.Paths));
                    File.WriteAllBytes(sm.Paths.LicenseFile, File.ReadAllBytes(Path.Combine(dir, "license.pnlic")));
                    sm.Refresh();
                    shell.NavigateForState();
                    var l = (LoginPageViewModel)shell.Page; l.Username = "owner.synthetic"; l.Submit(SyntheticOwnerPassword);
                    if (!(shell.Page is LicenseRepairPageViewModel)) throw new InvalidOperationException("expected the license repair page, got " + shell.Page?.GetType().Name);
                    bool refused;
                    try { sm.Run(sm.Token, Permissions.StudentView, (c, t, a) => 0); refused = false; } catch (UnauthorizedOperationException) { refused = true; }
                    report.AppendLine("check	29-license-repair-state	protected access refused=" + refused + "	state=" + sm.State);
                    if (!refused) throw new InvalidOperationException("protected access in repair state");
                });
                Step("30-license-repaired", () => ((LicenseRepairPageViewModel)shell.Page).ImportBytes(File.ReadAllBytes(Path.Combine(dir, "license-r2.pnlic"))));
                Step("31-logout", () => sm.Lock(LockReason.Logout));

                // Evidence that protected data is gone after lock.
                report.AppendLine("after_lock_session\t" + sm.HasSession);
                report.AppendLine("process\t" + (Environment.Is64BitProcess ? "x64" : "x86") + "\t" + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
                report.AppendLine("peak_private_bytes\t" + SmokeRunner.PeakPrivateBytes());
                report.AppendLine("result\t" + (failures == 0 ? "PASS" : "FAIL"));
                File.WriteAllText(Path.Combine(dir, "ui-flow.tsv"), report.ToString(), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(dir, OwnerPasswordFile), SyntheticOwnerPassword, new UTF8Encoding(false));
                app.Shutdown(failures == 0 ? 0 : 3);
            }));
        }

        /// <summary>
        /// "--flow-ambiguous": after a real kill right after P6 (DevTool gen-interrupt-commit; the product binary has no
        /// fault hook) and the witness removal, drives the Persian completion flow end to end
        /// (sign-in refusal, wrong keys, verification, confirmation, replacement key, maintenance) in both themes.
        /// </summary>
        public static void RunAmbiguous(System.Windows.Application app, MainWindow main, MainViewModel vm, string dir)
        {
            SyntheticOwnerPassword = File.ReadAllText(Path.Combine(dir, OwnerPasswordFile));
            var k0 = File.ReadAllText(Path.Combine(dir, SourceKeyFile)).Trim();
            var k1 = File.ReadAllText(Path.Combine(dir, TargetKeyFile)).Trim();
            var successorPw = RandomPhrase();
            Run(app, main, vm, dir, "ui-flow-ambiguous.tsv", (shell, sm, step, report) =>
            {
                step("33-ambiguous-signin", () =>
                {
                    shell.NavigateForState();
                    var l = (LoginPageViewModel)shell.Page;
                    if (!l.InterruptedAvailable) throw new InvalidOperationException("completion entry point not offered");
                    l.Username = "owner.synthetic"; l.Submit(SyntheticOwnerPassword);
                    if (!(shell.Page is InterruptedOperationPageViewModel)) throw new InvalidOperationException("expected the completion page, got " + shell.Page?.GetType().Name);
                    report.AppendLine("check\t33-ambiguous-signin\tsession=" + sm.HasSession + "\tstate=" + sm.State);
                    if (sm.HasSession) throw new InvalidOperationException("a session exists in the ambiguous state");
                });
                step("34-ambiguous-wrong-keys", () =>
                {
                    var p = (InterruptedOperationPageViewModel)shell.Page;
                    p.Successor = "owner.synthetic";
                    p.Verify(k1, k0); // swapped keys
                    if (!p.HasError || p.IsConfirming) throw new InvalidOperationException("swapped keys accepted");
                });
                step("35-ambiguous-verified", () =>
                {
                    var p = (InterruptedOperationPageViewModel)shell.Page;
                    var wait = System.Diagnostics.Stopwatch.StartNew();
                    while (wait.Elapsed < TimeSpan.FromSeconds(2)) Pump(); // the short wait after the failed attempt in step 34
                    p.Verify(k0, k1);
                    if (!p.IsConfirming) throw new InvalidOperationException("verification failed: " + p.Message);
                });
                step("36-ambiguous-weak-password", () =>
                {
                    var p = (InterruptedOperationPageViewModel)shell.Page;
                    p.Acknowledged = true;
                    p.Complete("password12345678", "password12345678");
                    if (!p.IsConfirming || !p.HasError) throw new InvalidOperationException("weak password not refused");
                });
                step("37-ambiguous-replacement-key", () =>
                {
                    ((InterruptedOperationPageViewModel)shell.Page).Complete(successorPw, successorPw);
                    if (!(shell.Page is RecoveryKeyPageViewModel k)) throw new InvalidOperationException("expected the recovery key page, got " + shell.Page?.GetType().Name);
                    k.RedactForEvidence = true;
                    report.AppendLine("check\t37-ambiguous-replacement-key\tstate=" + sm.State);
                });
                step("38-ambiguous-maintenance", () =>
                {
                    var k = (RecoveryKeyPageViewModel)shell.Page; k.Confirm(k.Code.Split('-').Last());
                    if (!(shell.Page is MaintenancePageViewModel)) throw new InvalidOperationException("expected maintenance, got " + shell.Page?.GetType().Name);
                });
                step("39-ambiguous-done", () =>
                {
                    ((MaintenancePageViewModel)shell.Page).DeclineCommand.Execute(null);
                    if (!(shell.Page is WorkspacePageViewModel)) throw new InvalidOperationException("expected the workspace, got " + shell.Page?.GetType().Name);
                    report.AppendLine("check\t39-ambiguous-done\tstate=" + sm.State);
                });
                step("40-ambiguous-old-keys-refused", () =>
                {
                    sm.Lock(LockReason.Logout);
                    Pump();
                    var r = sm.RecoverOwner("owner.synthetic", k0, RandomPhrase());
                    report.AppendLine("check\t40-old-source-key\t" + r.Result);
                    if (r.Ok) throw new InvalidOperationException("old source key still works");
                    var wait = System.Diagnostics.Stopwatch.StartNew();
                    while (wait.Elapsed < TimeSpan.FromSeconds(2)) Pump(); // the short wait after that failed attempt
                    var l = (LoginPageViewModel)shell.Page; l.Username = "owner.synthetic"; l.Submit(successorPw);
                    if (!(shell.Page is WorkspacePageViewModel)) throw new InvalidOperationException("successor sign-in failed: " + shell.Page?.GetType().Name);
                });
                step("41-logout", () => sm.Lock(LockReason.Logout));
            });
        }

        /// <summary>Shared harness for an additional flow: steps, both themes, report and exit code.</summary>
        private static void Run(System.Windows.Application app, MainWindow main, MainViewModel vm, string dir, string reportName,
            Action<Shell, SessionManager, Action<string, Action>, StringBuilder> steps)
        {
            var report = new StringBuilder();
            int failures = 0;
            var shell = vm.Shell;
            void Step(string name, Action action)
            {
                try
                {
                    action?.Invoke();
                    Pump();
                    foreach (var theme in new[] { "light", "dark" })
                    {
                        ThemeManager.Apply(theme);
                        Reposition(main);
                        Pump();
                        var file = Path.Combine(dir, "flow", name + "-" + theme + ".png");
                        try { SmokeRunner.CaptureWindow(main, file); }
                        catch (InvalidOperationException first)
                        {
                            report.AppendLine("retry\t" + name + "-" + theme + "\t" + first.Message);
                            Reposition(main);
                            Pump();
                            SmokeRunner.CaptureWindow(main, file);
                        }
                    }
                    ThemeManager.Apply("light");
                    var page = shell.Page;
                    report.AppendLine("step\t" + name + "\tOK\t" + (page == null ? "home" : page.GetType().Name) + (page?.HasError == true ? "\tmessage: error shown" : ""));
                }
                catch (Exception ex)
                {
                    failures++;
                    report.AppendLine("step\t" + name + "\tFAIL\t" + ex.GetType().Name + ": " + ex.Message.Replace('\n', ' '));
                }
            }
            main.ContentRendered += (s, e) => main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                Directory.CreateDirectory(Path.Combine(dir, "flow"));
                main.WindowState = WindowState.Normal;
                main.Width = 1100; main.Height = 760;
                WindowFit.ClampToWorkArea(main);
                main.Left = SystemParameters.WorkArea.Left + 10; main.Top = SystemParameters.WorkArea.Top + 10;
                steps(shell, shell.Security, Step, report);
                report.AppendLine("after_lock_session\t" + shell.Security.HasSession);
                report.AppendLine("process\t" + (Environment.Is64BitProcess ? "x64" : "x86") + "\t" + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
                report.AppendLine("result\t" + (failures == 0 ? "PASS" : "FAIL"));
                File.WriteAllText(Path.Combine(dir, reportName), report.ToString(), new UTF8Encoding(false));
                app.Shutdown(failures == 0 ? 0 : 3);
            }));
        }

        /// <summary>Keeps the window inside the work area (another program or the user may have moved it).</summary>
        private static void Reposition(Window w)
        {
            w.WindowState = WindowState.Normal;
            WindowFit.ClampToWorkArea(w);
            var wa = SystemParameters.WorkArea;
            w.Left = wa.Left + 10; w.Top = wa.Top + 10;
            if (w.Left + w.ActualWidth > wa.Right) w.Left = Math.Max(wa.Left, wa.Right - w.ActualWidth);
            if (w.Top + w.ActualHeight > wa.Bottom) w.Top = Math.Max(wa.Top, wa.Bottom - w.ActualHeight);
        }

        /// <summary>Pumps the dispatcher until the condition holds (work runs on background tasks) or the timeout passes.</summary>
        private static void WaitUntil(Func<bool> condition, int seconds)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (!condition() && sw.Elapsed.TotalSeconds < seconds) Pump();
            if (!condition()) throw new TimeoutException("condition not reached");
        }

        private static void Pump()
        {
            var frame = new DispatcherFrame();
            var t = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
            t.Tick += (s, e) => { t.Stop(); frame.Continue = false; };
            t.Start();
            Dispatcher.PushFrame(frame);
        }
    }
}
