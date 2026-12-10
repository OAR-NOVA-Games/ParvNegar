using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using ParvNegar.Application.Security;
using ParvNegar.Application.Tests;
using ParvNegar.Security;
using ParvNegar.Tests.Shared;
using Xunit;

namespace ParvNegar.Qualification.Tests
{
    /// <summary>
    /// A real Phase 2 build (ParvNegar.FaultHost compiled from the reviewed Phase 2 merge 0c63d8f, path in
    /// PARVNEGAR_PHASE2_FAULTHOST) tries to sign in to Phase 3A installations. It must refuse before any protected
    /// mutation: the marker, databases, envelopes and license stay byte-identical (PHASE-03A-DESIGN §18.6).
    /// </summary>
    public class Phase2DowngradeTests
    {
        private static string Phase2Host()
        {
            var exe = Environment.GetEnvironmentVariable("PARVNEGAR_PHASE2_FAULTHOST");
            Assert.False(string.IsNullOrEmpty(exe), "PARVNEGAR_PHASE2_FAULTHOST is not set (run tools/Run-DowngradeCheck.ps1)");
            Assert.True(File.Exists(exe), "Phase 2 fault host missing: " + exe);
            return exe;
        }

        /// <summary>Protected files: everything except the pre-unlock throttle and journal, the lock file and SQLite sidecars.</summary>
        private static Dictionary<string, string> Snapshot(Harness h)
            => Directory.EnumerateFiles(h.Paths.Root, "*", SearchOption.AllDirectories)
                .Where(f =>
                {
                    var n = Path.GetFileName(f);
                    return n != DataRootGuard.LockFileName && n != "throttle.pnth" && n != "journal.pnj" && !n.EndsWith("-wal", StringComparison.Ordinal) && !n.EndsWith("-shm", StringComparison.Ordinal);
                })
                .ToDictionary(f => f.Substring(h.Paths.Root.Length), f => Bytes.ToHex(Bytes.Sha256(Harness.ReadShared(f))));

        private static (int exit, string log) RunPhase2(Harness h, string scenario)
        {
            h.Sm.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            var work = TestEnvironment.NewTempDir("phase2");
            var log = Path.Combine(work, "log.txt");
            File.WriteAllText(log, "");
            var f = new Dictionary<string, string>
            {
                ["root"] = h.Paths.Root, ["kid"] = TestIssuer.Kid, ["spki"] = Bytes.ToHex(h.Issuer.Spki), ["dpapi"] = Bytes.ToHex(h.Dpapi.MachineKey),
                ["smbios"] = h.Signals.Smbios, ["disk"] = h.Signals.Disk, ["guid"] = h.Signals.Guid,
                ["utc_ticks"] = h.Clock.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["mono_ms"] = h.Clock.MonotonicMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["scenario"] = scenario, ["fault"] = "", ["log"] = log, ["shown_code"] = Path.Combine(work, "code.txt"), ["owner"] = Harness.Owner,
                ["password"] = Harness.OwnerPassword, ["new_password"] = "phase 2 binary must never change this 1405", ["recovery_code"] = h.RecoveryCode,
            };
            var fixture = Path.Combine(work, "fixture.txt");
            File.WriteAllLines(fixture, f.Select(kv => kv.Key + "=" + kv.Value), new UTF8Encoding(false));
            using (var p = Process.Start(new ProcessStartInfo(Phase2Host(), "\"" + fixture + "\"") { UseShellExecute = false, CreateNoWindow = true }))
            {
                Assert.True(p.WaitForExit(120000));
                var text = File.ReadAllText(log);
                Console.WriteLine("PHASE2 " + scenario + " exit=" + p.ExitCode + " log=" + text.Replace(Environment.NewLine, " | "));
                return (p.ExitCode, text); // the caller snapshots before a Phase 3A manager touches the root again
            }
        }

        /// <summary>Re-opens with the Phase 3A build. The Phase 2 child's failed attempts throttled the account; the test clock moves past the maximum delay.</summary>
        private static void Reopen(Harness h)
        {
            h.Clock.Advance(TimeSpan.FromMinutes(11));
            h.Sm = h.NewManager();
        }

        private static void Rotate(Harness h)
        {
            Assert.True(h.Sm.Reauthenticate(h.Sm.Token, Harness.OwnerPassword, SecurityIntent.Rotation, out var t).Ok);
            var b = h.Sm.BeginRotation(h.Sm.Token, t);
            Assert.True(b.Ok, b.Result.ToString());
            Assert.True(h.Sm.ConfirmOperationRecoveryKey(b.RecoveryKeyCode.Split('-').Last()).Ok);
            h.RecoveryCode = b.RecoveryKeyCode;
        }

        private static void AssertRefusedWithoutChange(Harness h, string scenario)
        {
            var before = Snapshot(h);
            var (exit, log) = RunPhase2(h, scenario);
            Assert.NotEqual(0, exit);
            Assert.Contains("failed", log);
            var after = Snapshot(h);
            Assert.Equal(before.Keys.OrderBy(x => x), after.Keys.OrderBy(x => x));
            foreach (var kv in before) Assert.True(after[kv.Key] == kv.Value, "Phase 2 binary changed " + kv.Key);
            Reopen(h);
        }

        [Fact]
        public void Phase_2_refuses_a_schema_3_installation_in_the_legacy_layout()
        {
            using (var h = new Harness().Setup())
            {
                h.Sm.Lock(LockReason.Logout);
                AssertRefusedWithoutChange(h, "change-password");
                AssertRefusedWithoutChange(h, "recover");
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok); // the Phase 3A build still works
            }
        }

        [Fact]
        public void Phase_2_refuses_a_rotated_installation_with_marker_v2()
        {
            using (var h = new Harness().Setup())
            {
                Rotate(h);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.True(h.Sm.DeclineFreshBackup(h.Sm.Token));
                h.Sm.Lock(LockReason.Logout);
                AssertRefusedWithoutChange(h, "change-password");
                AssertRefusedWithoutChange(h, "recover");
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Phase_2_with_an_old_v1_marker_substituted_before_retirement_still_refuses(bool retainWitness)
        {
            using (var h = new Harness().Setup())
            {
                var v1 = File.ReadAllBytes(h.Paths.MarkerFile);
                var sourceRecoveryCode = h.RecoveryCode;
                Rotate(h); // committed; the legacy generation is retained until the post-commit steps
                h.Sm.Dispose();
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                File.WriteAllBytes(h.Paths.MarkerFile, v1); // an old marker substituted while the retired data still exists
                if (!retainWitness) File.Delete(GenerationWitness.PathFor(h.Paths));
                AssertRefusedWithoutChange(h, "change-password"); // the Phase 3A manager is not running: Phase 2 sees the V1 marker
                if (retainWitness)
                {
                    Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                    Assert.Equal(AppState.SecurityMaintenance, h.Sm.State);
                }
                else
                {
                    h.RecoveryCode = sourceRecoveryCode;
                    AssertRefusedWithoutChange(h, "recover");
                    Assert.Equal(AuthResult.GenerationAmbiguous, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                    Assert.False(h.Sm.HasSession);
                }
            }
        }
    }
}
