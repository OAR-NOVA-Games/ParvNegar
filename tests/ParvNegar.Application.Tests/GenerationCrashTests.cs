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
    /// <summary>
    /// Phase 3A crash safety (PHASE-03A-DESIGN §14, §18.3): a real child process (ParvNegar.FaultHost) kills itself at
    /// each durable transition of a rotation, transfer, backup offer, retirement, rollback or license import. A fresh
    /// SessionManager then checks the recoverable state: authoritative generation, exactly one Owner, which password
    /// and which recovery key work, record equality, no plaintext secret on disk, and audit verification.
    /// </summary>
    public class GenerationCrashTests
    {
        public GenerationCrashTests() { TestEnvironment.AssertExpectedArchitecture(); }

        private static Dictionary<string, string> Owner(params (string k, string v)[] extra)
        {
            var d = new Dictionary<string, string> { ["password"] = Harness.OwnerPassword };
            foreach (var (k, v) in extra) d[k] = v;
            return d;
        }

        private static void AssertCommonInvariants(Harness h, string owner, string ownerPw, params string[] secrets)
        {
            Gen.AssertNoPlaintext(h, secrets.Concat(new[] { ownerPw, "دانش‌آموز آزمایشی 1" }).ToArray());
        }

        [Theory]
        [InlineData(FaultPoints.RotationAfterBegin)]
        [InlineData(FaultPoints.RotationAfterCopy)]
        [InlineData(FaultPoints.RotationBeforeRekey)]
        [InlineData(FaultPoints.RotationAfterRekey)]
        [InlineData(FaultPoints.RotationAfterRekeyVerified)]
        [InlineData(FaultPoints.RotationAfterStagingCommit)]
        [InlineData(FaultPoints.RotationAfterOwnerEnvelope)]
        [InlineData(FaultPoints.RotationAfterPendingRecovery)]
        [InlineData(FaultPoints.RotationAfterConfirm)]
        [InlineData(FaultPoints.RotationAfterStagingRename)]
        public void Rotation_killed_before_the_marker_commit_rolls_back_to_the_source_generation(string point)
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 25);
                var before = Gen.Students(h);
                var k0 = h.RecoveryCode;
                var r = Child.Run(h, "lmk-rotate", point, Owner());
                Assert.True(r.Killed(point), r.Log);
                Assert.True(Gen.Marker(h).IsLegacy);
                AssertCommonInvariants(h, Harness.Owner, Harness.OwnerPassword, k0, r.ShownCode);

                var login = h.Sm.Login(Harness.Owner, Harness.OwnerPassword);
                Assert.Equal(AuthResult.InterruptedOperationRolledBack, login.Result);
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.Empty(Gen.GenerationDirs(h));
                Assert.Equal(before, Gen.Students(h));
                Assert.True(h.Sm.VerifyAudit(h.Sm.Token).Intact);
                h.Sm.Lock(LockReason.Logout);
                if (r.ShownCode != null)
                    Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, r.ShownCode, "shown key never valid 1405 ok").Result);
                var rec = h.Sm.RecoverOwner(Harness.Owner, k0, "old key still valid after crash 1405");
                Assert.True(rec.Ok, rec.Result.ToString());
            }
        }

        [Theory]
        [InlineData(FaultPoints.RotationAfterMarker)]
        [InlineData(FaultPoints.RotationAfterWitness)]
        [InlineData(FaultPoints.RotationAfterCommitRecorded)]
        public void Rotation_killed_after_the_marker_commit_rolls_forward(string point)
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 25);
                var before = Gen.Students(h);
                var k0 = h.RecoveryCode;
                var r = Child.Run(h, "lmk-rotate", point, Owner());
                Assert.True(r.Killed(point), r.Log);
                Assert.False(Gen.Marker(h).IsLegacy);
                Assert.NotNull(r.ShownCode);
                AssertCommonInvariants(h, Harness.Owner, Harness.OwnerPassword, k0, r.ShownCode);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, k0, "old key must not work 1405 ok").Result);
                Gen.Finish(h);
                Assert.Equal(before, Gen.Students(h));
                Assert.True(h.Sm.VerifyAudit(h.Sm.Token).Intact);
                Assert.Equal(GenerationWitness.Read(h.Paths, new GuardKey(h.Paths, h.Dpapi), Gen.Marker(h).InstallId).GenerationNumber, Gen.Marker(h).GenerationNumber);
                h.Sm.Lock(LockReason.Logout);
                var rec = h.Sm.RecoverOwner(Harness.Owner, r.ShownCode, "new key works after crash 1405 ok");
                Assert.True(rec.Ok, rec.Result.ToString());
            }
        }

        [Theory]
        [InlineData(FaultPoints.RetireAfterRetiring)]
        [InlineData(FaultPoints.RetireDuring)]
        [InlineData(FaultPoints.RetireAfterComplete)]
        [InlineData(FaultPoints.BackupOfferAfterDecision)]
        public void Retirement_killed_at_any_step_finishes_at_the_next_sign_in(string point)
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 5);
                var before = Gen.Students(h);
                Gen.Rotate(h);
                var r = Child.Run(h, "maintenance-decline", point, Owner());
                Assert.True(r.Killed(point), r.Log);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.False(Directory.Exists(h.Paths.Installed.DataDir));
                Assert.Equal(before, Gen.Students(h));
            }
        }

        [Fact]
        public void Backup_offer_killed_after_the_archive_offers_the_backup_again()
        {
            using (var h = new Harness().Setup())
            using (var outDir = new TempDir("bk-crash"))
            {
                Gen.Rotate(h);
                var r = Child.Run(h, "maintenance-backup", FaultPoints.BackupOfferAfterArchive,
                    Owner(("archive", outDir.File("a.pnbk")), ("passphrase", "fresh backup passphrase 1405 ok")));
                Assert.True(r.Killed(FaultPoints.BackupOfferAfterArchive), r.Log);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(MaintenanceStep.BackupOffer, h.Sm.GetMaintenanceStatus().Step); // the decision was not recorded
                Assert.True(Directory.Exists(h.Paths.Installed.DataDir)); // nothing retired yet
                Assert.True(h.Sm.DeclineFreshBackup(h.Sm.Token));
                Assert.Equal(AppState.Authenticated, h.Sm.State);
            }
        }

        [Theory]
        [InlineData(FaultPoints.RollbackBeforeDelete)]
        [InlineData(FaultPoints.RollbackAfterDelete)]
        public void Rollback_killed_midway_is_repeated_at_the_next_sign_in(string point)
        {
            using (var h = new Harness().Setup())
            {
                var k0 = h.RecoveryCode;
                var first = Child.Run(h, "lmk-rotate", FaultPoints.RotationAfterPendingRecovery, Owner());
                Assert.True(first.Killed(FaultPoints.RotationAfterPendingRecovery), first.Log);
                var r = Child.Run(h, "owner-login", point, Owner());
                Assert.True(r.Killed(point), r.Log);
                Assert.Equal(AuthResult.InterruptedOperationRolledBack, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                Assert.Empty(Gen.GenerationDirs(h));
                h.Sm.Lock(LockReason.Logout);
                Assert.True(h.Sm.RecoverOwner(Harness.Owner, k0, "old key valid after double crash 1405").Ok);
            }
        }

        [Fact]
        public void Without_a_witness_a_final_name_target_is_never_rolled_back_automatically()
        {
            using (var h = new Harness().Setup())
            {
                var r = Child.Run(h, "lmk-rotate", FaultPoints.RotationAfterStagingRename, Owner());
                Assert.True(r.Killed(FaultPoints.RotationAfterStagingRename), r.Log);
                File.Delete(GenerationWitness.PathFor(h.Paths));
                h.Restart();
                // Fail closed and keep everything; the state is reported as the resolvable ambiguity (ADR-P3A-05), never rolled back.
                Assert.Equal(AuthResult.GenerationAmbiguous, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                Assert.False(h.Sm.HasSession);
                Assert.True(Gen.Marker(h).IsLegacy);
                Assert.Single(Gen.GenerationDirs(h)); // the possibly committed target is kept
            }
        }

        /// <summary>
        /// S3′ (final-name target renamed, marker not replaced) followed by a Windows reinstall: the witness is
        /// unreadable, so a commit cannot be ruled out. Ordinary sign-in and recovery still fail closed and keep both
        /// generations: no automatic selection, no deletion. The explicit dual-key forward completion that resolves it
        /// (ADR-P3A-05, PHASE-03A-REPORT §8 closure) is tested in AmbiguousGenerationTests.
        /// </summary>
        [Fact]
        public void Interrupted_after_the_staging_rename_and_then_reinstalled_fails_closed_and_keeps_both_generations()
        {
            using (var h = new Harness().Setup())
            {
                var k0 = h.RecoveryCode;
                var r = Child.Run(h, "lmk-rotate", FaultPoints.RotationAfterStagingRename, Owner());
                Assert.True(r.Killed(FaultPoints.RotationAfterStagingRename), r.Log);
                h.Sm.Dispose();
                h.Dpapi.MachineKey = CryptoRandom.Bytes(32);
                h.Sm = h.NewManager();
                Assert.Equal(AppState.RecoveryRequired, h.Sm.State);
                Assert.Equal(AuthResult.Throttled, h.Sm.RecoverOwner(Harness.Owner, h.RecoveryCode, "first attempt after reinstall 1405 ok").Result); // one maximum wait (RECOVERY-POLICY §4)
                h.Clock.Advance(TimeSpan.FromSeconds(LoginThrottle.MaxDelaySeconds + 1));
                Assert.Equal(AuthResult.GenerationAmbiguous, h.Sm.RecoverOwner(Harness.Owner, k0, "old key after reinstall 1405 ok").Result);
                Assert.False(h.Sm.HasSession);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, r.ShownCode, "new key alone after reinstall 1405").Result);
                Assert.True(Gen.Marker(h).IsLegacy);
                Assert.Single(Gen.GenerationDirs(h)); // the confirmed target is kept
                Assert.True(Directory.Exists(h.Paths.Installed.DataDir)); // the source is kept
            }
        }

        [Theory]
        [InlineData(FaultPoints.RotationAfterStagingCommit, false)]
        [InlineData(FaultPoints.RotationAfterConfirm, false)]
        [InlineData(FaultPoints.RotationAfterMarker, true)]
        [InlineData(FaultPoints.RotationAfterCommitRecorded, true)]
        public void Transfer_killed_keeps_exactly_one_owner_on_both_sides_of_the_commit(string point, bool committed)
        {
            using (var h = new Harness().Setup())
            {
                var rid = h.AddDelegate("crash.recipient", Gen.DelegatePw, Permissions.StudentView);
                var k0 = h.RecoveryCode;
                var r = Child.Run(h, "lmk-transfer", point, Owner(("recipient_id", rid.ToString("D")), ("recipient_password", Gen.DelegatePw), ("recipient_new_password", Gen.RecipientPw)));
                Assert.True(r.Killed(point), r.Log);
                AssertCommonInvariants(h, Harness.Owner, Harness.OwnerPassword, k0, r.ShownCode, Gen.RecipientPw);
                if (!committed)
                {
                    Assert.Equal(AuthResult.InterruptedOperationRolledBack, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                    var accounts = h.Sm.ListAccounts(h.Sm.Token);
                    Assert.Single(accounts, a => a.Role == AccountRole.Owner && a.Status == AccountStatus.Active);
                    Assert.Equal(AccountRole.Delegate, accounts.Single(a => a.Id == rid).Role);
                    h.Sm.Lock(LockReason.Logout);
                    Assert.True(h.Sm.Login("crash.recipient", Gen.DelegatePw).Ok);
                }
                else
                {
                    Assert.Equal(AuthResult.InvalidCredentials, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                    Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, k0, "outgoing owner key invalid 1405").Result);
                    Gen.Finish(h, "crash.recipient", Gen.RecipientPw);
                    var accounts = h.Sm.ListAccounts(h.Sm.Token);
                    Assert.Single(accounts, a => a.Role == AccountRole.Owner && a.Status == AccountStatus.Active);
                    Assert.Equal(AccountRole.Owner, accounts.Single(a => a.Id == rid).Role);
                }
            }
        }

        [Theory]
        [InlineData(FaultPoints.LicenseAfterPendingFile)]
        [InlineData(FaultPoints.LicenseAfterFloorCommit)]
        [InlineData(FaultPoints.LicenseAfterPromote)]
        public void License_import_killed_at_each_step_ends_with_the_higher_revision_and_a_monotonic_floor(string point)
        {
            using (var h = new Harness().Setup())
            using (var outDir = new TempDir("lic-crash"))
            {
                var claims = LicenseClaims.FromPayload(SignedEnvelope.Parse(h.LicenseFile).Payload);
                h.Sm.GenerateActivationRequest(out var req);
                var r2 = h.Issuer.License(req, Guid.ParseExact(claims.LicenseId, "D"), 2);
                File.WriteAllBytes(outDir.File("r2.pnlic"), r2);
                var r = Child.Run(h, "license-import", point, Owner(("license", outDir.File("r2.pnlic"))));
                Assert.True(r.Killed(point), r.Log);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.Equal(r2, File.ReadAllBytes(h.Paths.LicenseFile));
                Assert.False(File.Exists(h.Paths.LicenseFile + ".pending"));
                Assert.Equal(LicenseStatus.Superseded, h.Sm.ImportLicense(h.LicenseFile).Status); // revision 1 is below the floor now
            }
        }

        /// <summary>
        /// The parent kills the child right after it reports that the native rekey is starting. This is a timed kill,
        /// not a deterministic native fault point: the result records whether the rekey's rollback journal existed.
        /// </summary>
        [Fact]
        public void Kill_while_the_copy_is_being_rekeyed_leaves_no_plaintext_and_rolls_back()
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 150000); // a database large enough (tens of MB) that the native rekey takes measurable time
                var before = Gen.Students(h);
                var k0 = h.RecoveryCode;
                h.Sm.Dispose();
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                var signal = Path.Combine(TestEnvironment.NewTempDir("signal"), "signal.txt");
                bool journalSeen = false;
                using (var p = Child.Start(h, "lmk-rotate", "signal:" + FaultPoints.RotationBeforeRekey, Owner(("signal", signal)), out var log, out var code))
                {
                    var sw = Stopwatch.StartNew();
                    while (!File.Exists(signal) && !p.HasExited && sw.Elapsed < TimeSpan.FromSeconds(120)) System.Threading.Thread.Sleep(1);
                    Assert.True(File.Exists(signal), File.ReadAllText(log));
                    p.Kill();
                    p.WaitForExit(30000);
                    var staging = Directory.GetDirectories(Generations.GenerationsDir(h.Paths)).SingleOrDefault();
                    journalSeen = staging != null && Directory.GetFiles(Path.Combine(staging, "data"), "*-journal").Any();
                    Console.WriteLine("NATIVE_REKEY_KILL journal_present=" + journalSeen);
                }
                h.Sm = h.NewManager();
                Gen.AssertNoPlaintext(h, Harness.OwnerPassword, k0, "دانش‌آموز آزمایشی 1", "synthetic-1");
                Assert.Equal(AuthResult.InterruptedOperationRolledBack, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                Assert.Equal(before, Gen.Students(h));
                Assert.Empty(Gen.GenerationDirs(h));
            }
        }
    }
}
