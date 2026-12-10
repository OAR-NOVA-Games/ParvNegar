using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using ParvNegar.Application.Security;
using ParvNegar.Licensing;
using ParvNegar.Security;
using ParvNegar.Storage;
using ParvNegar.Tests.Shared;
using Xunit;

namespace ParvNegar.Application.Tests
{
    /// <summary>Shared steps for the ambiguous-generation completion tests (ADR-P3A-05, D-3A-11).</summary>
    internal static class Amb
    {
        public const string SuccessorPw = "successor password after completion 1405";
        public const string Junk = "AAAAA-AAAAA-AAAAA-AAAAA-AAAAA-AAAAA-AAAAA-AAAAA-AAAAA";

        private sealed class Interrupted : Exception { }

        /// <summary>
        /// In-process interruption right after P6 (staging renamed to its final name, marker not replaced): the exception
        /// escapes the admitted commit, so nothing rolls back; disposing the manager leaves exactly S3′ on disk.
        /// Returns the confirmed new recovery key (RK′).
        /// </summary>
        public static string InterruptAfterStagingRename(Harness h, TransferRecipient recipient = null)
        {
            if (!h.Sm.HasSession) Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
            var b = recipient == null
                ? h.Sm.BeginRotation(h.Sm.Token, Gen.Ticket(h))
                : h.Sm.BeginTransfer(h.Sm.Token, Gen.Ticket(h, SecurityIntent.Transfer), recipient);
            Assert.Equal(RotationResult.Success, b.Result);
            FaultPoints.Hook = p => { if (p == FaultPoints.RotationAfterStagingRename) throw new Interrupted(); };
            try { Assert.Throws<Interrupted>(() => h.Sm.ConfirmOperationRecoveryKey(Gen.Last(b.RecoveryKeyCode))); }
            finally { FaultPoints.Hook = null; }
            h.Sm.Dispose();
            SqliteConnection.ClearAllPools();
            h.Sm = h.NewManager();
            return b.RecoveryKeyCode;
        }

        /// <summary>Same interruption on a bare manager (an attacker's clone); the manager is disposed afterwards.</summary>
        public static string InterruptOn(SessionManager sm)
        {
            Assert.True(sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
            Assert.Equal(AuthResult.Success, sm.Reauthenticate(sm.Token, Harness.OwnerPassword, SecurityIntent.Rotation, out var t).Result);
            var b = sm.BeginRotation(sm.Token, t);
            Assert.Equal(RotationResult.Success, b.Result);
            FaultPoints.Hook = p => { if (p == FaultPoints.RotationAfterStagingRename) throw new Interrupted(); };
            try { Assert.Throws<Interrupted>(() => sm.ConfirmOperationRecoveryKey(Gen.Last(b.RecoveryKeyCode))); }
            finally { FaultPoints.Hook = null; }
            sm.Dispose();
            SqliteConnection.ClearAllPools();
            return b.RecoveryKeyCode;
        }

        /// <summary>Windows reinstall: the DPAPI machine key changes, so the device secret, guard key and witness become unreadable.</summary>
        public static void Reinstall(Harness h)
        {
            h.Sm.Dispose();
            SqliteConnection.ClearAllPools();
            h.Dpapi.MachineKey = CryptoRandom.Bytes(32);
            h.Sm = h.NewManager();
            // The first throttle read after a reinstall starts the one documented maximum wait (RECOVERY-POLICY §4).
            Assert.Equal(InterruptedGenerationResult.Throttled, h.Sm.ValidateInterruptedGeneration(Junk, Harness.Owner, Junk).Result);
            h.Clock.Advance(TimeSpan.FromSeconds(LoginThrottle.MaxDelaySeconds + 1));
        }

        /// <summary>Witness removed by tampering (no reinstall): the device secret still works.</summary>
        public static void LoseWitness(Harness h)
        {
            h.Sm.Dispose();
            SqliteConnection.ClearAllPools();
            File.Delete(GenerationWitness.PathFor(h.Paths));
            h.Sm = h.NewManager();
        }

        /// <summary>Clears any failure wait so that the next case is not throttled.</summary>
        public static void Cool(Harness h) => h.Clock.Advance(TimeSpan.FromMinutes(11));

        /// <summary>Every protected file under installation\ (SQLite -wal/-shm sidecars are transient and excluded).</summary>
        public static Dictionary<string, string> Protected(Harness h)
        {
            SqliteConnection.ClearAllPools();
            return Directory.EnumerateFiles(h.Paths.InstallationDir, "*", SearchOption.AllDirectories)
                .Where(f => !f.EndsWith("-wal", StringComparison.Ordinal) && !f.EndsWith("-shm", StringComparison.Ordinal))
                .ToDictionary(f => f.Substring(h.Paths.InstallationDir.Length), f => Bytes.ToHex(Bytes.Sha256(Harness.ReadShared(f))), StringComparer.OrdinalIgnoreCase);
        }

        public static void AssertUnchanged(Dictionary<string, string> before, Harness h)
        {
            var after = Protected(h);
            Assert.Equal(before.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase), after.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
            foreach (var kv in before) Assert.True(after[kv.Key] == kv.Value, "protected file changed: " + kv.Key);
        }

        public static string TargetDir(Harness h) => Path.Combine(Generations.GenerationsDir(h.Paths), Gen.GenerationDirs(h).Single());

        /// <summary>Opens a candidate generation with its recovery key (test-side tampering only; synthetic data).</summary>
        public static void WithTarget(Harness h, string dir, string code, Action<SqliteConnection> act)
        {
            h.Sm.Dispose();
            SqliteConnection.ClearAllPools();
            var rk = TypedCode.Decode(code, 32, TypedCode.RecoveryKeyPurpose);
            var env = Directory.GetFiles(Path.Combine(dir, "recovery"), "*.pnke").Select(File.ReadAllBytes);
            LocalMasterKey lmk = null;
            foreach (var e in env) { try { lmk = KeyEnvelopeV2.UnwrapWithRecoveryKey(e, rk, Gen.Marker(h).InstallId, out _); break; } catch (AuthenticationFailedException) { } }
            Assert.NotNull(lmk);
            using (lmk)
            using (var c = EncryptedDatabase.Open(Path.Combine(dir, "data", "parvnegar.db"), lmk.DatabaseKey()))
                act(c);
            SqliteConnection.ClearAllPools();
            h.Sm = h.NewManager();
        }

        /// <summary>Copy of the whole data root (an attacker's clone with the same install id and LMK) and a manager on it.</summary>
        public static SessionManager Clone(Harness h, TempDir into)
        {
            h.Sm.Dispose();
            SqliteConnection.ClearAllPools();
            foreach (var f in Directory.EnumerateFiles(h.Paths.Root, "*", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(f) == DataRootGuard.LockFileName) continue;
                var dst = Path.Combine(into.Path, f.Substring(h.Paths.Root.Length).TrimStart(Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(f, dst);
            }
            h.Sm = h.NewManager();
            return new SessionManager(new InstallationPaths(into.Path), h.Issuer.Trust, h.Signals, h.Dpapi, h.Clock,
                new SessionOptions { Edition = "legacy", Architecture = "x86", Kdf = Harness.Fast });
        }

        public static void CopyDir(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        }

        /// <summary>Validate and complete; asserts success and returns the replacement recovery key.</summary>
        public static string Complete(Harness h, string sourceCode, string successor, string targetCode, string kind)
        {
            var v = h.Sm.ValidateInterruptedGeneration(sourceCode, successor, targetCode);
            Assert.Equal(InterruptedGenerationResult.Success, v.Result);
            Assert.Equal(kind, v.Summary.OperationKind);
            Assert.Equal(v.Summary.SourceGenerationNumber + 1, v.Summary.TargetGenerationNumber);
            var done = h.Sm.CompleteInterruptedGeneration(SuccessorPw);
            Assert.Equal(InterruptedGenerationResult.Success, done.Result);
            Assert.Equal(AuthResult.Success, done.RecoveryResult);
            Assert.NotNull(done.RecoveryKeyCode);
            Assert.Equal(AppState.RecoveryKeyConfirmationRequired, h.Sm.State);
            return done.RecoveryKeyCode;
        }
    }

    public class AmbiguousGenerationTests
    {
        public AmbiguousGenerationTests() { TestEnvironment.AssertExpectedArchitecture(); }

        [Fact]
        public void Rotation_interrupted_after_P6_then_reinstalled_refuses_ordinary_recovery_then_completes_forward_with_both_keys()
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 12);
                var before = Gen.Students(h);
                var k0 = h.RecoveryCode;
                var k1 = Amb.InterruptAfterStagingRename(h);
                Amb.Reinstall(h);
                Assert.Equal(AppState.RecoveryRequired, h.Sm.State);
                var snapshot = Amb.Protected(h);

                // Ordinary recovery never chooses: neither the old key nor the confirmed new key resolves the state.
                Assert.Equal(AuthResult.GenerationAmbiguous, h.Sm.RecoverOwner(Harness.Owner, k0, "old key alone must not roll back 1405").Result);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, k1, "new key alone opens nothing selected 1405").Result);
                Amb.Cool(h);
                Assert.True(h.Sm.InterruptedGenerationCompletionAvailable);
                Amb.AssertUnchanged(snapshot, h);
                Assert.True(Gen.Marker(h).IsLegacy);

                var k2 = Amb.Complete(h, k0, Harness.Owner, k1, "rotation");
                Assert.Equal(2, Gen.Marker(h).GenerationNumber);
                Assert.True(h.Sm.ConfirmRecoveryKeySaved(Gen.Last(k2)));
                Assert.Equal(AppState.SecurityMaintenance, h.Sm.State); // S4a rolled forward; backup offer next
                Assert.Equal(MaintenanceStep.BackupOffer, h.Sm.GetMaintenanceStatus().Step);
                Assert.True(Directory.Exists(h.Paths.Installed.DataDir)); // the source is not deleted before the backup decision
                Assert.True(h.Sm.DeclineFreshBackup(h.Sm.Token));
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.False(Directory.Exists(h.Paths.Installed.DataDir)); // retired only now
                Assert.Equal(before, Gen.Students(h));
                Assert.True(h.Sm.VerifyAudit(h.Sm.Token).Intact);
                var w = GenerationWitness.Read(h.Paths, new GuardKey(h.Paths, h.Dpapi), Gen.Marker(h).InstallId);
                Assert.Equal(2, w.GenerationNumber);
                Assert.Equal(1, h.Sm.ListAccounts(h.Sm.Token).Count(a => a.Role == AccountRole.Owner && a.Status == AccountStatus.Active));
                h.Sm.Lock(LockReason.Logout);
                Amb.Cool(h);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, k0, "old key after completion 1405 ok").Result);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, k1, "replaced key after completion 1405").Result);
                Amb.Cool(h);
                Assert.True(h.Sm.Login(Harness.Owner, Amb.SuccessorPw).Ok);
                Gen.AssertNoPlaintext(h, k0, k1, k2, Amb.SuccessorPw, Harness.OwnerPassword, "دانش‌آموز آزمایشی 1");
            }
        }

        [Fact]
        public void Witness_removed_without_reinstall_signin_reports_ambiguity_and_completion_needs_no_rebinding()
        {
            using (var h = new Harness().Setup())
            {
                var d = h.AddDelegate("kept.delegate", Gen.DelegatePw, Permissions.StudentView);
                var k0 = h.RecoveryCode;
                var k1 = Amb.InterruptAfterStagingRename(h);
                Amb.LoseWitness(h);
                Assert.Equal(AppState.Locked, h.Sm.State);
                var snapshot = Amb.Protected(h);
                Assert.Equal(AuthResult.GenerationAmbiguous, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                Assert.Equal(AuthResult.MaintenanceInProgress, h.Sm.Login("kept.delegate", Gen.DelegatePw).Result);
                Assert.False(h.Sm.HasSession);
                Amb.AssertUnchanged(snapshot, h); // a failed-closed sign-in never writes into the frozen generation (§18.11)
                Assert.Equal(InterruptedGenerationResult.InvalidCredentials, h.Sm.ValidateInterruptedGeneration(k0, "kept.delegate", k1).Result);
                Amb.Cool(h);
                var k2 = Amb.Complete(h, k0, Harness.Owner, k1, "rotation");
                Assert.True(h.Sm.ConfirmRecoveryKeySaved(Gen.Last(k2)));
                Assert.True(h.Sm.DeclineFreshBackup(h.Sm.Token));
                var acc = h.Sm.ListAccounts(h.Sm.Token).Single(a => a.Id == d);
                Assert.False(acc.HasPassword); // re-enrolment as after any rotation
                Assert.Contains(Permissions.StudentView, acc.Permissions);
            }
        }

        [Fact]
        public void Interrupted_transfer_to_an_existing_delegate_completes_for_the_recipient_only_with_the_outgoing_key()
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 4);
                var before = Gen.Students(h);
                var rid = h.AddDelegate("next.owner", Gen.DelegatePw, Permissions.StudentView);
                var k0 = h.RecoveryCode;
                var k1 = Amb.InterruptAfterStagingRename(h, new TransferRecipient { ExistingAccountId = rid, CurrentPassword = Gen.DelegatePw, NewPassword = Gen.RecipientPw });
                Amb.Reinstall(h);
                // The outgoing Owner cannot be the successor, with either key.
                Assert.Equal(InterruptedGenerationResult.InvalidCredentials, h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k1).Result);
                Amb.Cool(h);
                var k2 = Amb.Complete(h, k0, "next.owner", k1, "transfer");
                Assert.True(h.Sm.ConfirmRecoveryKeySaved(Gen.Last(k2)));
                Assert.True(h.Sm.DeclineFreshBackup(h.Sm.Token));
                Assert.Equal(before, Gen.Students(h));
                var accounts = h.Sm.ListAccounts(h.Sm.Token);
                Assert.Single(accounts, a => a.Role == AccountRole.Owner && a.Status == AccountStatus.Active);
                Assert.Equal(AccountRole.Owner, accounts.Single(a => a.Id == rid).Role);
                var outgoing = accounts.Single(a => a.Username == Harness.Owner);
                Assert.Equal(AccountStatus.Disabled, outgoing.Status);
                Assert.False(outgoing.HasPassword);
                h.Sm.Lock(LockReason.Logout);
                Amb.Cool(h);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, k0, "outgoing owner key refused 1405").Result);
                Amb.Cool(h);
                Assert.True(h.Sm.Login("next.owner", Amb.SuccessorPw).Ok);
            }
        }

        [Fact]
        public void Interrupted_transfer_to_a_new_account_completes_for_the_new_owner()
        {
            using (var h = new Harness().Setup())
            {
                var k0 = h.RecoveryCode;
                var k1 = Amb.InterruptAfterStagingRename(h, new TransferRecipient { NewUsername = "new.owner", NewDisplayName = "مالک جدید", NewPassword = Gen.RecipientPw });
                Amb.Reinstall(h);
                var k2 = Amb.Complete(h, k0, "new.owner", k1, "transfer");
                Assert.True(h.Sm.ConfirmRecoveryKeySaved(Gen.Last(k2)));
                Assert.True(h.Sm.DeclineFreshBackup(h.Sm.Token));
                var accounts = h.Sm.ListAccounts(h.Sm.Token);
                Assert.Single(accounts, a => a.Role == AccountRole.Owner && a.Status == AccountStatus.Active);
                Assert.Equal("new.owner", accounts.Single(a => a.Role == AccountRole.Owner && a.Status == AccountStatus.Active).Username);
            }
        }

        [Fact]
        public void Second_rotation_interrupted_from_a_non_legacy_source_completes_and_retires_the_source_directory()
        {
            using (var h = new Harness().Setup())
            {
                var kA = Gen.Rotate(h);
                Gen.Finish(h);
                var source = Gen.GenerationDirs(h).Single();
                var kB = Amb.InterruptAfterStagingRename(h);
                Amb.Reinstall(h);
                Assert.Equal(2, Gen.GenerationDirs(h).Count());
                var k2 = Amb.Complete(h, kA, Harness.Owner, kB, "rotation");
                Assert.Equal(3, Gen.Marker(h).GenerationNumber);
                Assert.True(h.Sm.ConfirmRecoveryKeySaved(Gen.Last(k2)));
                Assert.True(h.Sm.DeclineFreshBackup(h.Sm.Token));
                Assert.DoesNotContain(source, Gen.GenerationDirs(h));
                Assert.True(h.Sm.VerifyAudit(h.Sm.Token).Intact);
            }
        }

        /// <summary>
        /// The equivalent ambiguity after a real commit: P7 and P8 happened, then the marker was reverted and the witness
        /// removed (tampering). Old credentials never regain authority; completion resolves forward only.
        /// </summary>
        [Theory]
        [InlineData("rotation")]
        [InlineData("transfer")]
        public void Committed_generation_with_reverted_marker_and_lost_witness_resolves_forward_and_never_restores_the_old_owner(string kind)
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 3);
                var before = Gen.Students(h);
                var k0 = h.RecoveryCode;
                Guid rid = Guid.Empty;
                if (kind == "transfer") rid = h.AddDelegate("next.owner", Gen.DelegatePw);
                var v1 = File.ReadAllBytes(h.Paths.MarkerFile);
                string k1;
                if (kind == "rotation") k1 = Gen.Rotate(h);
                else
                {
                    var b = h.Sm.BeginTransfer(h.Sm.Token, Gen.Ticket(h, SecurityIntent.Transfer), new TransferRecipient { ExistingAccountId = rid, CurrentPassword = Gen.DelegatePw, NewPassword = Gen.RecipientPw });
                    Assert.Equal(RotationResult.Success, h.Sm.ConfirmOperationRecoveryKey(Gen.Last(b.RecoveryKeyCode)).Result);
                    k1 = b.RecoveryKeyCode;
                }
                h.Sm.Dispose();
                File.WriteAllBytes(h.Paths.MarkerFile, v1);
                File.Delete(GenerationWitness.PathFor(h.Paths));
                h.Sm = h.NewManager();
                Assert.Equal(AuthResult.GenerationAmbiguous, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result); // no session for the old Owner
                Assert.False(h.Sm.HasSession);
                Assert.Equal(AuthResult.GenerationAmbiguous, h.Sm.RecoverOwner(Harness.Owner, k0, "old key never restores authority 1405").Result);
                Assert.False(h.Sm.HasSession);
                var successor = kind == "rotation" ? Harness.Owner : "next.owner";
                var k2 = Amb.Complete(h, k0, successor, k1, kind);
                Assert.True(h.Sm.ConfirmRecoveryKeySaved(Gen.Last(k2)));
                Assert.Equal(MaintenanceStep.BackupOffer, h.Sm.GetMaintenanceStatus().Step);
                Assert.True(h.Sm.DeclineFreshBackup(h.Sm.Token));
                Assert.Equal(before, Gen.Students(h));
                Assert.False(Directory.Exists(h.Paths.Installed.DataDir));
            }
        }

        [Fact]
        public void Stable_and_proven_pre_commit_states_are_unchanged()
        {
            using (var h = new Harness().Setup())
            {
                // Proven pre-commit (witness intact): automatic rollback, as before.
                var k0 = h.RecoveryCode;
                Amb.InterruptAfterStagingRename(h);
                Assert.False(h.Sm.InterruptedGenerationCompletionAvailable);
                Assert.Equal(InterruptedGenerationResult.NotAvailable, h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k0).Result);
                Assert.Equal(AuthResult.InterruptedOperationRolledBack, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                Assert.Empty(Gen.GenerationDirs(h));
                // Stable installation after a reinstall: no completion offered; ordinary recovery works.
                h.Sm.Lock(LockReason.Logout);
                Amb.Reinstall(h);
                Assert.False(h.Sm.InterruptedGenerationCompletionAvailable);
                Assert.True(h.Sm.RecoverOwner(Harness.Owner, k0, "stable recovery after reinstall 1405").Ok);
            }
        }

        [Fact]
        public void Wrong_missing_or_swapped_keys_are_refused_without_changing_anything()
        {
            using (var h = new Harness().Setup())
            {
                var k0 = h.RecoveryCode;
                var k1 = Amb.InterruptAfterStagingRename(h);
                Amb.Reinstall(h);
                var snapshot = Amb.Protected(h);
                var other = TypedCode.Encode(CryptoRandom.Bytes(32), TypedCode.RecoveryKeyPurpose);
                foreach (var (s, u, t) in new[]
                {
                    (k0, Harness.Owner, k0), (k1, Harness.Owner, k1), (k1, Harness.Owner, k0), (other, Harness.Owner, k1), (k0, Harness.Owner, other), (k0, "someone.else", k1),
                })
                {
                    Assert.Equal(InterruptedGenerationResult.InvalidCredentials, h.Sm.ValidateInterruptedGeneration(s, u, t).Result);
                    Amb.Cool(h);
                }
                Assert.Equal(InterruptedGenerationResult.InvalidCode, h.Sm.ValidateInterruptedGeneration("not a key", Harness.Owner, k1).Result);
                Assert.Equal(InterruptedGenerationResult.WrongState, h.Sm.CompleteInterruptedGeneration(Amb.SuccessorPw).Result); // nothing validated
                // Repeated failures are throttled like recovery.
                for (int i = 0; i < LoginThrottle.FreeAttempts; i++) h.Sm.ValidateInterruptedGeneration(other, Harness.Owner, other);
                Assert.Equal(InterruptedGenerationResult.Throttled, h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k1).Result);
                Amb.AssertUnchanged(snapshot, h);
                Amb.Cool(h);
                Amb.Complete(h, k0, Harness.Owner, k1, "rotation");
            }
        }

        [Fact]
        public void Unconfirmed_staging_multiple_candidates_staging_leftovers_and_reparse_points_are_not_completable()
        {
            using (var h = new Harness().Setup())
            {
                var k0 = h.RecoveryCode;
                // A staging-only interruption (key shown, never confirmed) is not a final-name candidate.
                var r = Child.Run(h, "lmk-rotate", FaultPoints.RotationAfterPendingRecovery, new Dictionary<string, string> { ["password"] = Harness.OwnerPassword });
                Assert.True(r.Killed(FaultPoints.RotationAfterPendingRecovery), r.Log);
                Amb.LoseWitness(h);
                Assert.False(h.Sm.InterruptedGenerationCompletionAvailable);
                Assert.Equal(InterruptedGenerationResult.NotAvailable, h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k0).Result);
                Assert.Equal(AuthResult.InterruptedOperationRolledBack, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result); // staging is rolled back as before
                h.Sm.Lock(LockReason.Logout);

                var k1 = Amb.InterruptAfterStagingRename(h);
                Amb.LoseWitness(h);
                var target = Amb.TargetDir(h);
                var snapshot = Amb.Protected(h);
                foreach (var extra in new[] { Generations.NewId(), Generations.NewId() + Generations.StagingSuffix, "unexpected" })
                {
                    var p = Path.Combine(Generations.GenerationsDir(h.Paths), extra);
                    Directory.CreateDirectory(p);
                    Assert.False(h.Sm.InterruptedGenerationCompletionAvailable);
                    Assert.Equal(InterruptedGenerationResult.NotAvailable, h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k1).Result);
                    Assert.Equal(AuthResult.GenerationInvalid, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                    Directory.Delete(p);
                }
                // A junction (reparse point) in place of the candidate is never followed.
                h.Sm.Dispose();
                var moved = target + "-real";
                Directory.Move(target, moved);
                var mk = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + target + "\" \"" + moved + "\"") { UseShellExecute = false, CreateNoWindow = true });
                mk.WaitForExit();
                h.Sm = h.NewManager();
                Assert.True(new DirectoryInfo(target).Attributes.HasFlag(FileAttributes.ReparsePoint));
                Assert.False(h.Sm.InterruptedGenerationCompletionAvailable);
                Assert.Equal(InterruptedGenerationResult.NotAvailable, h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k1).Result);
                Directory.Delete(target); // removes the junction only
                Assert.True(Directory.Exists(moved));
                Directory.Move(moved, target);
                Amb.AssertUnchanged(snapshot, h);
                Amb.Complete(h, k0, Harness.Owner, k1, "rotation");
            }
        }

        /// <summary>
        /// A self-authenticating fake candidate: built from a clone of the installation (same install id) with a recovery
        /// key the attacker knows. Its own rows claim lineage, but the genuine source has no matching operation, so it can
        /// neither take over nor authorize deleting the genuine generation.
        /// </summary>
        [Fact]
        public void Fake_candidate_on_a_stable_installation_cannot_take_over_or_delete_genuine_data()
        {
            using (var h = new Harness().Setup())
            using (var cloneDir = new TempDir("clone"))
            {
                Gen.Seed(h, 5);
                var before = Gen.Students(h);
                var k0 = h.RecoveryCode;
                var kFake = Amb.InterruptOn(Amb.Clone(h, cloneDir));
                var fakeDir = Directory.GetDirectories(Generations.GenerationsDir(new InstallationPaths(cloneDir.Path))).Single();
                h.Sm.Dispose();
                Amb.CopyDir(fakeDir, Path.Combine(Generations.GenerationsDir(h.Paths), Path.GetFileName(fakeDir)));
                File.Delete(GenerationWitness.PathFor(h.Paths));
                h.Sm = h.NewManager();
                var snapshot = Amb.Protected(h);
                Assert.True(h.Sm.InterruptedGenerationCompletionAvailable); // the hint is attacker-influenced and is not authority
                Assert.Equal(InterruptedGenerationResult.Refused, h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, kFake).Result);
                Amb.Cool(h);
                Assert.Equal(InterruptedGenerationResult.InvalidCredentials, h.Sm.ValidateInterruptedGeneration(kFake, Harness.Owner, kFake).Result);
                Amb.AssertUnchanged(snapshot, h);
                Assert.True(Gen.Marker(h).IsLegacy);
                Amb.Cool(h);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok); // genuine generation untouched and usable
                Assert.Equal(before, Gen.Students(h));
                Assert.Single(Gen.GenerationDirs(h)); // the unknown directory is kept and never selected or deleted
            }
        }

        [Fact]
        public void Swapped_or_tampered_candidates_are_refused_and_the_genuine_candidate_still_completes()
        {
            using (var h = new Harness().Setup())
            using (var cloneDir = new TempDir("clone2"))
            using (var keep = new TempDir("keep"))
            {
                Gen.Seed(h, 5);
                var k0 = h.RecoveryCode;
                // Attacker's fake generation, prepared from an earlier clone.
                var kFake = Amb.InterruptOn(Amb.Clone(h, cloneDir));
                var fakeDir = Directory.GetDirectories(Generations.GenerationsDir(new InstallationPaths(cloneDir.Path))).Single();

                var k1 = Amb.InterruptAfterStagingRename(h);
                Amb.Reinstall(h);
                var target = Amb.TargetDir(h);
                h.Sm.Dispose();
                SqliteConnection.ClearAllPools();
                Amb.CopyDir(target, keep.File("genuine"));

                // 1. Transplant: the fake's content under the genuine candidate's name.
                Directory.Delete(target, true);
                Amb.CopyDir(fakeDir, target);
                h.Sm = h.NewManager();
                Assert.Equal(InterruptedGenerationResult.Refused, h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, kFake).Result);
                Amb.Cool(h);
                Assert.Equal(InterruptedGenerationResult.InvalidCredentials, h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k1).Result);
                Amb.Cool(h);
                h.Sm.Dispose();
                SqliteConnection.ClearAllPools();
                Directory.Delete(target, true);
                Amb.CopyDir(keep.File("genuine"), target);
                h.Sm = h.NewManager();

                // 2. Tampering inside the genuine candidate by a holder of RK′: records, history, identity, floor.
                foreach (var tamper in new Action<SqliteConnection>[]
                {
                    c => AccountStore.Exec(c, null, "INSERT INTO student(id, full_name, full_name_key, father_name, national_id, is_target_group, is_archived, created_utc, updated_utc) VALUES ($i,'x','x',NULL,NULL,0,0,'2026-12-10T08:00:00.000Z','2026-12-10T08:00:00.000Z');", ("$i", Guid.NewGuid().ToString("D"))),
                    c => AccountStore.Exec(c, null, "UPDATE audit_event SET detail='forged' WHERE seq=(SELECT MAX(seq) FROM audit_event);"),
                    c => AccountStore.Exec(c, null, "UPDATE rotation_operation SET initiator_id=$x;", ("$x", Guid.NewGuid().ToString("D"))),
                    c => AccountStore.Exec(c, null, "UPDATE rotation_operation SET state='prepared';"),
                    c => AccountStore.Exec(c, null, "UPDATE installation_info SET license_max_revision=0;"),
                })
                {
                    h.Sm.Dispose();
                    SqliteConnection.ClearAllPools();
                    Directory.Delete(target, true);
                    Amb.CopyDir(keep.File("genuine"), target);
                    h.Sm = h.NewManager();
                    Amb.WithTarget(h, target, k1, tamper);
                    var snapshot = Amb.Protected(h);
                    Assert.Equal(InterruptedGenerationResult.Refused, h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k1).Result);
                    Amb.AssertUnchanged(snapshot, h);
                    Assert.True(Gen.Marker(h).IsLegacy);
                    Amb.Cool(h);
                }

                // 3. Corrupt database page: refused, nothing changed.
                h.Sm.Dispose();
                SqliteConnection.ClearAllPools();
                Directory.Delete(target, true);
                Amb.CopyDir(keep.File("genuine"), target);
                var db = Path.Combine(target, "data", "parvnegar.db");
                var bytes = File.ReadAllBytes(db);
                for (int i = 4096 + 100; i < 4096 + 164; i++) bytes[i] ^= 0x5A;
                File.WriteAllBytes(db, bytes);
                h.Sm = h.NewManager();
                Assert.Equal(InterruptedGenerationResult.Refused, h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k1).Result);
                Amb.Cool(h);

                // Genuine candidate restored: completion works.
                h.Sm.Dispose();
                SqliteConnection.ClearAllPools();
                Directory.Delete(target, true);
                Amb.CopyDir(keep.File("genuine"), target);
                h.Sm = h.NewManager();
                Amb.Complete(h, k0, Harness.Owner, k1, "rotation");
            }
        }

        [Fact]
        public void Missing_or_foreign_license_is_refused_and_a_valid_pending_reissue_is_accepted()
        {
            using (var h = new Harness().Setup())
            {
                var k0 = h.RecoveryCode;
                var claims = LicenseClaims.FromPayload(SignedEnvelope.Parse(h.LicenseFile).Payload);
                h.Sm.GenerateActivationRequest(out var req);
                var foreign = h.Issuer.License(req, Guid.NewGuid(), 1);
                var reissue = h.Issuer.License(req, Guid.ParseExact(claims.LicenseId, "D"), 2);
                var k1 = Amb.InterruptAfterStagingRename(h);
                Amb.Reinstall(h);
                h.Sm.Dispose();
                File.Delete(h.Paths.LicenseFile);
                h.Sm = h.NewManager();
                Assert.Equal(InterruptedGenerationResult.LicenseInvalid, h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k1).Result);
                h.Sm.Dispose();
                File.WriteAllBytes(h.Paths.LicenseFile, foreign);
                h.Sm = h.NewManager();
                Assert.Equal(InterruptedGenerationResult.LicenseInvalid, h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k1).Result);
                Amb.Cool(h);
                Assert.True(Gen.Marker(h).IsLegacy);
                // A valid reissue waiting as the pending candidate is the legitimate repair path.
                h.Sm.Dispose();
                File.Delete(h.Paths.LicenseFile);
                File.WriteAllBytes(h.Paths.LicenseFile + ".pending", reissue);
                h.Sm = h.NewManager();
                var k2 = Amb.Complete(h, k0, Harness.Owner, k1, "rotation");
                Assert.True(h.Sm.ConfirmRecoveryKeySaved(Gen.Last(k2)));
                Assert.Equal(reissue, File.ReadAllBytes(h.Paths.LicenseFile)); // promoted through the floor at the successor's sign-in
                Assert.Equal(AppState.SecurityMaintenance, h.Sm.State);
            }
        }

        [Fact]
        public void Lock_expiry_cancel_and_a_session_invalidate_a_validated_completion_without_writes()
        {
            using (var h = new Harness().Setup())
            {
                var k0 = h.RecoveryCode;
                var k1 = Amb.InterruptAfterStagingRename(h);
                Amb.Reinstall(h);
                var snapshot = Amb.Protected(h);

                Assert.True(h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k1).Ok);
                h.Sm.Lock(LockReason.WindowsLock);
                Assert.Equal(InterruptedGenerationResult.WrongState, h.Sm.CompleteInterruptedGeneration(Amb.SuccessorPw).Result);

                Assert.True(h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k1).Ok);
                h.Clock.Advance(h.Sm.InactivityTimeout + TimeSpan.FromSeconds(1));
                Assert.Equal(InterruptedGenerationResult.Expired, h.Sm.CompleteInterruptedGeneration(Amb.SuccessorPw).Result);

                Assert.True(h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k1).Ok);
                h.Sm.CancelInterruptedGeneration();
                Assert.Equal(InterruptedGenerationResult.WrongState, h.Sm.CompleteInterruptedGeneration(Amb.SuccessorPw).Result);

                Assert.True(h.Sm.ValidateInterruptedGeneration(k0, Harness.Owner, k1).Ok);
                Assert.Equal(InterruptedGenerationResult.PasswordPolicy, h.Sm.CompleteInterruptedGeneration("short").Result);
                // The structure changes between validation and confirmation: admission refuses.
                var extra = Path.Combine(Generations.GenerationsDir(h.Paths), Generations.NewId());
                Directory.CreateDirectory(extra);
                Assert.Equal(InterruptedGenerationResult.Refused, h.Sm.CompleteInterruptedGeneration(Amb.SuccessorPw).Result);
                Directory.Delete(extra);
                Amb.AssertUnchanged(snapshot, h);
                Assert.True(Gen.Marker(h).IsLegacy);
            }
        }

        /// <summary>
        /// Real child-process kills at each durable step of the completion: admission (nothing written), marker, witness,
        /// and the successor's standard recovery (re-binding, password, replacement key). Every restart is resumable with
        /// the successor's key alone once the marker is published; the old key never works again.
        /// </summary>
        [Theory]
        [InlineData(FaultPoints.AmbiguousAfterAdmission)]
        [InlineData(FaultPoints.AmbiguousAfterMarker)]
        [InlineData(FaultPoints.AmbiguousAfterWitness)]
        [InlineData(FaultPoints.RebindAfterPendingDevice)]
        [InlineData(FaultPoints.RebindAfterCommit)]
        [InlineData(FaultPoints.RebindAfterDeviceReplaced)]
        [InlineData(FaultPoints.RecoveryAfterPasswordCommit)]
        [InlineData(FaultPoints.RecoveryKeyBeforePresentation)]
        public void Completion_killed_at_each_durable_step_is_restartable_and_never_strands_recovery(string point)
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 5);
                var before = Gen.Students(h);
                var k0 = h.RecoveryCode;
                var r = Child.Run(h, "lmk-rotate", FaultPoints.RotationAfterStagingRename, new Dictionary<string, string> { ["password"] = Harness.OwnerPassword });
                Assert.True(r.Killed(FaultPoints.RotationAfterStagingRename), r.Log);
                var k1 = r.ShownCode;
                Amb.Reinstall(h);
                var c = Child.Run(h, "ambiguous-complete", point, new Dictionary<string, string>
                {
                    ["source_code"] = k0, ["target_code"] = k1, ["successor"] = Harness.Owner, ["new_password"] = Amb.SuccessorPw,
                });
                Assert.True(c.Killed(point), c.Log);
                Gen.AssertNoPlaintext(h, k0, k1, Amb.SuccessorPw, Harness.OwnerPassword, "دانش‌آموز آزمایشی 1");
                bool committed = point != FaultPoints.AmbiguousAfterAdmission;
                Assert.Equal(!committed, Gen.Marker(h).IsLegacy);
                string k2;
                if (!committed)
                {
                    Assert.True(h.Sm.InterruptedGenerationCompletionAvailable);
                    k2 = Amb.Complete(h, k0, Harness.Owner, k1, "rotation");
                }
                else
                {
                    Assert.False(h.Sm.InterruptedGenerationCompletionAvailable); // the target is selected now: ordinary rules
                    Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, k0, "old key after the commit 1405 ok").Result);
                    Amb.Cool(h);
                    var rec = h.Sm.RecoverOwner(Harness.Owner, k1, "successor resumes after crash 1405");
                    Assert.True(rec.Ok, rec.Result.ToString());
                    k2 = rec.RecoveryKeyCode;
                }
                Assert.True(h.Sm.ConfirmRecoveryKeySaved(Gen.Last(k2)));
                Assert.Equal(AppState.SecurityMaintenance, h.Sm.State);
                Assert.True(h.Sm.DeclineFreshBackup(h.Sm.Token));
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.Equal(before, Gen.Students(h));
                Assert.True(h.Sm.VerifyAudit(h.Sm.Token).Intact);
                Assert.Single(h.Sm.ListAccounts(h.Sm.Token), a => a.Role == AccountRole.Owner && a.Status == AccountStatus.Active);
            }
        }

        [Fact]
        public void Retirement_after_completion_killed_midway_finishes_at_the_next_sign_in()
        {
            using (var h = new Harness().Setup())
            {
                var k0 = h.RecoveryCode;
                var k1 = Amb.InterruptAfterStagingRename(h);
                Amb.Reinstall(h);
                var k2 = Amb.Complete(h, k0, Harness.Owner, k1, "rotation");
                Assert.True(h.Sm.ConfirmRecoveryKeySaved(Gen.Last(k2)));
                var r = Child.Run(h, "maintenance-decline", FaultPoints.RetireDuring, new Dictionary<string, string> { ["password"] = Amb.SuccessorPw });
                Assert.True(r.Killed(FaultPoints.RetireDuring), r.Log);
                Assert.True(h.Sm.Login(Harness.Owner, Amb.SuccessorPw).Ok);
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.False(Directory.Exists(h.Paths.Installed.DataDir));
            }
        }

        [Fact]
        public void A_signed_in_session_cannot_use_the_coordinator()
        {
            using (var h = new Harness().Setup())
            {
                Assert.True(h.Sm.HasSession);
                Assert.Equal(InterruptedGenerationResult.WrongState, h.Sm.ValidateInterruptedGeneration(h.RecoveryCode, Harness.Owner, h.RecoveryCode).Result);
                Assert.False(h.Sm.InterruptedGenerationCompletionAvailable);
            }
        }
    }
}
