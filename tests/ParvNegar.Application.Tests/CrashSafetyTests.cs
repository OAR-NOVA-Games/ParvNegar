using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using ParvNegar.Application.Security;
using ParvNegar.Licensing;
using ParvNegar.Security;
using ParvNegar.Tests.Shared;
using Xunit;

namespace ParvNegar.Application.Tests
{
    /// <summary>Runs ParvNegar.FaultHost as a child process that kills itself at a fault point (no finally blocks run).</summary>
    internal static class Child
    {
        public sealed class Result
        {
            public int ExitCode;
            public string Log;
            public string ShownCode;
            public bool Killed(string point) => Log.Contains("kill " + point);
        }

        public static string HostPath()
        {
            var dir = AppDomain.CurrentDomain.BaseDirectory;
            var exe = Path.Combine(dir, "ParvNegar.FaultHost.exe");
            Assert.True(File.Exists(exe), "fault host not built next to the tests: " + exe);
            return exe;
        }

        public static Process Start(Harness h, string scenario, string fault, IDictionary<string, string> extra, out string logFile, out string codeFile)
        {
            var work = TestEnvironment.NewTempDir("faulthost");
            logFile = Path.Combine(work, "log.txt");
            codeFile = Path.Combine(work, "shown-code.txt");
            File.WriteAllText(logFile, "");
            var f = new Dictionary<string, string>
            {
                ["root"] = h.Paths.Root, ["kid"] = TestIssuer.Kid, ["spki"] = Bytes.ToHex(h.Issuer.Spki), ["dpapi"] = Bytes.ToHex(h.Dpapi.MachineKey),
                ["smbios"] = h.Signals.Smbios, ["disk"] = h.Signals.Disk, ["guid"] = h.Signals.Guid,
                ["utc_ticks"] = h.Clock.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["mono_ms"] = h.Clock.MonotonicMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["scenario"] = scenario, ["fault"] = fault ?? "", ["log"] = logFile, ["shown_code"] = codeFile, ["owner"] = Harness.Owner,
            };
            if (extra != null) foreach (var kv in extra) f[kv.Key] = kv.Value;
            var fixture = Path.Combine(work, "fixture.txt");
            File.WriteAllLines(fixture, f.Select(kv => kv.Key + "=" + kv.Value), new UTF8Encoding(false));
            var psi = new ProcessStartInfo(HostPath(), "\"" + fixture + "\"") { UseShellExecute = false, CreateNoWindow = true };
            return Process.Start(psi);
        }

        /// <summary>Releases the parent's guard, runs the child to its end (or its self-kill), re-opens the installation.</summary>
        public static Result Run(Harness h, string scenario, string fault, IDictionary<string, string> extra = null)
        {
            h.Sm.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            using (var p = Start(h, scenario, fault, extra, out var log, out var code))
            {
                Assert.True(p.WaitForExit(120000), "child did not finish");
                var r = new Result { ExitCode = p.ExitCode, Log = File.ReadAllText(log), ShownCode = File.Exists(code) ? File.ReadAllText(code).Trim() : null };
                Assert.Contains("arch " + (Environment.Is64BitProcess ? "x64" : "x86"), r.Log); // the child runs the same architecture as the test
                TestEnvironment.TryDelete(Path.GetDirectoryName(log));
                h.Sm = h.NewManager();
                return r;
            }
        }
    }

    /// <summary>
    /// Recovery and credential crash-safety (PHASE-02-REVIEW-FOLLOWUP.md §5). Every case kills a real child
    /// process at one point of the operation, then checks with a fresh SessionManager that: exactly one
    /// password works, a working recovery key exists and is the expected one, no account was created, no
    /// plaintext secret is on disk, and an owner who must establish a new key gets no protected access first.
    /// </summary>
    public class CrashSafetyTests
    {
        private const string P1 = "new owner password after crash 1405";
        private const string P2 = "second owner password for checks 1405";
        private const string D0 = "delegate initial password 2026 ok";
        private const string D1 = "delegate reset password 2026 ok";

        public CrashSafetyTests() { TestEnvironment.AssertExpectedArchitecture(); }

        // ------------------------------------------------------------------ recovery on the same device

        [Theory]
        [InlineData(FaultPoints.EnvelopeAfterNewFile, false)]
        [InlineData(FaultPoints.EnvelopeAfterCommit, true)]
        [InlineData(FaultPoints.EnvelopeAfterOldRemoved, true)]
        [InlineData(FaultPoints.RecoveryAfterPasswordCommit, true)]
        [InlineData(FaultPoints.RecoveryKeyAfterPendingEnvelope, true)]
        [InlineData(FaultPoints.RecoveryKeyBeforePresentation, true)]
        public void Recovery_interrupted_before_confirmation_keeps_the_used_key_valid(string point, bool passwordCommitted)
        {
            using (var h = new Harness().Setup())
            {
                var k0 = h.RecoveryCode;
                var r = Child.Run(h, "recover", point, new Dictionary<string, string> { ["recovery_code"] = k0, ["new_password"] = P1 });
                Assert.True(r.Killed(point), r.Log);
                Assert.Null(r.ShownCode); // the new key never reached the screen
                AssertSingleOwnerAndNoPlaintext(h, k0, P1);

                var good = passwordCommitted ? P1 : Harness.OwnerPassword;
                var bad = passwordCommitted ? Harness.OwnerPassword : P1;
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.Login(Harness.Owner, bad).Result);
                Assert.True(h.Sm.Login(Harness.Owner, good).Ok);
                if (passwordCommitted)
                {
                    // The used key must be replaced before anything protected is possible.
                    Assert.Equal(AppState.RecoveryKeyConfirmationRequired, h.Sm.State);
                    Assert.Throws<UnauthorizedOperationException>(() => h.Sm.ListAccounts(h.Sm.Token));
                    Assert.Throws<UnauthorizedOperationException>(() => h.Sm.Run(h.Sm.Token, Permissions.StudentView, (c, t, a) => 0));
                }
                else Assert.Equal(AppState.Authenticated, h.Sm.State);
                h.Sm.Lock(LockReason.Logout);
                Assert.Single(Directory.GetFiles(h.Paths.Installed.RecoveryDir)); // an unconfirmed pending envelope is removed at sign-in

                // The used key still works: the installation was never without a valid recovery key.
                var again = h.Sm.RecoverOwner(Harness.Owner, k0, P2);
                Assert.True(again.Ok, again.Result.ToString());
                Assert.True(h.Sm.ConfirmRecoveryKeySaved(again.RecoveryKeyCode.Split('-').Last()));
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                h.Sm.Lock(LockReason.Logout);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, k0, P1).Result); // replaced only after confirmation
                Assert.True(h.Sm.Login(Harness.Owner, P2).Ok);
            }
        }

        [Theory]
        [InlineData(FaultPoints.RecoveryKeyBeforeConfirmCommit, false)]
        [InlineData(FaultPoints.RecoveryKeyAfterConfirmCommit, true)]
        [InlineData(FaultPoints.RecoveryKeyAfterOldRemoved, true)]
        public void Recovery_interrupted_during_confirmation_switches_keys_atomically(string point, bool confirmed)
        {
            using (var h = new Harness().Setup())
            {
                var k0 = h.RecoveryCode;
                var r = Child.Run(h, "recover-and-confirm", point, new Dictionary<string, string> { ["recovery_code"] = k0, ["new_password"] = P1 });
                Assert.True(r.Killed(point), r.Log);
                Assert.NotNull(r.ShownCode);
                AssertSingleOwnerAndNoPlaintext(h, k0, r.ShownCode, P1);
                Assert.True(h.Sm.Login(Harness.Owner, P1).Ok);
                Assert.Equal(confirmed ? AppState.Authenticated : AppState.RecoveryKeyConfirmationRequired, h.Sm.State);
                h.Sm.Lock(LockReason.Logout);
                var valid = confirmed ? r.ShownCode : k0;
                var invalid = confirmed ? k0 : r.ShownCode;
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, invalid, P2).Result);
                Assert.True(h.Sm.RecoverOwner(Harness.Owner, valid, P2).Ok);
            }
        }

        // ------------------------------------------------------------------ recovery after a Windows reinstall (device re-binding)

        [Theory]
        [InlineData(FaultPoints.RebindAfterPendingDevice, false)]
        [InlineData(FaultPoints.EnvelopeAfterNewFile, false)]
        [InlineData(FaultPoints.RebindAfterCommit, true)]
        [InlineData(FaultPoints.RebindAfterDeviceReplaced, true)]
        [InlineData(FaultPoints.RecoveryAfterPasswordCommit, true)]
        [InlineData(FaultPoints.RecoveryKeyBeforePresentation, true)]
        public void Device_rebinding_interrupted_at_any_point_is_recoverable(string point, bool committed)
        {
            using (var h = new Harness().Setup())
            {
                var k0 = h.RecoveryCode;
                var deputy = h.AddDelegate("deputy.one", D0, Permissions.StudentView);
                h.Sm.Lock(LockReason.Logout);
                h.Dpapi.MachineKey = CryptoRandom.Bytes(32); // Windows reinstalled
                h.Restart();
                Assert.Equal(AppState.RecoveryRequired, h.Sm.State);
                // The old throttle file is unverifiable under the new DPAPI key: one maximum wait first (never a reset).
                Assert.Equal(AuthResult.Throttled, h.Sm.RecoverOwner(Harness.Owner, k0, P1).Result);
                h.Clock.Advance(TimeSpan.FromSeconds(LoginThrottle.MaxDelaySeconds + 1));
                var r = Child.Run(h, "recover", point, new Dictionary<string, string> { ["recovery_code"] = k0, ["new_password"] = P1 });
                Assert.True(r.Killed(point), r.Log);
                AssertSingleOwnerAndNoPlaintext(h, k0, P1);

                if (committed)
                {
                    Assert.True(h.Sm.Login(Harness.Owner, P1).Ok);
                    Assert.Equal(AppState.RecoveryKeyConfirmationRequired, h.Sm.State);
                    var nk = h.Sm.RotateRecoveryKey(h.Sm.Token);
                    Assert.True(h.Sm.ConfirmRecoveryKeySaved(nk.RecoveryKeyCode.Split('-').Last()));
                    var d = h.Sm.ListAccounts(h.Sm.Token).Single(a => a.Id == deputy);
                    Assert.False(d.HasPassword); // delegates must be reset after a re-binding
                    h.Sm.Lock(LockReason.Logout);
                    h.Restart();
                    Assert.Equal(AppState.Locked, h.Sm.State);
                    Assert.False(File.Exists(h.Paths.Installed.DeviceSecretFile + ".new"));
                    Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, k0, P2).Result);
                    Assert.True(h.Sm.RecoverOwner(Harness.Owner, nk.RecoveryKeyCode, P2).Ok);
                }
                else
                {
                    Assert.Equal(AuthResult.InvalidCredentials, h.Sm.Login(Harness.Owner, P1).Result);
                    Assert.NotEqual(AuthResult.Success, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                    // Recovery can simply be repeated with the same key.
                    var again = h.Sm.RecoverOwner(Harness.Owner, k0, P2);
                    Assert.True(again.Ok, again.Result.ToString());
                    Assert.True(h.Sm.ConfirmRecoveryKeySaved(again.RecoveryKeyCode.Split('-').Last()));
                    h.Sm.Lock(LockReason.Logout);
                    h.Restart();
                    Assert.True(h.Sm.Login(Harness.Owner, P2).Ok);
                    Assert.Equal(AppState.Authenticated, h.Sm.State);
                }
            }
        }

        // ------------------------------------------------------------------ voluntary rotation

        [Theory]
        [InlineData(FaultPoints.RecoveryKeyAfterPendingEnvelope, false)]
        [InlineData(FaultPoints.RecoveryKeyBeforePresentation, false)]
        [InlineData(FaultPoints.RecoveryKeyBeforeConfirmCommit, false)]
        [InlineData(FaultPoints.RecoveryKeyAfterConfirmCommit, true)]
        [InlineData(FaultPoints.RecoveryKeyAfterOldRemoved, true)]
        public void Rotation_interrupted_never_leaves_the_installation_without_a_valid_key(string point, bool confirmed)
        {
            using (var h = new Harness().Setup())
            {
                var k0 = h.RecoveryCode;
                var r = Child.Run(h, "rotate", point, new Dictionary<string, string> { ["password"] = Harness.OwnerPassword });
                Assert.True(r.Killed(point), r.Log);
                AssertSingleOwnerAndNoPlaintext(h, k0, r.ShownCode);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(AppState.Authenticated, h.Sm.State); // an unconfirmed voluntary rotation changes nothing
                h.Sm.Lock(LockReason.Logout);
                if (confirmed)
                {
                    Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, k0, P1).Result);
                    Assert.True(h.Sm.RecoverOwner(Harness.Owner, r.ShownCode, P1).Ok);
                }
                else
                {
                    if (r.ShownCode != null) Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, r.ShownCode, P1).Result);
                    Assert.True(h.Sm.RecoverOwner(Harness.Owner, k0, P1).Ok);
                }
            }
        }

        // ------------------------------------------------------------------ password change and delegate reset

        [Theory]
        [InlineData(FaultPoints.EnvelopeAfterNewFile, false)]
        [InlineData(FaultPoints.EnvelopeAfterCommit, true)]
        [InlineData(FaultPoints.EnvelopeAfterOldRemoved, true)]
        public void Password_change_interrupted_leaves_exactly_one_working_password(string point, bool committed)
        {
            using (var h = new Harness().Setup())
            {
                var r = Child.Run(h, "change-password", point, new Dictionary<string, string> { ["password"] = Harness.OwnerPassword, ["new_password"] = P1 });
                Assert.True(r.Killed(point), r.Log);
                AssertSingleOwnerAndNoPlaintext(h, h.RecoveryCode, P1);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.Login(Harness.Owner, committed ? Harness.OwnerPassword : P1).Result);
                Assert.True(h.Sm.Login(Harness.Owner, committed ? P1 : Harness.OwnerPassword).Ok);
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.Single(Directory.GetFiles(h.Paths.Installed.AccountsDir)); // orphans and stale envelopes removed at sign-in
            }
        }

        [Theory]
        [InlineData(FaultPoints.EnvelopeAfterNewFile, false)]
        [InlineData(FaultPoints.EnvelopeAfterCommit, true)]
        [InlineData(FaultPoints.EnvelopeAfterOldRemoved, true)]
        public void Delegate_reset_interrupted_leaves_exactly_one_working_password(string point, bool committed)
        {
            using (var h = new Harness().Setup())
            {
                var deputy = h.AddDelegate("deputy.one", D0, Permissions.StudentView);
                var r = Child.Run(h, "reset-delegate", point, new Dictionary<string, string>
                {
                    ["password"] = Harness.OwnerPassword, ["new_password"] = D1, ["delegate_id"] = deputy.ToString("D"),
                });
                Assert.True(r.Killed(point), r.Log);
                AssertSingleOwnerAndNoPlaintext(h, h.RecoveryCode, D1);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.Login("deputy.one", committed ? D0 : D1).Result);
                Assert.True(h.Sm.Login("deputy.one", committed ? D1 : D0).Ok);
                Assert.Equal(AppState.PasswordChangeRequired, h.Sm.State); // new delegates and reset delegates must change it
                Assert.Throws<UnauthorizedOperationException>(() => h.Sm.Run(h.Sm.Token, Permissions.StudentView, (c, t, a) => 0));
            }
        }

        // ------------------------------------------------------------------ initial setup publication

        [Theory]
        [InlineData(FaultPoints.SetupBeforePublish, false)]
        [InlineData(FaultPoints.SetupAfterPublish, true)]
        [InlineData(FaultPoints.RecoveryKeyBeforePresentation, true)]
        public void Setup_interrupted_publishes_all_or_nothing_and_never_skips_the_recovery_key(string point, bool published)
        {
            using (var h = new Harness())
            {
                h.License();
                var prov = h.Issuer.Provisioning(h.LicenseFile, Harness.Owner, out var bootstrap);
                var provFile = Path.Combine(TestEnvironment.NewTempDir("prov"), "owner.pnprov");
                File.WriteAllBytes(provFile, prov);
                var r = Child.Run(h, "setup", point, new Dictionary<string, string> { ["provisioning"] = provFile, ["bootstrap"] = bootstrap, ["new_password"] = Harness.OwnerPassword });
                TestEnvironment.TryDelete(Path.GetDirectoryName(provFile));
                Assert.True(r.Killed(point), r.Log);
                Assert.Null(r.ShownCode);
                Assert.Empty(h.Paths.StagingDirs()); // removed by the next start
                if (!published)
                {
                    Assert.False(h.Paths.IsInitialized);
                    Assert.Equal(AppState.LicensedNotInitialized, h.Sm.State);
                    Assert.True(h.Sm.LoadProvisioning(prov).Ok);
                    var s = h.Sm.CompleteSetup(bootstrap, Harness.OwnerPassword);
                    Assert.True(s.Ok, s.Result.ToString());
                    Assert.True(h.Sm.ConfirmRecoveryKeySaved(s.RecoveryKeyCode.Split('-').Last()));
                    return;
                }
                AssertSingleOwnerAndNoPlaintext(h, Harness.OwnerPassword, bootstrap);
                Assert.Equal(AuthResult.AlreadyInitialized, h.Sm.LoadProvisioning(prov).Result); // one-time: no second owner
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(AppState.RecoveryKeyConfirmationRequired, h.Sm.State);
                Assert.Throws<UnauthorizedOperationException>(() => h.Sm.ListAccounts(h.Sm.Token));
                Assert.False(h.Sm.ConfirmRecoveryKeySaved("AAAAA")); // nothing to confirm: a key must be generated first
                var nk = h.Sm.RotateRecoveryKey(h.Sm.Token);
                Assert.True(h.Sm.ConfirmRecoveryKeySaved(nk.RecoveryKeyCode.Split('-').Last()));
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.Single(h.Sm.ListAccounts(h.Sm.Token));
                h.Sm.Lock(LockReason.Logout);
                Assert.True(h.Sm.RecoverOwner(Harness.Owner, nk.RecoveryKeyCode, P1).Ok);
            }
        }

        // ------------------------------------------------------------------ in-process failure (exception, finally blocks run)

        [Fact]
        public void An_exception_after_the_recovery_commit_ends_the_session_and_keeps_a_consistent_state()
        {
            using (var h = new Harness().Setup())
            {
                h.Sm.Lock(LockReason.Logout);
                FaultPoints.Hook = p => { if (p == FaultPoints.RecoveryAfterPasswordCommit) throw new IOException("simulated disk failure"); };
                try { Assert.Throws<IOException>(() => h.Sm.RecoverOwner(Harness.Owner, h.RecoveryCode, P1)); }
                finally { FaultPoints.Hook = null; }
                Assert.False(h.Sm.HasSession);
                Assert.Equal(AppState.Locked, h.Sm.State);
                Assert.True(h.Sm.Login(Harness.Owner, P1).Ok);
                Assert.Equal(AppState.RecoveryKeyConfirmationRequired, h.Sm.State);
            }
        }

        [Fact]
        public void A_rotation_that_is_not_confirmed_is_discarded_at_lock_and_the_old_key_stays_valid()
        {
            using (var h = new Harness().Setup())
            {
                var k1 = h.Sm.RotateRecoveryKey(h.Sm.Token).RecoveryKeyCode;
                Assert.Equal(2, Directory.GetFiles(h.Paths.Installed.RecoveryDir).Length); // active + pending
                Assert.False(h.Sm.ConfirmRecoveryKeySaved(h.RecoveryCode.Split('-').Last())); // the previous key's group is not accepted
                h.Sm.Lock(LockReason.Logout);
                Assert.Single(Directory.GetFiles(h.Paths.Installed.RecoveryDir));
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, k1, P1).Result);
                Assert.True(h.Sm.RecoverOwner(Harness.Owner, h.RecoveryCode, P1).Ok);
            }
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>One owner, no extra accounts, no staging folders, no plaintext secret in any file of the data root.</summary>
        private static void AssertSingleOwnerAndNoPlaintext(Harness h, params string[] secrets)
        {
            Assert.Empty(h.Paths.StagingDirs());
            foreach (var (path, bytes) in h.AllFiles())
                foreach (var s in secrets.Where(x => x != null))
                {
                    Assert.False(Contains(bytes, Encoding.UTF8.GetBytes(s)), "plaintext secret in " + Path.GetFileName(path));
                    Assert.False(Contains(bytes, Encoding.Unicode.GetBytes(s)), "plaintext secret (UTF-16) in " + Path.GetFileName(path));
                    var raw = TypedCode.Decode(s, 32, TypedCode.RecoveryKeyPurpose);
                    if (raw != null) Assert.False(Contains(bytes, raw), "raw recovery key in " + Path.GetFileName(path));
                }
        }

        private static bool Contains(byte[] h, byte[] n)
        {
            for (int i = 0; i <= h.Length - n.Length; i++) { int j = 0; while (j < n.Length && h[i + j] == n[j]) j++; if (j == n.Length) return true; }
            return false;
        }
    }
}
