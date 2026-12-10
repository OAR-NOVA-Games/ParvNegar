using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ParvNegar.Application.Security;
using ParvNegar.Licensing;
using ParvNegar.Security;
using ParvNegar.Storage;
using ParvNegar.Tests.Shared;
using Xunit;

namespace ParvNegar.Application.Tests
{
    /// <summary>Shared steps for Phase 3A key-generation tests (PHASE-03A-DESIGN §18).</summary>
    internal static class Gen
    {
        public const string DelegatePw = "delegate initial password 2026 ok";
        public const string DelegateReset = "delegate reset password after rotation 2026";
        public const string RecipientPw = "recipient owner password 1405 synthetic";

        public static void Seed(Harness h, int students)
        {
            h.Sm.Run(h.Sm.Token, Permissions.StudentCreate, (c, tx, a) =>
            {
                for (int i = 0; i < students; i++)
                    AccountStore.Exec(c, tx, "INSERT INTO student(id, full_name, full_name_key, father_name, national_id, is_target_group, is_archived, created_utc, updated_utc) VALUES ($i,$n,$k,NULL,NULL,0,0,$t,$t);",
                        ("$i", Guid.NewGuid().ToString("D")), ("$n", "دانش‌آموز آزمایشی " + i), ("$k", "synthetic-" + i), ("$t", "2026-12-04T08:00:00.000Z"));
                return 0;
            });
        }

        /// <summary>Every student row in id order: logical record equality across generations.</summary>
        public static string Students(Harness h) => h.Sm.Run(h.Sm.Token, Permissions.StudentView, (c, tx, a) =>
        {
            var sb = new StringBuilder();
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT id, full_name, full_name_key, is_target_group, created_utc FROM student ORDER BY id;";
                using (var r = cmd.ExecuteReader()) while (r.Read()) sb.Append(r.GetString(0)).Append('|').Append(r.GetString(1)).Append('|').Append(r.GetString(2)).Append('|').Append(r.GetInt64(3)).Append('|').Append(r.GetString(4)).Append('\n');
            }
            return sb.ToString();
        });

        public static SecurityTicket Ticket(Harness h, SecurityIntent intent = SecurityIntent.Rotation, string pw = Harness.OwnerPassword)
        {
            var r = h.Sm.Reauthenticate(h.Sm.Token, pw, intent, out var t);
            Assert.Equal(AuthResult.Success, r.Result);
            return t;
        }

        /// <summary>Rotation through the commit; returns the new recovery code. The session ends at the commit.</summary>
        public static string Rotate(Harness h)
        {
            var b = h.Sm.BeginRotation(h.Sm.Token, Ticket(h));
            Assert.Equal(RotationResult.Success, b.Result);
            Assert.Equal(AppState.SecurityMaintenance, h.Sm.State);
            var c = h.Sm.ConfirmOperationRecoveryKey(Last(b.RecoveryKeyCode));
            Assert.Equal(RotationResult.Success, c.Result);
            Assert.False(h.Sm.HasSession);
            return b.RecoveryKeyCode;
        }

        /// <summary>Fresh sign-in into the post-commit maintenance state, decline the backup, retire, back to normal.</summary>
        public static void Finish(Harness h, string owner = Harness.Owner, string pw = Harness.OwnerPassword)
        {
            Assert.True(h.Sm.Login(owner, pw).Ok);
            Assert.Equal(AppState.SecurityMaintenance, h.Sm.State);
            Assert.Equal(MaintenanceStep.BackupOffer, h.Sm.GetMaintenanceStatus().Step);
            Assert.True(h.Sm.DeclineFreshBackup(h.Sm.Token));
            Assert.Equal(AppState.Authenticated, h.Sm.State);
        }

        public static string Last(string code) => code.Split('-').Last();

        public static InstallationMarker Marker(Harness h) => InstallationMarker.Read(h.Paths.MarkerFile);

        public static IEnumerable<string> GenerationDirs(Harness h)
            => Directory.Exists(Generations.GenerationsDir(h.Paths)) ? Directory.GetDirectories(Generations.GenerationsDir(h.Paths)).Select(Path.GetFileName) : Enumerable.Empty<string>();

        public static bool Contains(byte[] hay, byte[] n)
        {
            for (int i = 0; i <= hay.Length - n.Length; i++) { int j = 0; while (j < n.Length && hay[i + j] == n[j]) j++; if (j == n.Length) return true; }
            return false;
        }

        public static void AssertNoPlaintext(Harness h, params string[] secrets)
        {
            foreach (var (path, bytes) in h.AllFiles())
                foreach (var s in secrets.Where(x => x != null))
                {
                    Assert.False(Contains(bytes, Encoding.UTF8.GetBytes(s)), "plaintext secret in " + path);
                    Assert.False(Contains(bytes, Encoding.Unicode.GetBytes(s)), "plaintext secret (UTF-16) in " + path);
                    var raw = TypedCode.Decode(s, 32, TypedCode.RecoveryKeyPurpose);
                    if (raw != null) Assert.False(Contains(bytes, raw), "raw recovery key in " + path);
                }
        }
    }

    public class RotationTests
    {
        public RotationTests() { TestEnvironment.AssertExpectedArchitecture(); }

        [Fact]
        public void Rotation_commits_a_new_generation_old_credentials_fail_new_recovery_works_and_records_are_equal()
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 40);
                var before = Gen.Students(h);
                var oldRecovery = h.RecoveryCode;
                var oldDb = Harness.ReadShared(h.Paths.Installed.Database);
                var code = Gen.Rotate(h);

                var m = Gen.Marker(h);
                Assert.False(m.IsLegacy);
                Assert.Equal(2, m.GenerationNumber);
                Assert.Equal(AppState.Locked, h.Sm.State);
                Gen.Finish(h);
                Assert.Equal(before, Gen.Students(h));
                // The legacy generation was retired; its files are gone.
                Assert.False(Directory.Exists(h.Paths.Installed.DataDir));
                Assert.False(Directory.Exists(h.Paths.Installed.AccountsDir));
                h.Sm.Lock(LockReason.Logout);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, oldRecovery, "never valid again password 1405").Result);
                var rec = h.Sm.RecoverOwner(Harness.Owner, code, "recovered after rotation password 1405");
                Assert.True(rec.Ok, rec.Result.ToString());
                Assert.True(h.Sm.ConfirmRecoveryKeySaved(Gen.Last(rec.RecoveryKeyCode)));
                Assert.Equal(before, Gen.Students(h));
                Gen.AssertNoPlaintext(h, Harness.OwnerPassword, code, oldRecovery, "دانش‌آموز آزمایشی 1");
                // The old database bytes no longer exist anywhere under the root.
                Assert.DoesNotContain(h.AllFiles(), f => f.bytes.Length == oldDb.Length && f.bytes.SequenceEqual(oldDb));
            }
        }

        [Fact]
        public void Old_generation_files_copied_before_the_rotation_cannot_open_the_new_database()
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 5);
                var oldEnvelope = Directory.GetFiles(h.Paths.Installed.AccountsDir).Single();
                var envBytes = File.ReadAllBytes(oldEnvelope);
                Gen.Rotate(h);
                Gen.Finish(h);
                var g = Gen.Marker(h);
                var layout = Generations.Final(h.Paths, g.GenerationId, g.GenerationNumber);
                var device = DeviceSecret.LoadFile(h.Paths.Installed.DeviceSecretFile, g.InstallId, h.Dpapi);
                using (var oldLmk = KeyEnvelopeV2.UnwrapWithPasswordAndDevice(envBytes, PasswordPolicy.LoginBytes(Harness.OwnerPassword), device, g.InstallId, out _))
                {
                    h.Sm.Lock(LockReason.Logout);
                    h.Sm.Dispose();
                    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                    Assert.Throws<DatabaseKeyException>(() => EncryptedDatabase.Open(layout.Database, oldLmk.DatabaseKey()));
                    h.Sm = h.NewManager();
                }
                // The copied old envelope placed into the new generation is not accepted (different LMK, unknown id).
                File.WriteAllBytes(Path.Combine(layout.AccountsDir, Path.GetFileName(oldEnvelope)), envBytes);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok); // the current envelope still works
                h.Sm.Lock(LockReason.Logout);
                Assert.False(File.Exists(Path.Combine(layout.AccountsDir, Path.GetFileName(oldEnvelope)))); // orphan removed at sign-in
            }
        }

        [Fact]
        public void Three_consecutive_rotations_keep_records_and_verify_the_sealed_audit_history()
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 10);
                var before = Gen.Students(h);
                for (int i = 0; i < 3; i++) { Gen.Rotate(h); Gen.Finish(h); }
                Assert.Equal(4, Gen.Marker(h).GenerationNumber);
                Assert.Equal(before, Gen.Students(h));
                var v = h.Sm.VerifyAudit(h.Sm.Token);
                Assert.True(v.Intact, v.Problem);
                Assert.Equal(3, v.Segments);
                Assert.True(v.HistoricalEvents > 10);
                Assert.Single(Gen.GenerationDirs(h)); // only the active generation remains
            }
        }

        [Fact]
        public void Delegates_are_refused_during_maintenance_and_re_enrolled_with_permissions_kept()
        {
            using (var h = new Harness().Setup())
            {
                var d = h.AddDelegate("delegate.one", Gen.DelegatePw, Permissions.StudentView);
                var disabled = h.AddDelegate("delegate.off", Gen.DelegatePw);
                h.Sm.SetAccountStatus(h.Sm.Token, disabled, AccountStatus.Disabled);
                Gen.Rotate(h);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.Login("delegate.one", Gen.DelegatePw).Result); // no envelope in the new generation
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(AppState.SecurityMaintenance, h.Sm.State);
                Assert.Throws<UnauthorizedOperationException>(() => h.Sm.Run(h.Sm.Token, Permissions.StudentView, (c, t, a) => 0));
                Assert.True(h.Sm.DeclineFreshBackup(h.Sm.Token));
                var accounts = h.Sm.ListAccounts(h.Sm.Token);
                var one = accounts.Single(a => a.Id == d);
                Assert.False(one.HasPassword);
                Assert.Contains(Permissions.StudentView, one.Permissions);
                Assert.False(accounts.Single(a => a.Id == disabled).HasPassword);
                Assert.True(h.Sm.ResetDelegatePassword(h.Sm.Token, d, Gen.DelegateReset).Ok);
                h.Sm.Lock(LockReason.Logout);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.Login("delegate.one", Gen.DelegatePw).Result);
                Assert.True(h.Sm.Login("delegate.one", Gen.DelegateReset).Ok);
                Assert.Equal(AppState.PasswordChangeRequired, h.Sm.State);
                h.Sm.Lock(LockReason.Logout);
                Assert.NotEqual(AuthResult.Success, h.Sm.Login("delegate.off", Gen.DelegatePw).Result);
            }
        }

        [Fact]
        public void Delegate_sign_in_is_refused_while_the_post_commit_steps_are_outstanding()
        {
            using (var h = new Harness().Setup())
            {
                var d = h.AddDelegate("delegate.two", Gen.DelegatePw);
                Gen.Rotate(h);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Throws<UnauthorizedOperationException>(() => h.Sm.ResetDelegatePassword(h.Sm.Token, d, Gen.DelegateReset)); // account work refused in maintenance
            }
        }

        [Fact]
        public void Delegate_sign_in_is_refused_while_the_source_generation_is_frozen()
        {
            using (var h = new Harness().Setup())
            {
                h.AddDelegate("delegate.frozen", Gen.DelegatePw, Permissions.StudentView);
                Assert.True(h.Sm.BeginRotation(h.Sm.Token, Gen.Ticket(h)).Ok);
                h.Sm.Lock(LockReason.Inactivity); // the source row stays until the Owner signs in
                Assert.Equal(AuthResult.MaintenanceInProgress, h.Sm.Login("delegate.frozen", Gen.DelegatePw).Result);
                Assert.Equal(AuthResult.InterruptedOperationRolledBack, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                h.Sm.Lock(LockReason.Logout);
                Assert.True(h.Sm.Login("delegate.frozen", Gen.DelegatePw).Ok);
            }
        }

        [Fact]
        public void Tickets_are_single_use_owner_only_bound_and_expire_after_two_minutes()
        {
            using (var h = new Harness().Setup())
            {
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.Reauthenticate(h.Sm.Token, "wrong password for owner 1405", SecurityIntent.Rotation, out _).Result);
                var t = Gen.Ticket(h);
                h.Clock.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1));
                Assert.Equal(RotationResult.InvalidTicket, h.Sm.BeginRotation(h.Sm.Token, t).Result);
                var t2 = Gen.Ticket(h, SecurityIntent.Transfer);
                Assert.Equal(RotationResult.InvalidTicket, h.Sm.BeginRotation(h.Sm.Token, t2).Result); // wrong intent
                Assert.Equal(RotationResult.InvalidTicket, h.Sm.BeginRotation(h.Sm.Token, t2).Result); // single use
                h.AddDelegate("delegate.three", Gen.DelegatePw, Permissions.StudentView);
                h.Sm.Lock(LockReason.Logout);
                Assert.True(h.Sm.Login("delegate.three", Gen.DelegatePw).Ok);
                Assert.True(h.Sm.ChangePassword(Gen.DelegatePw, Gen.DelegateReset).Ok);
                Assert.Equal(AuthResult.WrongState, h.Sm.Reauthenticate(h.Sm.Token, Gen.DelegateReset, SecurityIntent.Rotation, out _).Result);
            }
        }

        [Fact]
        public void Rotation_stops_when_the_current_audit_chain_does_not_verify()
        {
            using (var h = new Harness().Setup())
            {
                h.Sm.Run(h.Sm.Token, Permissions.StudentView, (c, tx, a) => AccountStore.Exec(c, tx, "UPDATE audit_event SET outcome='forged' WHERE seq = 1;"));
                Assert.Equal(RotationResult.AuditBroken, h.Sm.BeginRotation(h.Sm.Token, Gen.Ticket(h)).Result);
                Assert.True(Gen.Marker(h).IsLegacy);
                Assert.Empty(Gen.GenerationDirs(h));
                Assert.Equal(AppState.Authenticated, h.Sm.State);
            }
        }

        [Fact]
        public void Windows_reinstall_on_a_rotated_generation_recovers_with_the_current_key_and_rewrites_the_witness()
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 5);
                var before = Gen.Students(h);
                var code = Gen.Rotate(h);
                Gen.Finish(h);
                h.Sm.Lock(LockReason.Logout);
                h.Dpapi.MachineKey = CryptoRandom.Bytes(32); // Windows reinstalled: device secret and guard key unreadable
                h.Restart();
                Assert.Equal(AppState.RecoveryRequired, h.Sm.State);
                Assert.Equal(AuthResult.Throttled, h.Sm.RecoverOwner(Harness.Owner, h.RecoveryCode, "first attempt after reinstall 1405 ok").Result); // one maximum wait (RECOVERY-POLICY §4)
                h.Clock.Advance(TimeSpan.FromSeconds(LoginThrottle.MaxDelaySeconds + 1));
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, h.RecoveryCode, "old generation key after reinstall 1405").Result);
                h.Clock.Advance(TimeSpan.FromMinutes(11));
                var rec = h.Sm.RecoverOwner(Harness.Owner, code, "recovered after reinstall password 1405");
                Assert.True(rec.Ok, rec.Result.ToString());
                Assert.True(h.Sm.ConfirmRecoveryKeySaved(Gen.Last(rec.RecoveryKeyCode)));
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.Equal(before, Gen.Students(h));
                var w = GenerationWitness.Read(h.Paths, new GuardKey(h.Paths, h.Dpapi), Gen.Marker(h).InstallId);
                Assert.Equal(2, w.GenerationNumber);
            }
        }

        [Fact]
        public void Windows_reinstall_during_post_commit_maintenance_recovers_into_maintenance()
        {
            using (var h = new Harness().Setup())
            {
                var code = Gen.Rotate(h); // committed; backup offer and retirement outstanding
                h.Dpapi.MachineKey = CryptoRandom.Bytes(32);
                h.Restart();
                Assert.Equal(AppState.RecoveryRequired, h.Sm.State);
                Assert.Equal(AuthResult.Throttled, h.Sm.RecoverOwner(Harness.Owner, h.RecoveryCode, "first attempt after reinstall 1405 ok").Result); // one maximum wait (RECOVERY-POLICY §4)
                h.Clock.Advance(TimeSpan.FromSeconds(LoginThrottle.MaxDelaySeconds + 1));
                var rec = h.Sm.RecoverOwner(Harness.Owner, code, "recovered during maintenance 1405 ok");
                Assert.True(rec.Ok, rec.Result.ToString());
                Assert.True(h.Sm.ConfirmRecoveryKeySaved(Gen.Last(rec.RecoveryKeyCode)));
                Assert.Equal(AppState.SecurityMaintenance, h.Sm.State);
                Assert.True(h.Sm.DeclineFreshBackup(h.Sm.Token));
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.False(Directory.Exists(h.Paths.Installed.DataDir));
            }
        }

        [Fact]
        public void Rotation_requires_a_confirmed_recovery_key()
        {
            using (var h = new Harness().Setup(confirmRecovery: false))
            {
                Assert.Equal(AuthResult.WrongState, h.Sm.Reauthenticate(h.Sm.Token, Harness.OwnerPassword, SecurityIntent.Rotation, out _).Result);
            }
        }

        [Fact]
        public void Cancel_before_commit_keeps_the_source_generation_and_a_later_rotation_works()
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 3);
                var b = h.Sm.BeginRotation(h.Sm.Token, Gen.Ticket(h));
                Assert.True(b.Ok);
                Assert.Single(Gen.GenerationDirs(h));
                Assert.Equal(RotationResult.Cancelled, h.Sm.CancelOperation().Result);
                Assert.Empty(Gen.GenerationDirs(h));
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.Equal(RotationResult.WrongState, h.Sm.ConfirmOperationRecoveryKey(Gen.Last(b.RecoveryKeyCode)).Result);
                Assert.True(Gen.Marker(h).IsLegacy);
                h.Sm.Lock(LockReason.Logout);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, b.RecoveryKeyCode, "shown but never valid 1405 pw").Result);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Gen.Rotate(h);
                Gen.Finish(h);
            }
        }

        [Fact]
        public void Wrong_confirmation_group_does_not_commit()
        {
            using (var h = new Harness().Setup())
            {
                var b = h.Sm.BeginRotation(h.Sm.Token, Gen.Ticket(h));
                Assert.Equal(RotationResult.WrongCode, h.Sm.ConfirmOperationRecoveryKey("AAAAA").Result);
                Assert.True(Gen.Marker(h).IsLegacy);
                Assert.Equal(RotationResult.Success, h.Sm.ConfirmOperationRecoveryKey(Gen.Last(b.RecoveryKeyCode)).Result);
            }
        }

        [Fact]
        public void Lock_before_commit_admission_rolls_back_and_the_old_recovery_key_stays_valid()
        {
            using (var h = new Harness().Setup())
            {
                var b = h.Sm.BeginRotation(h.Sm.Token, Gen.Ticket(h));
                h.Sm.Lock(LockReason.WindowsLock);
                Assert.False(h.Sm.HasSession);
                Assert.Equal(RotationResult.WrongState, h.Sm.ConfirmOperationRecoveryKey(Gen.Last(b.RecoveryKeyCode)).Result);
                Assert.Empty(Gen.GenerationDirs(h)); // staging removed at lock
                Assert.Equal(AuthResult.InterruptedOperationRolledBack, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                h.Sm.Lock(LockReason.Logout);
                var rec = h.Sm.RecoverOwner(Harness.Owner, h.RecoveryCode, "old key still valid password 1405");
                Assert.True(rec.Ok, rec.Result.ToString());
            }
        }

        [Fact]
        public void Lock_racing_the_confirmation_wins_before_admission_and_rolls_back()
        {
            using (var h = new Harness().Setup())
            {
                var b = h.Sm.BeginRotation(h.Sm.Token, Gen.Ticket(h));
                FaultPoints.Hook = p => { if (p == FaultPoints.RotationAfterConfirm) { FaultPoints.Hook = null; h.Sm.RequestLock(LockReason.WindowsLock, TimeSpan.Zero); } };
                try { Assert.Equal(RotationResult.RolledBack, h.Sm.ConfirmOperationRecoveryKey(Gen.Last(b.RecoveryKeyCode)).Result); }
                finally { FaultPoints.Hook = null; }
                Assert.True(Gen.Marker(h).IsLegacy);
                Assert.Equal(AuthResult.InterruptedOperationRolledBack, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                Assert.Empty(Gen.GenerationDirs(h));
            }
        }

        [Fact]
        public void Lock_after_commit_admission_cannot_undo_the_commit()
        {
            using (var h = new Harness().Setup())
            {
                var b = h.Sm.BeginRotation(h.Sm.Token, Gen.Ticket(h));
                FaultPoints.Hook = p => { if (p == FaultPoints.RotationAfterStagingRename) { FaultPoints.Hook = null; h.Sm.Lock(LockReason.WindowsLock); } };
                try { Assert.Equal(RotationResult.Success, h.Sm.ConfirmOperationRecoveryKey(Gen.Last(b.RecoveryKeyCode)).Result); }
                finally { FaultPoints.Hook = null; }
                Assert.False(Gen.Marker(h).IsLegacy);
                Gen.Finish(h);
            }
        }

        [Fact]
        public void Stale_marker_is_rolled_forward_by_the_witness_and_never_falls_back()
        {
            using (var h = new Harness().Setup())
            {
                var v1 = File.ReadAllBytes(h.Paths.MarkerFile);
                Gen.Rotate(h);
                h.Restart();
                File.WriteAllBytes(h.Paths.MarkerFile, v1); // marker-only rollback while the old generation still exists
                h.Restart();
                Assert.False(Gen.Marker(h).IsLegacy); // republished from the witness
                Gen.Finish(h);
                File.WriteAllBytes(h.Paths.MarkerFile, v1); // after retirement the old generation is gone
                h.Restart();
                Assert.False(Gen.Marker(h).IsLegacy);
            }
        }

        [Fact]
        public void Without_a_witness_a_stale_marker_after_retirement_fails_closed_and_deletes_nothing()
        {
            using (var h = new Harness().Setup())
            {
                var v1 = File.ReadAllBytes(h.Paths.MarkerFile);
                Gen.Rotate(h);
                Gen.Finish(h);
                h.Sm.Lock(LockReason.Logout);
                File.Delete(GenerationWitness.PathFor(h.Paths));
                File.WriteAllBytes(h.Paths.MarkerFile, v1);
                h.Restart();
                Assert.Equal(AppState.InvalidInstallation, h.Sm.State);
                Assert.Single(Gen.GenerationDirs(h)); // nothing deleted
            }
        }

        [Fact]
        public void Witness_conflict_and_malformed_markers_fail_closed()
        {
            using (var h = new Harness().Setup())
            {
                Gen.Rotate(h);
                Gen.Finish(h);
                h.Sm.Lock(LockReason.Logout);
                var good = File.ReadAllBytes(h.Paths.MarkerFile);
                var m = Gen.Marker(h);
                foreach (var bad in new[]
                {
                    new InstallationMarker { InstallId = m.InstallId, CreatedUtc = m.CreatedUtc, GenerationId = Generations.NewId(), GenerationNumber = m.GenerationNumber }.Serialize(),
                    Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(good).Replace(m.GenerationId, m.GenerationId + ".staging")),
                    Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(good).Replace(m.GenerationId, "legacy")),
                })
                {
                    File.WriteAllBytes(h.Paths.MarkerFile, bad);
                    h.Restart();
                    Assert.Equal(AppState.InvalidInstallation, h.Sm.State);
                }
                File.WriteAllBytes(h.Paths.MarkerFile, good);
                h.Restart();
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
            }
        }

        [Fact]
        public void Unknown_directories_under_generations_are_never_deleted()
        {
            using (var h = new Harness().Setup())
            {
                var unknown = Path.Combine(Generations.GenerationsDir(h.Paths), Generations.NewId());
                Directory.CreateDirectory(Path.Combine(unknown, "data"));
                File.WriteAllText(Path.Combine(unknown, "data", "note.txt"), "synthetic");
                Gen.Rotate(h);
                Gen.Finish(h);
                Assert.True(File.Exists(Path.Combine(unknown, "data", "note.txt")));
            }
        }

        [Fact]
        public void Retirement_blocked_by_an_unexpected_file_stays_restricted_and_retries()
        {
            using (var h = new Harness().Setup())
            {
                Gen.Rotate(h);
                var stray = Path.Combine(h.Paths.Installed.DataDir, "unexpected.txt");
                File.WriteAllText(stray, "synthetic");
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.True(h.Sm.DeclineFreshBackup(h.Sm.Token));
                Assert.Equal(AppState.SecurityMaintenance, h.Sm.State);
                Assert.Equal(MaintenanceStep.RetirementBlocked, h.Sm.GetMaintenanceStatus().Step);
                Assert.True(File.Exists(stray));
                File.Delete(stray);
                Assert.True(h.Sm.RetryRetirement(h.Sm.Token));
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.False(Directory.Exists(h.Paths.Installed.DataDir));
            }
        }

        [Fact]
        public void Fresh_backup_is_verified_restorable_and_bound_to_the_new_generation()
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 7);
                Gen.Rotate(h);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                using (var outDir = new TempDir("bk-out"))
                {
                    var arc = outDir.File("fresh.pnbk");
                    Assert.Equal(SessionManager.BackupOfferResult.PasswordPolicy, h.Sm.CreateFreshBackup(h.Sm.Token, arc, "short"));
                    Assert.Equal(SessionManager.BackupOfferResult.Failed, h.Sm.CreateFreshBackup(h.Sm.Token, Path.Combine(outDir.Path, "missing", "x.pnbk"), "fresh backup passphrase 1405 ok"));
                    Assert.Equal(AppState.SecurityMaintenance, h.Sm.State); // a failed backup is not success and retires nothing
                    Assert.True(Directory.Exists(h.Paths.Installed.DataDir));
                    Assert.Equal(SessionManager.BackupOfferResult.Created, h.Sm.CreateFreshBackup(h.Sm.Token, arc, "fresh backup passphrase 1405 ok"));
                    Assert.Equal(AppState.Authenticated, h.Sm.State);
                    var m = Gen.Marker(h);
                    using (var stage = new TempDir("bk-stage"))
                    using (var info = BackupArchive.RestoreToStaging(arc, Encoding.UTF8.GetBytes("fresh backup passphrase 1405 ok"), stage.File("s"), null))
                    {
                        Assert.Equal(4, info.SchemaVersion); // schema 4 (Phase 3B school management)
                        Assert.Equal(new[] { "keys/lmk" }, info.KeyEntryNames.ToArray());
                        var meta = Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(stage.File("s"), "meta", "layout.json")));
                        Assert.Contains(m.GenerationId, meta);
                        Assert.Contains("PARVNEGAR-BACKUP-LAYOUT-V2", meta);
                        Assert.Equal(new[] { "database", "meta" }, Directory.GetDirectories(stage.File("s")).Select(Path.GetFileName).OrderBy(x => x).ToArray());
                        Assert.Throws<AuthenticationFailedException>(() => BackupArchive.RestoreToStaging(arc, Encoding.UTF8.GetBytes("wrong"), stage.File("w"), null));
                    }
                    Gen.AssertNoPlaintext(h, "fresh backup passphrase 1405 ok");
                }
            }
        }

        [Theory]
        [InlineData("UPDATE audit_event SET outcome='forged' WHERE seq = (SELECT MIN(seq) FROM audit_event);")]
        [InlineData("DELETE FROM audit_event WHERE seq = (SELECT first_seq + 1 FROM audit_segment ORDER BY generation LIMIT 1);")]
        [InlineData("UPDATE audit_event SET seq = seq + 100000 WHERE seq = (SELECT first_seq + 2 FROM audit_segment ORDER BY generation LIMIT 1);")]
        [InlineData("DELETE FROM audit_segment WHERE generation = 1;")]
        [InlineData("UPDATE audit_segment SET final_hash = zeroblob(32) WHERE generation = 2;")]
        [InlineData("UPDATE audit_segment SET anchor_seq = anchor_seq + 1 WHERE generation = 1;")]
        [InlineData("UPDATE audit_segment SET generation_id = 'legacy2' WHERE generation = 1;")]
        [InlineData("UPDATE audit_catalog SET dropped_count = 1;")]
        [InlineData("UPDATE audit_event SET generation = 1 WHERE seq = (SELECT MAX(seq) FROM audit_event);")]
        [InlineData("UPDATE audit_event SET detail = 'generation 2 final 00 op x' WHERE kind = 'audit.generation_transition' AND generation = 3;")]
        public void Each_kind_of_historical_audit_tampering_is_detected(string sql)
        {
            using (var h = new Harness().Setup())
            {
                Gen.Rotate(h); Gen.Finish(h);
                Gen.Rotate(h); Gen.Finish(h);
                Assert.True(h.Sm.VerifyAudit(h.Sm.Token).Intact);
                h.Sm.Run(h.Sm.Token, Permissions.StudentView, (c, tx, a) => AccountStore.Exec(c, tx, sql));
                var v = h.Sm.VerifyAudit(h.Sm.Token);
                Assert.False(v.Intact, "tampering not detected: " + sql);
            }
        }

        [Fact]
        public void Phase_2_style_marker_and_schema_3_are_refused_by_an_exact_v1_reader()
        {
            using (var h = new Harness().Setup())
            {
                Gen.Rotate(h);
                var bytes = File.ReadAllBytes(h.Paths.MarkerFile);
                var v = StrictJson.Parse(bytes);
                // A Phase 2 reader requires exactly these keys and this format.
                Assert.ThrowsAny<LicenseFormatException>(() => v.RequireExactKeys("created_at", "format", "install_id"));
                Assert.NotEqual(InstallationMarker.Format, v.Get("format").AsString("format"));
            }
        }
    }

    public class TransferTests
    {
        public TransferTests() { TestEnvironment.AssertExpectedArchitecture(); }

        private static string Transfer(Harness h, TransferRecipient r)
        {
            var b = h.Sm.BeginTransfer(h.Sm.Token, Gen.Ticket(h, SecurityIntent.Transfer), r);
            Assert.Equal(RotationResult.Success, b.Result);
            Assert.Equal(RotationResult.Success, h.Sm.ConfirmOperationRecoveryKey(Gen.Last(b.RecoveryKeyCode)).Result);
            return b.RecoveryKeyCode;
        }

        [Fact]
        public void Transfer_to_an_existing_delegate_disables_the_outgoing_owner_and_keeps_one_owner()
        {
            using (var h = new Harness().Setup())
            {
                Gen.Seed(h, 6);
                var before = Gen.Students(h);
                var rid = h.AddDelegate("next.owner", Gen.DelegatePw, Permissions.StudentView);
                var other = h.AddDelegate("other.delegate", Gen.DelegatePw, Permissions.StudentEdit);
                var oldRecovery = h.RecoveryCode;
                var code = Transfer(h, new TransferRecipient { ExistingAccountId = rid, CurrentPassword = Gen.DelegatePw, NewPassword = Gen.RecipientPw });
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result); // no envelope in the new generation
                Gen.Finish(h, "next.owner", Gen.RecipientPw);
                Assert.Equal(before, Gen.Students(h));
                var accounts = h.Sm.ListAccounts(h.Sm.Token);
                Assert.Single(accounts, a => a.Role == AccountRole.Owner && a.Status == AccountStatus.Active);
                Assert.Equal(AccountRole.Owner, accounts.Single(a => a.Id == rid).Role);
                var outgoing = accounts.Single(a => a.Username == Harness.Owner);
                Assert.Equal(AccountStatus.Disabled, outgoing.Status);
                Assert.False(outgoing.HasPassword);
                var o = accounts.Single(a => a.Id == other);
                Assert.False(o.HasPassword);
                Assert.Contains(Permissions.StudentEdit, o.Permissions);
                Assert.Throws<OwnershipTransferRequiredException>(() => h.Sm.SetAccountStatus(h.Sm.Token, outgoing.Id, AccountStatus.Active));
                h.Sm.Lock(LockReason.Logout);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner(Harness.Owner, oldRecovery, "outgoing owner cannot recover 1405").Result);
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.RecoverOwner("next.owner", oldRecovery, "old key cannot recover either 1405").Result);
                var rec = h.Sm.RecoverOwner("next.owner", code, "recipient recovered password 1405 ok");
                Assert.True(rec.Ok, rec.Result.ToString());
            }
        }

        [Fact]
        public void Transfer_to_a_new_account_creates_the_owner_with_its_own_credentials()
        {
            using (var h = new Harness().Setup())
            {
                Transfer(h, new TransferRecipient { NewUsername = "new.owner", NewDisplayName = "مالک جدید آزمایشی", NewPassword = Gen.RecipientPw });
                Gen.Finish(h, "new.owner", Gen.RecipientPw);
                Assert.Single(h.Sm.ListAccounts(h.Sm.Token), a => a.IsActiveOwnerSummary());
            }
        }

        [Fact]
        public void Invalid_recipients_and_wrong_recipient_password_are_refused_without_changes()
        {
            using (var h = new Harness().Setup())
            {
                var d = h.AddDelegate("cand.one", Gen.DelegatePw);
                var off = h.AddDelegate("cand.off", Gen.DelegatePw);
                h.Sm.SetAccountStatus(h.Sm.Token, off, AccountStatus.Disabled);
                var me = h.Sm.CurrentAccount.Id;
                foreach (var r in new[]
                {
                    new TransferRecipient { ExistingAccountId = me, CurrentPassword = Harness.OwnerPassword, NewPassword = Gen.RecipientPw },
                    new TransferRecipient { ExistingAccountId = off, CurrentPassword = Gen.DelegatePw, NewPassword = Gen.RecipientPw },
                    new TransferRecipient { ExistingAccountId = Guid.NewGuid(), CurrentPassword = Gen.DelegatePw, NewPassword = Gen.RecipientPw },
                    new TransferRecipient { NewUsername = "cand.one", NewPassword = Gen.RecipientPw },
                    new TransferRecipient { NewUsername = "Not Valid!", NewPassword = Gen.RecipientPw },
                })
                    Assert.Equal(RotationResult.InvalidRecipient, h.Sm.BeginTransfer(h.Sm.Token, Gen.Ticket(h, SecurityIntent.Transfer), r).Result);
                Assert.Equal(RotationResult.InvalidCredentials,
                    h.Sm.BeginTransfer(h.Sm.Token, Gen.Ticket(h, SecurityIntent.Transfer), new TransferRecipient { ExistingAccountId = d, CurrentPassword = "not the delegate password 1405", NewPassword = Gen.RecipientPw }).Result);
                Assert.Equal(RotationResult.PasswordPolicy,
                    h.Sm.BeginTransfer(h.Sm.Token, Gen.Ticket(h, SecurityIntent.Transfer), new TransferRecipient { NewUsername = "cand.two", NewPassword = "short" }).Result);
                Assert.True(Gen.Marker(h).IsLegacy);
                Assert.Empty(Gen.GenerationDirs(h));
                Assert.Throws<OwnershipTransferRequiredException>(() => h.Sm.SetRole(h.Sm.Token, d, AccountRole.Owner));
                Assert.Equal(AppState.Authenticated, h.Sm.State);
            }
        }

        [Fact]
        public void Cancelled_transfer_keeps_the_outgoing_owner()
        {
            using (var h = new Harness().Setup())
            {
                var d = h.AddDelegate("cand.three", Gen.DelegatePw);
                var b = h.Sm.BeginTransfer(h.Sm.Token, Gen.Ticket(h, SecurityIntent.Transfer), new TransferRecipient { ExistingAccountId = d, CurrentPassword = Gen.DelegatePw, NewPassword = Gen.RecipientPw });
                Assert.True(b.Ok);
                Assert.Equal(RotationResult.Cancelled, h.Sm.CancelOperation().Result);
                h.Sm.Lock(LockReason.Logout);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(AccountRole.Delegate, h.Sm.ListAccounts(h.Sm.Token).Single(a => a.Id == d).Role);
                h.Sm.Lock(LockReason.Logout);
                Assert.True(h.Sm.Login("cand.three", Gen.DelegatePw).Ok);
            }
        }
    }

    internal static class SummaryExtensions
    {
        public static bool IsActiveOwnerSummary(this AccountSummary a) => a.Role == AccountRole.Owner && a.Status == AccountStatus.Active;
    }

    public class LicenseFloorTests
    {
        public LicenseFloorTests() { TestEnvironment.AssertExpectedArchitecture(); }

        private static (Guid id, ActivationRequest req) Entitlement(Harness h)
        {
            var claims = LicenseClaims.FromPayload(SignedEnvelope.Parse(h.LicenseFile).Payload);
            h.Sm.GenerateActivationRequest(out var req);
            return (Guid.ParseExact(claims.LicenseId, "D"), req);
        }

        /// <summary>Makes the installation look like a Phase 2 database just migrated to schema 3 (floor not yet initialized).</summary>
        private static void AsMigratedSchema2(Harness h)
            => h.Sm.Run(h.Sm.Token, Permissions.StudentView, (c, tx, a) => AccountStore.Exec(c, tx, "UPDATE installation_info SET license_max_revision=0, license_payload_sha256=NULL, license_floor_state=0 WHERE id=1;"));

        private static string Floor(Harness h) => h.Sm.Run(h.Sm.Token, Permissions.StudentView, (c, tx, a) =>
        {
            var g = GenerationStore.Read(c, tx);
            return g.LicenseMaxRevision + "/" + g.LicenseFloorState + "/" + (g.LicensePayloadSha256 == null ? "null" : "hash");
        });

        [Theory]
        // installed revision, anchor revision (0 = no anchor), expected floor/state, expected state after sign-in
        [InlineData(2, 0, "2/1/hash", AppState.Authenticated)]   // installed only
        [InlineData(2, 2, "2/1/hash", AppState.Authenticated)]   // equal evidence: installed payload identity known
        [InlineData(3, 2, "3/1/hash", AppState.Authenticated)]   // installed higher than the anchor
        [InlineData(2, 4, "4/2/null", AppState.LicenseRepairRequired)] // anchor proves a higher floor; its payload is unknown
        public void Migration_initializes_the_floor_from_trusted_evidence_only(long installed, long anchor, string expected, AppState state)
        {
            using (var h = new Harness().Setup())
            {
                var (id, req) = Entitlement(h);
                var lic = h.Issuer.License(req, id, installed);
                Assert.True(h.Sm.ImportLicense(lic).IsValid);
                AsMigratedSchema2(h);
                h.Sm.Lock(LockReason.Logout);
                if (anchor == 0) File.Delete(LicenseBinding.PathFor(h.Paths));
                else
                {
                    var m = Gen.Marker(h);
                    new LicenseBinding { InstallId = m.InstallId, LicenseId = id, MaxRevision = anchor }.Write(h.Paths, new GuardKey(h.Paths, h.Dpapi));
                }
                File.WriteAllBytes(h.Paths.LicenseFile, lic);
                h.Restart();
                if (state == AppState.LicenseRepairRequired) Assert.Equal(LicenseStatus.Superseded, h.Sm.License.Status); // the anchor already refuses it pre-unlock
                if (state == AppState.LicenseRepairRequired) { Assert.True(h.Sm.ImportLicense(h.Issuer.License(req, id, anchor + 1)).Staged); }
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                if (state == AppState.LicenseRepairRequired)
                {
                    // The higher revision repaired it immediately (pending promoted after the floor accepted it).
                    Assert.Equal(AppState.Authenticated, h.Sm.State);
                    Assert.Equal((anchor + 1) + "/1/hash", Floor(h));
                }
                else
                {
                    Assert.Equal(state, h.Sm.State);
                    Assert.Equal(expected, Floor(h));
                }
            }
        }

        [Fact]
        public void Migration_with_a_higher_anchor_and_no_better_license_stays_in_owner_only_repair()
        {
            using (var h = new Harness().Setup())
            {
                var (id, req) = Entitlement(h);
                var r2 = h.Issuer.License(req, id, 2);
                Assert.True(h.Sm.ImportLicense(r2).IsValid);
                AsMigratedSchema2(h);
                h.Sm.Lock(LockReason.Logout);
                File.Delete(LicenseBinding.PathFor(h.Paths));
                h.Restart();
                // Floor initialized from the installed license (2, known). Then the anchor is gone and nothing else changes.
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal("2/1/hash", Floor(h));
                // Same revision, different signed content, after migration: conflict, fail closed.
                Assert.Equal(LicenseStatus.Conflict, h.Sm.ImportLicense(h.Issuer.License(req, id, 2, "school-0001-conflict")).Status);
                Assert.Equal(r2, File.ReadAllBytes(h.Paths.LicenseFile));
            }
        }

        [Fact]
        public void An_untrusted_anchor_is_no_evidence()
        {
            using (var h = new Harness().Setup())
            {
                var (id, req) = Entitlement(h);
                AsMigratedSchema2(h);
                h.Sm.Lock(LockReason.Logout);
                // An anchor with a forged MAC (wrong key) claiming revision 9 is ignored: the floor comes from the installed license.
                var m = Gen.Marker(h);
                var otherGuard = new GuardKey(new InstallationPaths(Path.Combine(h.Dir.Path, "elsewhere")), new FakeDpapi());
                new LicenseBinding { InstallId = m.InstallId, LicenseId = id, MaxRevision = 9 }.Write(h.Paths, otherGuard);
                h.Restart();
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal("1/1/hash", Floor(h));
            }
        }

        [Fact]
        public void Signed_in_imports_advance_the_floor_refuse_lower_and_conflicting_same_revision_content()
        {
            using (var h = new Harness().Setup())
            {
                var (id, req) = Entitlement(h);
                var r2 = h.Issuer.License(req, id, 2);
                Assert.True(h.Sm.ImportLicense(r2).IsValid);
                Assert.Equal(LicenseStatus.Superseded, h.Sm.ImportLicense(h.Issuer.License(req, id, 1)).Status);
                Assert.Equal(LicenseStatus.Conflict, h.Sm.ImportLicense(h.Issuer.License(req, id, 2, "school-0001-reissued-differently")).Status);
                Assert.True(h.Sm.ImportLicense(r2).IsValid); // identical content: idempotent
                Assert.Equal(r2, File.ReadAllBytes(h.Paths.LicenseFile));
                Assert.False(File.Exists(h.Paths.LicenseFile + ".pending"));
            }
        }

        [Fact]
        public void Lost_anchor_and_an_older_license_copied_in_by_hand_lead_to_owner_only_repair()
        {
            using (var h = new Harness().Setup())
            {
                var (id, req) = Entitlement(h);
                var r1 = h.LicenseFile;
                var r3 = h.Issuer.License(req, id, 3);
                Assert.True(h.Sm.ImportLicense(r3).IsValid);
                h.AddDelegate("delegate.lic", Gen.DelegatePw, Permissions.StudentView);
                h.Sm.Lock(LockReason.Logout);
                File.Delete(LicenseBinding.PathFor(h.Paths));
                File.WriteAllBytes(h.Paths.LicenseFile, r1);
                h.Restart();
                Assert.True(h.Sm.License.IsValid); // the pre-unlock view cannot know the floor
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(AppState.LicenseRepairRequired, h.Sm.State);
                Assert.Throws<UnauthorizedOperationException>(() => h.Sm.Run(h.Sm.Token, Permissions.StudentView, (c, t, a) => 0));
                Assert.Throws<UnauthorizedOperationException>(() => h.Sm.ListAccounts(h.Sm.Token));
                Assert.Equal(LicenseStatus.Superseded, h.Sm.ImportLicense(h.Issuer.License(req, id, 2)).Status);
                Assert.Equal(AppState.LicenseRepairRequired, h.Sm.State);
                Assert.True(h.Sm.ImportLicense(r3).IsValid); // the matching revision with the recorded payload repairs it
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                h.Sm.Lock(LockReason.Logout);

                // Same loss again; this time a delegate tries first. Delegates never reach repair, and the anchor is
                // rebuilt from the encrypted floor, so the older license is refused before sign-in afterwards.
                File.Delete(LicenseBinding.PathFor(h.Paths));
                File.WriteAllBytes(h.Paths.LicenseFile, r1);
                h.Restart();
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.Login("delegate.lic", "wrong 1405 password xyz").Result);
                Assert.Equal(AuthResult.LicenseInvalid, h.Sm.Login("delegate.lic", Gen.DelegatePw).Result);
                Assert.Equal(LicenseStatus.Superseded, h.Sm.License.Status);
                Assert.Equal(AuthResult.LicenseInvalid, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                Assert.True(h.Sm.ImportLicense(r3).Staged);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.Equal(r3, File.ReadAllBytes(h.Paths.LicenseFile));
                Assert.True(File.Exists(LicenseBinding.PathFor(h.Paths)));
            }
        }

        [Fact]
        public void Pre_unlock_import_is_staged_and_promoted_only_after_the_floor_accepts_it()
        {
            using (var h = new Harness().Setup())
            {
                var (id, req) = Entitlement(h);
                h.Sm.Lock(LockReason.Logout);
                var r2 = h.Issuer.License(req, id, 2);
                var check = h.Sm.ImportLicense(r2);
                Assert.True(check.IsValid);
                Assert.True(check.Staged);
                Assert.Equal(h.LicenseFile, File.ReadAllBytes(h.Paths.LicenseFile)); // the working license is not replaced yet
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(r2, File.ReadAllBytes(h.Paths.LicenseFile));
                Assert.False(File.Exists(h.Paths.LicenseFile + ".pending"));
            }
        }

        [Fact]
        public void A_staged_conflicting_license_is_discarded_and_the_valid_one_stays()
        {
            using (var h = new Harness().Setup())
            {
                var (id, req) = Entitlement(h);
                h.Sm.Lock(LockReason.Logout);
                var conflict = h.Issuer.License(req, id, 1, "school-0001-variant");
                Assert.True(h.Sm.ImportLicense(conflict).Staged);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.Equal(h.LicenseFile, File.ReadAllBytes(h.Paths.LicenseFile));
                Assert.False(File.Exists(h.Paths.LicenseFile + ".pending"));
            }
        }

        [Fact]
        public void Wrong_device_installed_license_with_a_valid_reissue_pending_allows_repair_sign_in()
        {
            using (var h = new Harness().Setup())
            {
                var (id, _) = Entitlement(h);
                h.Sm.Lock(LockReason.Logout);
                h.Signals.Smbios = "replaced-board-0001"; h.Signals.Disk = "replaced-disk-0001"; // hardware changed: installed license no longer matches
                h.Restart();
                Assert.Equal(AppState.Unlicensed, h.Sm.State);
                h.Sm.GenerateActivationRequest(out var req2);
                var reissue = h.Issuer.License(req2, id, 2);
                Assert.True(h.Sm.ImportLicense(reissue).Staged);
                Assert.Equal(AppState.Locked, h.Sm.State);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.Equal(reissue, File.ReadAllBytes(h.Paths.LicenseFile));
            }
        }

        [Fact]
        public void A_foreign_license_left_pending_never_replaces_the_working_license()
        {
            using (var h = new Harness().Setup())
            {
                h.Sm.GenerateActivationRequest(out var req);
                h.Sm.Lock(LockReason.Logout);
                File.Delete(LicenseBinding.PathFor(h.Paths));
                File.WriteAllBytes(h.Paths.LicenseFile + ".pending", h.Issuer.License(req, Guid.NewGuid())); // planted by hand
                h.Restart();
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(AppState.Authenticated, h.Sm.State);
                Assert.Equal(h.LicenseFile, File.ReadAllBytes(h.Paths.LicenseFile));
                Assert.False(File.Exists(h.Paths.LicenseFile + ".pending"));
            }
        }

        [Fact]
        public void Owner_recovery_with_a_wrong_device_license_and_a_pending_reissue_promotes_the_reissue()
        {
            using (var h = new Harness().Setup())
            {
                var (id, _) = Entitlement(h);
                h.Sm.Lock(LockReason.Logout);
                h.Signals.Smbios = "replaced-board-0002"; h.Signals.Disk = "replaced-disk-0002";
                h.Restart();
                Assert.Equal(AuthResult.LicenseInvalid, h.Sm.RecoverOwner(Harness.Owner, h.RecoveryCode, "recovery needs a license 1405 ok").Result);
                h.Sm.GenerateActivationRequest(out var req2);
                var reissue = h.Issuer.License(req2, id, 2);
                Assert.True(h.Sm.ImportLicense(reissue).Staged);
                var rec = h.Sm.RecoverOwner(Harness.Owner, h.RecoveryCode, "recovered with the reissue 1405 ok");
                Assert.True(rec.Ok, rec.Result.ToString());
                Assert.Equal(reissue, File.ReadAllBytes(h.Paths.LicenseFile));
                Assert.Equal(AppState.RecoveryKeyConfirmationRequired, h.Sm.State);
            }
        }

        [Fact]
        public void Floor_survives_rotation_and_transfer()
        {
            using (var h = new Harness().Setup())
            {
                var (id, req) = Entitlement(h);
                Assert.True(h.Sm.ImportLicense(h.Issuer.License(req, id, 4)).IsValid);
                Gen.Rotate(h); Gen.Finish(h);
                Assert.Equal(LicenseStatus.Superseded, h.Sm.ImportLicense(h.Issuer.License(req, id, 3)).Status);
                var d = h.AddDelegate("floor.recipient", Gen.DelegatePw);
                var b = h.Sm.BeginTransfer(h.Sm.Token, Gen.Ticket(h, SecurityIntent.Transfer), new TransferRecipient { ExistingAccountId = d, CurrentPassword = Gen.DelegatePw, NewPassword = Gen.RecipientPw });
                Assert.True(h.Sm.ConfirmOperationRecoveryKey(Gen.Last(b.RecoveryKeyCode)).Ok);
                Gen.Finish(h, "floor.recipient", Gen.RecipientPw);
                Assert.Equal(LicenseStatus.Conflict, h.Sm.ImportLicense(h.Issuer.License(req, id, 4, "school-0001-other")).Status);
            }
        }

        [Fact]
        public void Interrupted_signed_in_import_after_the_floor_commit_is_promoted_at_the_next_sign_in()
        {
            using (var h = new Harness().Setup())
            {
                var (id, req) = Entitlement(h);
                var r2 = h.Issuer.License(req, id, 2);
                FaultPoints.Hook = p => { if (p == FaultPoints.LicenseAfterFloorCommit) throw new IOException("synthetic interruption"); };
                try { Assert.Throws<IOException>(() => h.Sm.ImportLicense(r2)); }
                finally { FaultPoints.Hook = null; }
                Assert.Equal(h.LicenseFile, File.ReadAllBytes(h.Paths.LicenseFile));
                Assert.True(File.Exists(h.Paths.LicenseFile + ".pending"));
                h.Restart();
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(r2, File.ReadAllBytes(h.Paths.LicenseFile));
                Assert.False(File.Exists(h.Paths.LicenseFile + ".pending"));
            }
        }
    }
}
