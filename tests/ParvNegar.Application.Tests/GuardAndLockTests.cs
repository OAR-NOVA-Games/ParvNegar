using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ParvNegar.Application.Security;
using ParvNegar.Tests.Shared;
using Xunit;

namespace ParvNegar.Application.Tests
{
    /// <summary>Installation-wide exclusive data-root guard (PHASE-02-REVIEW-FOLLOWUP.md §6), across real processes.</summary>
    public class DataRootGuardTests
    {
        public DataRootGuardTests() { TestEnvironment.AssertExpectedArchitecture(); }

        [Fact]
        public void A_second_manager_on_the_same_root_fails_closed_until_the_first_is_disposed()
        {
            using (var h = new Harness())
            {
                Assert.Throws<DataRootInUseException>(() => h.NewManager());
                h.Sm.Dispose();
                h.Sm = h.NewManager();
                Assert.True(File.Exists(Path.Combine(h.Paths.Root, DataRootGuard.LockFileName)));
            }
        }

        [Fact]
        public void Distinct_installation_roots_do_not_block_each_other()
        {
            using (var a = new Harness())
            using (var b = new Harness())
            {
                Assert.Equal(AppState.Unlicensed, a.Sm.State);
                Assert.Equal(AppState.Unlicensed, b.Sm.State);
            }
        }

        [Fact]
        public void Another_process_holding_the_root_blocks_startup_setup_and_recovery_until_it_ends()
        {
            using (var h = new Harness().Setup())
            {
                h.Sm.Dispose();
                var ready = Path.Combine(TestEnvironment.NewTempDir("guard"), "ready.txt");
                using (var p = Child.Start(h, "hold", null, new Dictionary<string, string> { ["ready"] = ready, ["hold_ms"] = "120000" }, out var log, out _))
                {
                    WaitFor(() => File.Exists(ready), "child holds the guard");
                    // Normal startup, recovery and setup all need a SessionManager: none can be created.
                    Assert.Throws<DataRootInUseException>(() => h.NewManager());
                    Assert.Throws<DataRootInUseException>(() => DataRootGuard.Acquire(h.Paths.Root));
                    // Process termination while holding the guard: the OS releases it, no manual clean-up.
                    p.Kill();
                    Assert.True(p.WaitForExit(30000));
                }
                h.Sm = h.NewManager();
                Assert.Equal(AppState.Locked, h.Sm.State);
                Assert.True(h.Sm.RecoverOwner(Harness.Owner, h.RecoveryCode, "recovered after the other process ended 1405").Ok);
                TestEnvironment.TryDelete(Path.GetDirectoryName(ready));
            }
        }

        [Fact]
        public void Simultaneous_startup_of_several_processes_admits_exactly_one()
        {
            using (var h = new Harness())
            {
                h.Sm.Dispose();
                var dir = TestEnvironment.NewTempDir("guard-race");
                var procs = new List<(Process p, string log)>();
                for (int i = 0; i < 4; i++)
                {
                    var p = Child.Start(h, "hold", null, new Dictionary<string, string> { ["ready"] = Path.Combine(dir, "ready-" + i), ["hold_ms"] = "4000" }, out var log, out _);
                    procs.Add((p, log));
                }
                foreach (var x in procs) Assert.True(x.p.WaitForExit(120000));
                var codes = procs.Select(x => x.p.ExitCode).ToList();
                foreach (var x in procs) x.p.Dispose();
                // 9 = held the guard; 3 = refused because another process held it.
                Assert.All(codes, c => Assert.True(c == 9 || c == 3, "unexpected exit code " + c));
                Assert.Contains(9, codes);
                // A process that started after the first holder ended may hold it too, but never at the same time.
                var spans = procs.Select(x => File.ReadAllLines(x.log)).Where(l => l.Any(s => s.StartsWith("holding ", StringComparison.Ordinal)))
                    .Select(l => (from: long.Parse(l.First(s => s.StartsWith("holding ", StringComparison.Ordinal)).Substring(8)), to: long.Parse(l.First(s => s.StartsWith("released ", StringComparison.Ordinal)).Substring(9))))
                    .OrderBy(s => s.from).ToList();
                for (int i = 1; i < spans.Count; i++) Assert.True(spans[i].from >= spans[i - 1].to, "two processes held the data root at the same time");
                TestEnvironment.TryDelete(dir);
                h.Sm = h.NewManager();
            }
        }

        [Fact]
        public void A_reparse_point_data_root_is_refused()
        {
            using (var dir = new TempDir("junction"))
            {
                var target = Path.Combine(dir.Path, "target");
                var link = Path.Combine(dir.Path, "link");
                Directory.CreateDirectory(target);
                var psi = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                using (var p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.WaitForExit(); Assert.Equal(0, p.ExitCode); }
                var ex = Assert.Throws<DataRootUnavailableException>(() => DataRootGuard.Acquire(link));
                Assert.Equal("reparse-point", ex.Reason);
                Directory.Delete(link);
            }
        }

        internal static void WaitFor(Func<bool> condition, string what)
        {
            var sw = Stopwatch.StartNew();
            while (!condition()) { if (sw.Elapsed > TimeSpan.FromSeconds(60)) throw new TimeoutException(what); Thread.Sleep(50); }
        }
    }

    /// <summary>License replacement rules (PHASE-02-REVIEW-FOLLOWUP.md §10).</summary>
    public class LicenseReplacementTests
    {
        public LicenseReplacementTests() { TestEnvironment.AssertExpectedArchitecture(); }

        [Fact]
        public void A_lower_revision_of_the_installed_license_never_replaces_the_higher_one()
        {
            using (var h = new Harness())
            {
                h.Sm.GenerateActivationRequest(out var req);
                var id = Guid.NewGuid();
                Assert.True(h.Sm.ImportLicense(h.Issuer.License(req, id, revision: 2)).IsValid);
                var installed = File.ReadAllBytes(h.Paths.LicenseFile);
                var old = h.Sm.ImportLicense(h.Issuer.License(req, id, revision: 1));
                Assert.Equal(ParvNegar.Licensing.LicenseStatus.Superseded, old.Status);
                Assert.Equal(installed, File.ReadAllBytes(h.Paths.LicenseFile));
                Assert.Equal(2, h.Sm.License.Claims.LicenseRevision);
                Assert.True(h.Sm.ImportLicense(h.Issuer.License(req, id, revision: 2)).IsValid); // same revision again: harmless
                Assert.True(h.Sm.ImportLicense(h.Issuer.License(req, id, revision: 3)).IsValid);
                Assert.Equal(3, h.Sm.License.Claims.LicenseRevision);
                Assert.Equal(AppState.LicensedNotInitialized, h.Sm.State);
            }
        }
    }

    /// <summary>Lock and authorization at the service boundary (PHASE-02-REVIEW-FOLLOWUP.md §8). Simulated events, real threads.</summary>
    public class LockBoundaryTests
    {
        public LockBoundaryTests() { TestEnvironment.AssertExpectedArchitecture(); }

        [Fact]
        public void The_inactivity_timeout_is_enforced_by_authorization_even_without_the_ui_timer()
        {
            using (var h = new Harness().Setup())
            {
                var token = h.Sm.Token;
                h.Clock.Advance(TimeSpan.FromMinutes(15)); // CheckInactivity is never called
                Assert.Throws<SessionExpiredException>(() => h.Sm.ListAccounts(token));
                DataRootGuardTests.WaitFor(() => !h.Sm.HasSession, "session ended");
                Assert.Equal(AppState.Locked, h.Sm.State);
            }
        }

        [Fact]
        public void Late_input_does_not_revive_an_expired_session()
        {
            using (var h = new Harness().Setup())
            {
                var token = h.Sm.Token;
                h.Clock.Advance(TimeSpan.FromMinutes(16));
                h.Sm.Touch();
                Assert.Throws<SessionExpiredException>(() => h.Sm.Run(token, Permissions.AuditView, (c, t, a) => 0));
            }
        }

        [Fact]
        public void A_lock_request_during_a_long_operation_returns_quickly_and_the_operation_rolls_back()
        {
            using (var h = new Harness().Setup())
            {
                var token = h.Sm.Token;
                var cancel = h.Sm.SessionCancellation(token);
                var started = new ManualResetEventSlim();
                var release = new ManualResetEventSlim();
                var op = Task.Run(() => h.Sm.Run(token, Permissions.AccountsManage, (c, tx, a) =>
                {
                    var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = "UPDATE account SET display_name='changed during lock';"; cmd.ExecuteNonQuery();
                    started.Set();
                    release.Wait(TimeSpan.FromSeconds(60));
                    return 0;
                }));
                Assert.True(started.Wait(TimeSpan.FromSeconds(30)));
                var sw = Stopwatch.StartNew();
                Assert.False(h.Sm.RequestLock(LockReason.WindowsLock, TimeSpan.FromMilliseconds(200))); // the handler does not wait for the operation
                Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), "lock request blocked for " + sw.Elapsed);
                Assert.True(cancel.IsCancellationRequested); // background work is told to stop at once
                release.Set();
                var ex = Assert.ThrowsAny<Exception>(() => op.GetAwaiter().GetResult());
                Assert.IsType<SessionExpiredException>(ex);
                DataRootGuardTests.WaitFor(() => !h.Sm.HasSession, "lock completed");
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.DoesNotContain(h.Sm.ListAccounts(h.Sm.Token), x => x.DisplayName == "changed during lock");
            }
        }

        [Fact]
        public void Queued_operations_after_a_lock_request_are_refused()
        {
            using (var h = new Harness().Setup())
            {
                var token = h.Sm.Token;
                Assert.True(h.Sm.RequestLock(LockReason.Suspend, TimeSpan.FromSeconds(5)));
                Assert.Throws<SessionExpiredException>(() => h.Sm.Run(token, Permissions.AuditView, (c, t, a) => 0));
                Assert.Throws<SessionExpiredException>(() => h.Sm.RotateRecoveryKey(token));
                Assert.False(h.Sm.HasSession);
            }
        }

        [Fact]
        public void Simultaneous_lock_requests_do_not_deadlock_and_raise_one_lock_event()
        {
            using (var h = new Harness().Setup())
            {
                int events = 0;
                h.Sm.Locked += (s, r) => Interlocked.Increment(ref events);
                var reasons = new[] { LockReason.WindowsLock, LockReason.Suspend, LockReason.SessionSwitch, LockReason.Inactivity, LockReason.Explicit, LockReason.WindowsLock, LockReason.Suspend, LockReason.Logout };
                var tasks = reasons.Select(r => Task.Run(() => { if (r == LockReason.Explicit || r == LockReason.Logout) h.Sm.Lock(r); else h.Sm.RequestLock(r, TimeSpan.FromSeconds(2)); })).ToArray();
                Assert.True(Task.WaitAll(tasks, TimeSpan.FromSeconds(30)), "deadlock");
                DataRootGuardTests.WaitFor(() => !h.Sm.HasSession, "locked");
                Thread.Sleep(300); // queued completions, if any
                Assert.Equal(1, Volatile.Read(ref events));
                Assert.Equal(AppState.Locked, h.Sm.State);
            }
        }

        [Fact]
        public void Disabling_or_resetting_a_signed_in_delegate_ends_the_delegate_session_at_the_next_operation()
        {
            using (var h = new Harness().Setup())
            {
                var id = h.AddDelegate("deputy.one", "delegate initial password 2026", Permissions.StudentView);
                h.Sm.Lock(LockReason.Logout);
                Assert.True(h.Sm.Login("deputy.one", "delegate initial password 2026").Ok);
                Assert.True(h.Sm.ChangePassword("delegate initial password 2026", "delegate own password 2026 ok").Ok);
                var delegateToken = h.Sm.Token;
                Assert.Equal(0, h.Sm.Run(delegateToken, Permissions.StudentView, (c, t, a) => 0));
                // The owner disables the account from the database side (as a second session would): next call fails.
                var cmd = SessionConnection(h).CreateCommand();
                cmd.CommandText = "UPDATE account SET status=2 WHERE username='deputy.one';";
                cmd.ExecuteNonQuery();
                Assert.Throws<SessionExpiredException>(() => h.Sm.Run(delegateToken, Permissions.StudentView, (c, t, a) => 0));
                DataRootGuardTests.WaitFor(() => !h.Sm.HasSession, "session ended");
                Assert.Equal(AuthResult.AccountDisabled, h.Sm.Login("deputy.one", "delegate own password 2026 ok").Result);
            }
        }

        private static Microsoft.Data.Sqlite.SqliteConnection SessionConnection(Harness h)
        {
            var f = typeof(SessionManager).GetField("_session", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var s = (Session)f.GetValue(h.Sm);
            return s.Connection;
        }
    }
}
