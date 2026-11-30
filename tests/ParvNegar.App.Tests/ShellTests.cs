using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ParvNegar.App;
using ParvNegar.App.ViewModels;
using ParvNegar.App.Views;
using ParvNegar.Application;
using ParvNegar.Domain;
using ParvNegar.Tests.Shared;
using Xunit;

namespace ParvNegar.App.Tests
{
    /// <summary>WPF shell smoke tests on a dedicated STA thread. Synthetic configuration only.</summary>
    public class ShellTests
    {
        private const string ApprovedTitle = "ثبت شاخص های آموزشی و پرورشی دانش آموزان جامعه هدف مدرسه شاهد شهیده شهناز کریمی";

        public ShellTests() { TestEnvironment.AssertExpectedArchitecture(); }

        private sealed class FixedSource : ISchoolProfileSource
        {
            private readonly SchoolProfile _p;
            public FixedSource(SchoolProfile p) { _p = p; }
            public SchoolProfile Load() => _p;
        }

        private static void RunSta(Action body)
        {
            Exception error = null;
            var t = new Thread(() =>
            {
                try
                {
                    if (System.Windows.Application.Current == null)
                    {
                        var app = new ParvNegar.App.App();
                        app.InitializeComponent();
                    }
                    body();
                }
                catch (Exception ex) { error = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (error != null) throw new Exception("STA body failed: " + error.GetType().Name + ": " + error.Message, error);
        }

        private static MainWindow Build(SchoolProfile p, out MainViewModel vm)
        {
            vm = new MainViewModel(new FixedSource(p), null, null);
            var w = new MainWindow(vm) { Width = 1024, Height = 768, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false };
            w.Show();
            w.UpdateLayout();
            // Let deferred binding and layout work run on this STA dispatcher before asserting.
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() => { }));
            return w;
        }

        [Fact]
        public void Home_shows_exact_configured_title_rtl_with_three_actions()
        {
            RunSta(() =>
            {
                var w = Build(new SchoolProfile(Guid.NewGuid(), "مدرسه نمونه", ApprovedTitle, null), out var vm);
                try
                {
                    Assert.Equal(FlowDirection.RightToLeft, w.FlowDirection);
                    var title = (TextBlock)w.FindName("HomeTitleText");
                    Assert.Equal(ApprovedTitle, title.Text);
                    var buttons = Descendants<Button>(w).Where(b => b.IsVisible).Select(b => b.Content as string).ToList();
                    Assert.Contains("شروع", buttons);
                    Assert.Contains("درباره", buttons);
                    Assert.Contains("خروج", buttons);
                    Assert.NotNull(w.Icon);
                    Assert.Contains("Vazirmatn", title.FontFamily.Source);
                    Assert.True(title.ActualHeight > 0 && title.ActualWidth <= 1024);
                }
                finally { w.Close(); }
            });
        }

        [Fact]
        public void Title_comes_from_profile_not_from_xaml()
        {
            RunSta(() =>
            {
                var w = Build(new SchoolProfile(Guid.NewGuid(), "مدرسه آزمایشی", "عنوان آزمایشی دیگر", null), out _);
                try { Assert.Equal("عنوان آزمایشی دیگر", ((TextBlock)w.FindName("HomeTitleText")).Text); }
                finally { w.Close(); }
            });
        }

        [Fact]
        public void Missing_profile_shows_neutral_message_and_does_not_crash()
        {
            RunSta(() =>
            {
                var vm = new MainViewModel(new FixedSource(null), null, null);
                Assert.False(vm.HasProfile);
                Assert.Equal(Strings.ProfileMissing, vm.HomeTitle);
            });
        }

        [Fact]
        public void Start_and_back_navigate_and_escape_returns_home()
        {
            RunSta(() =>
            {
                var w = Build(new SchoolProfile(Guid.NewGuid(), "x", ApprovedTitle, null), out var vm);
                try
                {
                    vm.StartCommand.Execute(null);
                    Assert.True(vm.IsPlaceholder);
                    vm.BackCommand.Execute(null);
                    Assert.True(vm.IsHome);
                    Assert.Contains(w.InputBindings.OfType<System.Windows.Input.KeyBinding>(), k => k.Key == System.Windows.Input.Key.Escape);
                }
                finally { w.Close(); }
            });
        }

        [Fact]
        public void Layout_fits_the_1024x768_low_resource_profile()
        {
            RunSta(() =>
            {
                var w = Build(new SchoolProfile(Guid.NewGuid(), "x", ApprovedTitle, null), out _);
                try
                {
                    var root = (FrameworkElement)w.Content;
                    foreach (var b in Descendants<Button>(w).Where(b => b.IsVisible))
                    {
                        var p = b.TransformToAncestor(root).Transform(new Point(0, 0));
                        Assert.InRange(p.Y + b.ActualHeight, 0, root.ActualHeight);
                    }
                }
                finally { w.Close(); }
            });
        }

        [Fact]
        public void Xml_profile_source_preserves_title_and_rejects_dtd()
        {
            using (var d = new TempDir("profile"))
            {
                var good = d.File("good.xml");
                File.WriteAllText(good, "<?xml version=\"1.0\" encoding=\"utf-8\"?><SchoolProfile Id=\"" + Guid.NewGuid() + "\"><SchoolName>مدرسه نمونه</SchoolName><HomeTitle>" + ApprovedTitle + "</HomeTitle></SchoolProfile>", new System.Text.UTF8Encoding(false));
                Assert.Equal(ApprovedTitle, new XmlSchoolProfileSource(good).Load().HomeTitle);
                var evil = d.File("evil.xml");
                File.WriteAllText(evil, "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e SYSTEM \"file:///c:/windows/win.ini\">]><SchoolProfile Id=\"" + Guid.NewGuid() + "\"><SchoolName>&e;</SchoolName><HomeTitle>t</HomeTitle></SchoolProfile>");
                Assert.Null(new XmlSchoolProfileSource(evil).Load());
                Assert.Null(new XmlSchoolProfileSource(d.File("missing.xml")).Load());
            }
        }

        [Fact]
        public void Shipped_profile_file_contains_the_exact_title()
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Config", "school-profile.xml");
            Assert.True(File.Exists(path), "Config/school-profile.xml must be copied next to the app");
            Assert.Equal(ApprovedTitle, new XmlSchoolProfileSource(path).Load().HomeTitle);
        }

        [Fact]
        public void Report_and_preview_ports_default_to_unavailable_without_native_dependencies()
        {
            Assert.False(new UnavailableReportRenderer().IsAvailable);
            Assert.False(new UnavailableDocumentPreviewer().CanPreview("application/pdf"));
            var loaded = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name).ToList();
            Assert.DoesNotContain(loaded, n => n.IndexOf("Skia", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("QuestPDF", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("PDFium", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        [Fact]
        public void Every_display_profile_keeps_all_controls_reachable_without_overlap()
        {
            // 1024x768, 1366x768, 1920x1080 at 100/125/150/200% as DIP work areas (WPF lays out in DIP).
            RunSta(() =>
            {
                var w = Build(new SchoolProfile(Guid.NewGuid(), "مدرسه آزمایشی با نام نسبتاً طولانی برای بررسی شکستن خط", ApprovedTitle, null), out var vm);
                try
                {
                    var failures = new System.Collections.Generic.List<string>();
                    foreach (var profile in DisplayProfile.Matrix())
                    {
                        var sim = profile.WorkAreaDip;
                        w.MaxWidth = double.PositiveInfinity; w.MaxHeight = double.PositiveInfinity; w.MinWidth = 800; w.MinHeight = 600;
                        WindowFit.ClampTo(w, sim);
                        w.Width = sim.Width; w.Height = sim.Height;
                        Assert.True(w.MinWidth <= sim.Width && w.MinHeight <= sim.Height, "minimum size exceeds the work area: " + profile.Name);
                        foreach (var home in new[] { true, false })
                        {
                            if (home) vm.BackCommand.Execute(null); else vm.StartCommand.Execute(null);
                            w.UpdateLayout();
                            foreach (var p in LayoutProbe.CheckMain(w)) failures.Add(profile.Name + (home ? " home: " : " start: ") + p);
                        }
                    }
                    Assert.Empty(failures);
                }
                finally { w.Close(); }
            });
        }

        [Fact]
        public void Smoke_modes_never_use_the_real_data_folder_and_never_skip_the_gates()
        {
            using (var dir = new TempDir("smoke"))
            {
                var paths = SmokeRunner.SyntheticRoot(dir.Path);
                var real = ParvNegar.Application.Security.InstallationPaths.Default().Root;
                Assert.StartsWith(dir.Path, paths.Root, StringComparison.OrdinalIgnoreCase);
                Assert.NotEqual(real, paths.Root, StringComparer.OrdinalIgnoreCase);
                Assert.Throws<InvalidOperationException>(() => SmokeRunner.SyntheticRoot(real));
                // A fresh synthetic root starts at the license gate like any installation.
                using (var sm = new ParvNegar.Application.Security.SessionManager(paths, ParvNegar.App.Services.BuildTrust.Load(),
                    new ParvNegar.Licensing.WindowsDeviceSignals(), new ParvNegar.Security.DpapiLocalMachineProtector(), new ParvNegar.Application.Security.SystemClock(), null))
                {
                    Assert.Equal(ParvNegar.Application.Security.AppState.Unlicensed, sm.State);
                    Assert.False(sm.HasSession);
                    Assert.Null(sm.Token);
                }
            }
        }

        [Fact]
        public void Build_trust_is_development_only_and_never_contains_production_or_test_keys()
        {
            var trust = ParvNegar.App.Services.BuildTrust.Load();
            Assert.Equal(ParvNegar.Licensing.TrustEnvironment.Development, trust.Environment);
            Assert.All(trust.Keys, k => Assert.StartsWith("pn-dev-", k.Kid));
            var production = System.IO.File.ReadAllBytes(System.IO.Path.Combine(FindRepoRoot(), "src", "ParvNegar.App", "Config", "trust", "Production.json"));
            var p = ParvNegar.Licensing.TrustStore.Load(production, ParvNegar.Licensing.TrustEnvironment.Production);
            Assert.All(p.Keys, k => Assert.StartsWith("pn-prod-", k.Kid));
        }

        private static string FindRepoRoot()
        {
            var d = new System.IO.DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (d != null && !System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "ParvNegar.sln"))) d = d.Parent;
            return d?.FullName ?? throw new InvalidOperationException("repository root not found");
        }

        [Fact]
        public void New_data_root_gets_a_protected_acl_without_the_users_group()
        {
            using (var dir = new TempDir("acl"))
            {
                var root = System.IO.Path.Combine(dir.Path, "data-root");
                Assert.True(ParvNegar.App.Services.DataFolderAcl.EnsureCreated(root, out var detail), detail);
                var sec = new System.IO.DirectoryInfo(root).GetAccessControl();
                Assert.True(sec.AreAccessRulesProtected);
                var rules = sec.GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
                var users = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinUsersSid, null);
                var everyone = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.WorldSid, null);
                var authUsers = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.AuthenticatedUserSid, null);
                Assert.DoesNotContain(rules, r => r.IdentityReference.Equals(users) || r.IdentityReference.Equals(everyone) || r.IdentityReference.Equals(authUsers));
                Assert.Contains(rules, r => r.IdentityReference.Equals(new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid, null)));
                Assert.False(ParvNegar.App.Services.DataFolderAcl.EnsureCreated(root, out _)); // existing folders go through Prepare
                Assert.True(ParvNegar.App.Services.DataFolderAcl.Inspect(root).IsSecure);
                Assert.Equal(ParvNegar.App.Services.AclOutcome.Secure, ParvNegar.App.Services.DataFolderAcl.Prepare(root, out _));
                System.IO.File.WriteAllText(System.IO.Path.Combine(root, "probe.txt"), "x"); // the creating account keeps access
            }
        }

        [Fact]
        public void Existing_root_with_inheritance_and_broad_access_is_detected_and_narrowed_keeping_data_and_named_entries()
        {
            using (var dir = new TempDir("acl-existing"))
            {
                var root = System.IO.Path.Combine(dir.Path, "data-root");
                System.IO.Directory.CreateDirectory(root);
                System.IO.File.WriteAllText(System.IO.Path.Combine(root, "data.bin"), "synthetic");
                var info = new System.IO.DirectoryInfo(root);
                var sec = info.GetAccessControl();
                var users = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinUsersSid, null);
                var named = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.NetworkServiceSid, null); // stands in for an administrator-approved account
                var inherit = System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit;
                sec.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(users, System.Security.AccessControl.FileSystemRights.ReadAndExecute, inherit, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
                sec.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(named, System.Security.AccessControl.FileSystemRights.Modify, inherit, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
                info.SetAccessControl(sec);

                var before = ParvNegar.App.Services.DataFolderAcl.Inspect(root);
                Assert.False(before.IsSecure);
                Assert.True(before.InheritsFromParent);
                Assert.Contains(users.Value, before.BroadAccess);

                Assert.Equal(ParvNegar.App.Services.AclOutcome.Repaired, ParvNegar.App.Services.DataFolderAcl.Prepare(root, out var after));
                Assert.True(after.IsSecure, after.ToString());
                var rules = new System.IO.DirectoryInfo(root).GetAccessControl().GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
                Assert.DoesNotContain(rules, r => r.IdentityReference.Equals(users));
                Assert.Contains(rules, r => r.IdentityReference.Equals(named)); // explicit named entries set by an administrator are kept
                Assert.Equal("synthetic", System.IO.File.ReadAllText(System.IO.Path.Combine(root, "data.bin"))); // data preserved
                // The file inside no longer inherits the broad entry.
                var fileRules = new System.IO.FileInfo(System.IO.Path.Combine(root, "data.bin")).GetAccessControl().GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>();
                Assert.DoesNotContain(fileRules, r => r.IdentityReference.Equals(users));
            }
        }

        // Synthetic stand-in for the local "ParvNegar Users" group: the tests never create Windows groups or change memberships.
        private static readonly System.Security.Principal.SecurityIdentifier SyntheticUsersGroup =
            new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinBackupOperatorsSid, null);

        private static System.Collections.Generic.List<System.Security.AccessControl.FileSystemAccessRule> RulesOf(string root)
            => new System.IO.DirectoryInfo(root).GetAccessControl().GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();

        [Fact]
        public void New_root_grants_the_ParvNegar_Users_group_modify_only_and_no_broad_group()
        {
            using (var dir = new TempDir("acl-group"))
            {
                var root = System.IO.Path.Combine(dir.Path, "data-root");
                Assert.Equal(ParvNegar.App.Services.AclOutcome.Created, ParvNegar.App.Services.DataFolderAcl.Prepare(root, SyntheticUsersGroup, out var report));
                Assert.True(report.IsSecure, report.ToString());
                var group = RulesOf(root).Where(r => r.IdentityReference.Equals(SyntheticUsersGroup)).ToList();
                Assert.Single(group);
                Assert.Equal(System.Security.AccessControl.AccessControlType.Allow, group[0].AccessControlType);
                Assert.Equal(System.Security.AccessControl.FileSystemRights.Modify | System.Security.AccessControl.FileSystemRights.Synchronize, group[0].FileSystemRights);
                Assert.Equal(0, (int)(group[0].FileSystemRights & (System.Security.AccessControl.FileSystemRights.ChangePermissions | System.Security.AccessControl.FileSystemRights.TakeOwnership)));
                Assert.Equal(System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit, group[0].InheritanceFlags);
                var users = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinUsersSid, null);
                var everyone = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.WorldSid, null);
                Assert.DoesNotContain(RulesOf(root), r => r.IdentityReference.Equals(users) || r.IdentityReference.Equals(everyone));
            }
        }

        [Fact]
        public void Existing_root_without_the_group_entry_gets_it_and_nothing_broader()
        {
            using (var dir = new TempDir("acl-group-existing"))
            {
                var root = System.IO.Path.Combine(dir.Path, "data-root");
                Assert.True(ParvNegar.App.Services.DataFolderAcl.EnsureCreated(root, null, out var detail), detail); // created before the group existed
                Assert.True(ParvNegar.App.Services.DataFolderAcl.Inspect(root, SyntheticUsersGroup).UsersGroupMissing);
                Assert.Equal(ParvNegar.App.Services.AclOutcome.Repaired, ParvNegar.App.Services.DataFolderAcl.Prepare(root, SyntheticUsersGroup, out var after));
                Assert.True(after.IsSecure, after.ToString());
                Assert.Contains(RulesOf(root), r => r.IdentityReference.Equals(SyntheticUsersGroup));
                Assert.Empty(after.BroadAccess);
                Assert.Equal(ParvNegar.App.Services.AclOutcome.Secure, ParvNegar.App.Services.DataFolderAcl.Prepare(root, SyntheticUsersGroup, out _));
            }
        }

        [Fact]
        public void ACL_narrowing_waits_for_the_data_root_lock_and_leaves_the_folder_unchanged_while_it_is_held()
        {
            using (var dir = new TempDir("acl-locked"))
            {
                var root = System.IO.Path.Combine(dir.Path, "data-root");
                System.IO.Directory.CreateDirectory(root); // inherits from the temp folder: needs narrowing
                using (ParvNegar.Application.Security.DataRootGuard.Acquire(root))
                {
                    var before = new System.IO.DirectoryInfo(root).GetAccessControl().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access);
                    Assert.False(ParvNegar.App.Services.DataFolderAcl.Inspect(root, null).IsSecure);
                    Assert.Equal(ParvNegar.App.Services.AclOutcome.InUse, ParvNegar.App.Services.DataFolderAcl.Prepare(root, null, out _));
                    Assert.Equal(before, new System.IO.DirectoryInfo(root).GetAccessControl().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access));
                }
                Assert.Equal(ParvNegar.App.Services.AclOutcome.Repaired, ParvNegar.App.Services.DataFolderAcl.Prepare(root, null, out var report));
                Assert.True(report.IsSecure, report.ToString());
            }
        }

        [Fact]
        public void A_junction_data_root_is_reported_unsafe_and_left_unchanged()
        {
            using (var dir = new TempDir("acl-junction"))
            {
                var target = System.IO.Path.Combine(dir.Path, "target");
                var link = System.IO.Path.Combine(dir.Path, "link");
                System.IO.Directory.CreateDirectory(target);
                var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                using (var p = System.Diagnostics.Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.WaitForExit(); Assert.Equal(0, p.ExitCode); }
                var targetAclBefore = new System.IO.DirectoryInfo(target).GetAccessControl().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access);
                Assert.Equal(ParvNegar.App.Services.AclOutcome.Unsafe, ParvNegar.App.Services.DataFolderAcl.Prepare(link, out var report));
                Assert.True(report.IsReparsePoint);
                Assert.False(ParvNegar.App.Services.DataFolderAcl.Narrow(link));
                Assert.Equal(targetAclBefore, new System.IO.DirectoryInfo(target).GetAccessControl().GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access));
                System.IO.Directory.Delete(link);
            }
        }

        [Fact]
        public void Recovery_key_is_shown_in_whole_groups_and_evidence_mode_never_shows_a_key()
        {
            var code = "AAAAA-BBBBB-CCCCC-DDDDD-EEEEE-FFFFF-GGGGG-HHHHH-IIIII-JJJJJ-KKKKK";
            var text = ParvNegar.App.ViewModels.RecoveryKeyPageViewModel.FormatCode(code);
            Assert.Equal(new[] { "AAAAA-BBBBB-CCCCC-DDDDD", "EEEEE-FFFFF-GGGGG-HHHHH", "IIIII-JJJJJ-KKKKK" }, text.Split('\n'));
            Assert.Equal(code.Replace("-", ""), text.Replace("-", "").Replace("\n", ""));
            Assert.DoesNotContain("AAAAA", ParvNegar.App.ViewModels.RecoveryKeyPageViewModel.EvidenceSample);
            Assert.Contains("SYNTHETIC", ParvNegar.App.ViewModels.RecoveryKeyPageViewModel.EvidenceSample);
        }

        [Fact]
        public void Layout_probe_detects_cut_off_controls()
        {
            RunSta(() =>
            {
                var w = Build(new SchoolProfile(Guid.NewGuid(), "x", ApprovedTitle, null), out _);
                try
                {
                    w.MinWidth = 0; w.Width = 600;
                    w.StartButton.MinWidth = 2000;
                    w.UpdateLayout();
                    Assert.Contains(LayoutProbe.CheckMain(w), p => p.StartsWith("Start cut horizontally", StringComparison.Ordinal));
                }
                finally { w.Close(); }
            });
        }

        [Fact]
        public void Window_fit_never_exceeds_the_work_area()
        {
            RunSta(() =>
            {
                var w = new Window { Width = 1100, Height = 720, MinWidth = 800, MinHeight = 600 };
                WindowFit.ClampTo(w, new Rect(0, 0, 819, 566));
                Assert.Equal(819, w.Width); Assert.Equal(566, w.Height);
                Assert.Equal(819, w.MaxWidth); Assert.Equal(566, w.MaxHeight);
                Assert.Equal(800, w.MinWidth); Assert.Equal(566, w.MinHeight);
                var small = new Window { Width = 400, Height = 300 };
                WindowFit.ClampTo(small, new Rect(0, 0, 1536, 816));
                Assert.Equal(400, small.Width); Assert.Equal(300, small.Height);
            });
        }

        [Fact]
        public void Splash_shows_the_unmodified_publisher_mark_for_two_seconds()
        {
            Assert.Equal(TimeSpan.FromSeconds(2), SplashWindow.MinimumDuration);
            RunSta(() =>
            {
                var s = new SplashWindow();
                Assert.Equal(WindowStyle.None, s.WindowStyle);
                Assert.Equal(FlowDirection.RightToLeft, s.FlowDirection);
                var img = (System.Windows.Controls.Image)s.FindName("PublisherMark");
                Assert.NotNull(img.Source);
                Assert.Equal("OAR NOVA Games Studio", System.Windows.Automation.AutomationProperties.GetName(img));
                s.Close();

                // The embedded resource is byte-identical to assets/publisher (no recolor or redraw in the build).
                var info = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/ParvNegar;component/Assets/Publisher/OAR-NOVA-Games-Logo-White.png"));
                Assert.NotNull(info);
                using (var sha = System.Security.Cryptography.SHA256.Create())
                using (var st = info.Stream)
                    Assert.Equal("75b843bf8d0d2a4f14b142e34aa5b12ba50e736f041ad06f659e4834eddcc8bb",
                                 string.Concat(sha.ComputeHash(st).Select(b => b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture))));
            });
        }

        private static System.Collections.Generic.IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var c = VisualTreeHelper.GetChild(root, i);
                if (c is T t) yield return t;
                foreach (var x in Descendants<T>(c)) yield return x;
            }
        }
    }
}
