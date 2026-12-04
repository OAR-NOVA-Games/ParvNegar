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
        private static readonly string SyntheticOwnerPassword = RandomPhrase();
        private static readonly string SyntheticDelegatePassword = RandomPhrase();
        private static readonly string SyntheticDelegateOwnPassword = RandomPhrase();

        private static string RandomPhrase() => "smoke " + ParvNegar.Security.Bytes.ToHex(ParvNegar.Security.CryptoRandom.Bytes(12));

        public static bool IsFlow(string[] args) => args.Any(a => a == "--flow");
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
