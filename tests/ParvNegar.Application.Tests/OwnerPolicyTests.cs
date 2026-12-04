using System;
using System.IO;
using System.Linq;
using ParvNegar.Application.Security;
using ParvNegar.Licensing;
using ParvNegar.Tests.Shared;
using Xunit;

namespace ParvNegar.Application.Tests
{
    /// <summary>Owner decisions of 2026-11-30: single Owner and owner-only portable backup (AUTHORIZATION-MATRIX.md).</summary>
    public class SingleOwnerAndBackupPolicyTests
    {
        public SingleOwnerAndBackupPolicyTests() { TestEnvironment.AssertExpectedArchitecture(); }

        private const string DelegatePw = "delegate initial password 2026";
        private const string DelegateNewPw = "delegate chosen password 1405";

        private static int ActiveOwners(Harness h)
            => h.Sm.ListAccounts(h.Sm.Token).Count(a => a.Role == AccountRole.Owner && a.Status == AccountStatus.Active);

        private static void Sql(Harness h, string sql)
            => h.Sm.Run(h.Sm.Token, null, (c, t, a) => { var cmd = c.CreateCommand(); cmd.Transaction = t; cmd.CommandText = sql; cmd.ExecuteNonQuery(); return 0; });

        [Fact]
        public void A_role_change_never_creates_a_second_owner()
        {
            using (var h = new Harness().Setup())
            {
                var id = h.AddDelegate("deputy.one", DelegatePw, Permissions.StudentView);
                Assert.Throws<OwnershipTransferRequiredException>(() => h.Sm.SetRole(h.Sm.Token, id, AccountRole.Owner));
                Assert.Equal(1, ActiveOwners(h));
                var deputy = h.Sm.ListAccounts(h.Sm.Token).Single(a => a.Id == id);
                Assert.Equal(AccountRole.Delegate, deputy.Role);
                Assert.Equal(new[] { Permissions.StudentView }, deputy.Permissions); // unchanged by the refused call
                Assert.Throws<LastOwnerException>(() => h.Sm.SetRole(h.Sm.Token, h.Sm.CurrentAccount.Id, AccountRole.Delegate));
                h.Sm.SetRole(h.Sm.Token, id, AccountRole.Delegate); // no-op stays allowed
                Assert.Equal(1, ActiveOwners(h));
            }
        }

        [Fact]
        public void A_disabled_legacy_second_owner_cannot_be_re_enabled_while_an_owner_is_active()
        {
            using (var h = new Harness().Setup())
            {
                var id = h.AddDelegate("legacy.owner", DelegatePw);
                // A Phase 2 development database may contain a second Owner created by the old unrestricted promotion.
                Sql(h, "UPDATE account SET role=1 WHERE id='" + id.ToString("D") + "';");
                Assert.Equal(2, ActiveOwners(h));
                h.Sm.SetAccountStatus(h.Sm.Token, id, AccountStatus.Disabled); // reducing to one Owner is allowed
                Assert.Equal(1, ActiveOwners(h));
                Assert.Throws<OwnershipTransferRequiredException>(() => h.Sm.SetAccountStatus(h.Sm.Token, id, AccountStatus.Active));
                Assert.Equal(1, ActiveOwners(h));
            }
        }

        [Fact]
        public void Two_active_owners_fail_closed_at_sign_in_and_recovery_and_nothing_is_changed()
        {
            using (var h = new Harness().Setup())
            {
                var id = h.AddDelegate("legacy.owner", DelegatePw);
                h.AddDelegate("deputy.one", DelegatePw, Permissions.StudentView);
                Sql(h, "UPDATE account SET role=1 WHERE id='" + id.ToString("D") + "';"); // legacy unrestricted promotion
                h.Sm.Lock(LockReason.Logout);
                var keysBefore = KeyFiles(h);

                Assert.Equal(AuthResult.OwnerInvariantViolation, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                Assert.False(h.Sm.HasSession);
                Assert.Equal(AuthResult.OwnerInvariantViolation, h.Sm.Login("legacy.owner", DelegatePw).Result);
                Assert.Equal(AuthResult.OwnerInvariantViolation, h.Sm.Login("deputy.one", DelegatePw).Result);
                Assert.False(h.Sm.HasSession);
                Assert.Equal(AuthResult.OwnerInvariantViolation, h.Sm.RecoverOwner(Harness.Owner, h.RecoveryCode, "recovered owner password 1405 ok").Result);
                Assert.False(h.Sm.HasSession);
                // Wrong credentials still look like ordinary failures: the state is not revealed before authentication.
                Assert.Equal(AuthResult.InvalidCredentials, h.Sm.Login(Harness.Owner, "not the owner password at all").Result);

                // No envelope, recovery key or device secret was replaced, rotated or removed by the refused attempts.
                Assert.Equal(keysBefore, KeyFiles(h));
                Assert.Equal(AppState.Locked, h.Sm.State);
            }
        }

        private static System.Collections.Generic.SortedDictionary<string, string> KeyFiles(Harness h)
        {
            var d = new System.Collections.Generic.SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var (path, bytes) in h.AllFiles())
            {
                var ext = Path.GetExtension(path);
                if (ext == ".pnke" || ext == ".pnds") d[path.Substring(h.Paths.Root.Length)] = Convert.ToBase64String(bytes);
            }
            return d;
        }

        [Fact]
        public void No_active_owner_fails_closed_for_delegates()
        {
            using (var h = new Harness().Setup())
            {
                h.AddDelegate("deputy.one", DelegatePw, Permissions.StudentView);
                Sql(h, "UPDATE account SET status=2 WHERE role=1;"); // tampered or legacy: no active Owner left
                h.Sm.Lock(LockReason.Logout);
                Assert.Equal(AuthResult.OwnerInvariantViolation, h.Sm.Login("deputy.one", DelegatePw).Result);
                Assert.False(h.Sm.HasSession);
            }
        }

        [Fact]
        public void Full_portable_backup_is_owner_only_even_with_a_legacy_backup_create_grant()
        {
            using (var h = new Harness().Setup())
            {
                Assert.True(Permissions.IsOwnerOnly(Permissions.BackupCreate));
                Assert.False(Permissions.IsGrantable(Permissions.BackupCreate));
                Assert.Equal("backup.create", Permissions.BackupCreate); // stored identifier unchanged
                Assert.Equal(1, h.Sm.Run(h.Sm.Token, Permissions.BackupCreate, (c, t, a) => 1)); // the Owner may
                Assert.Equal(1, h.Sm.Run(h.Sm.Token, Permissions.BackupRestore, (c, t, a) => 1));

                var id = h.AddDelegate("deputy.one", DelegatePw, Permissions.StudentView);
                Assert.Throws<UnauthorizedOperationException>(() => h.Sm.SetPermissions(h.Sm.Token, id, new[] { Permissions.StudentView, Permissions.BackupCreate }));
                // A grant row written before this decision (old Grantable list) stays in the database but is ignored.
                Sql(h, "INSERT INTO account_permission(account_id, permission, granted_utc, granted_by) VALUES ('" + id.ToString("D") + "','backup.create','2026-11-28T00:00:00.000Z','" + h.Sm.CurrentAccount.Id.ToString("D") + "');");

                h.Sm.Lock(LockReason.Logout);
                Assert.True(h.Sm.Login("deputy.one", DelegatePw).Ok);
                Assert.True(h.Sm.ChangePassword(DelegatePw, DelegateNewPw).Ok);
                Assert.Throws<UnauthorizedOperationException>(() => h.Sm.Run(h.Sm.Token, Permissions.BackupCreate, (c, t, a) => 1));
                Assert.Throws<UnauthorizedOperationException>(() => h.Sm.Run(h.Sm.Token, Permissions.BackupRestore, (c, t, a) => 1));
                Assert.DoesNotContain(Permissions.BackupCreate, h.Sm.EffectivePermissions());
                Assert.Equal(1, h.Sm.Run(h.Sm.Token, Permissions.StudentView, (c, t, a) => 1));
            }
        }
    }

    /// <summary>Owner decision O-LIC-FOREIGN (2026-11-30): an initialized installation stays bound to its entitlement (LICENSING-ARCHITECTURE.md §6a).</summary>
    public class LicenseEntitlementTests
    {
        public LicenseEntitlementTests() { TestEnvironment.AssertExpectedArchitecture(); }

        private static Guid BoundId(Harness h) => Guid.ParseExact(h.Sm.License.Claims.LicenseId, "D");

        [Fact]
        public void A_valid_foreign_license_is_refused_signed_in_and_before_sign_in_and_nothing_changes()
        {
            using (var h = new Harness().Setup())
            {
                var id = BoundId(h);
                h.Sm.GenerateActivationRequest(out var req);
                var before = File.ReadAllBytes(h.Paths.LicenseFile);
                var foreign = h.Sm.ImportLicense(h.Issuer.License(req, Guid.NewGuid(), revision: 5));
                Assert.Equal(LicenseStatus.ForeignEntitlement, foreign.Status);
                Assert.Equal(before, File.ReadAllBytes(h.Paths.LicenseFile));
                Assert.True(File.Exists(LicenseBinding.PathFor(h.Paths)));

                h.Sm.Lock(LockReason.Logout);
                Assert.Equal(LicenseStatus.ForeignEntitlement, h.Sm.ImportLicense(h.Issuer.License(req, Guid.NewGuid())).Status);
                Assert.Equal(before, File.ReadAllBytes(h.Paths.LicenseFile));
                Assert.Equal(id, BoundId(h));
                Assert.Equal(AppState.Locked, h.Sm.State);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
            }
        }

        [Fact]
        public void Same_entitlement_reimport_is_idempotent_newer_revision_replaces_and_older_is_refused_before_sign_in()
        {
            using (var h = new Harness().Setup())
            {
                var id = BoundId(h);
                h.Sm.GenerateActivationRequest(out var req);
                Assert.True(h.Sm.ImportLicense(h.LicenseFile).IsValid); // same file again
                Assert.True(h.Sm.ImportLicense(h.Issuer.License(req, id, revision: 3)).IsValid);
                Assert.Equal(3, h.Sm.License.Claims.LicenseRevision);
                h.Sm.Lock(LockReason.Logout);
                var r3 = File.ReadAllBytes(h.Paths.LicenseFile);
                Assert.Equal(LicenseStatus.Superseded, h.Sm.ImportLicense(h.Issuer.License(req, id, revision: 2)).Status);
                Assert.Equal(r3, File.ReadAllBytes(h.Paths.LicenseFile));
                // Revision 3 is recorded in the anchor: putting revision 1 back by hand is not accepted either.
                File.WriteAllBytes(h.Paths.LicenseFile, h.LicenseFile);
                h.Restart();
                Assert.Equal(LicenseStatus.Superseded, h.Sm.License.Status);
                Assert.Equal(AppState.Unlicensed, h.Sm.State);
                Assert.True(h.Sm.ImportLicense(h.Issuer.License(req, id, revision: 4)).IsValid); // pre-unlock, same entitlement
                Assert.Equal(AppState.Locked, h.Sm.State);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
            }
        }

        [Fact]
        public void A_foreign_license_copied_in_by_hand_does_not_unlock_the_installation()
        {
            using (var h = new Harness().Setup())
            {
                h.Sm.GenerateActivationRequest(out var req);
                h.Sm.Lock(LockReason.Logout);
                File.WriteAllBytes(h.Paths.LicenseFile, h.Issuer.License(req, Guid.NewGuid()));
                h.Restart();
                Assert.Equal(LicenseStatus.ForeignEntitlement, h.Sm.License.Status);
                Assert.Equal(AppState.Unlicensed, h.Sm.State);
                Assert.False(h.Sm.HasSession);
            }
        }

        [Fact]
        public void Without_the_anchor_the_database_binding_still_refuses_a_foreign_license_at_sign_in_and_recovery()
        {
            using (var h = new Harness().Setup())
            {
                h.Sm.GenerateActivationRequest(out var req);
                h.Sm.Lock(LockReason.Logout);
                File.Delete(LicenseBinding.PathFor(h.Paths)); // an administrator deleted the anchor
                var foreignFile = h.Issuer.License(req, Guid.NewGuid());
                File.WriteAllBytes(h.Paths.LicenseFile, foreignFile); // and copied a foreign license in by hand
                h.Restart();
                Assert.True(h.Sm.License.IsValid); // cannot be decided before unlock
                // The provisional pre-unlock binding is the installed (foreign) license: nothing decides for the database yet.
                Assert.Equal(LicenseStatus.ForeignEntitlement, h.Sm.ImportLicense(h.LicenseFile).Status);
                Assert.Equal(AuthResult.LicenseInvalid, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                Assert.False(h.Sm.HasSession);
                Assert.True(File.Exists(LicenseBinding.PathFor(h.Paths))); // re-created from the database after the credential check
                Assert.Equal(AuthResult.LicenseInvalid, h.Sm.RecoverOwner(Harness.Owner, h.RecoveryCode, "recovered owner password 1405 ok").Result);
                Assert.False(h.Sm.HasSession);
                // The original entitlement is imported again before sign-in: sign-in works.
                Assert.True(h.Sm.ImportLicense(h.LicenseFile).IsValid);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.True(File.Exists(LicenseBinding.PathFor(h.Paths)));
                Assert.Equal(LicenseStatus.ForeignEntitlement, h.Sm.ImportLicense(foreignFile).Status);
            }
        }

        [Fact]
        public void Without_the_anchor_a_foreign_import_never_replaces_a_working_license()
        {
            using (var h = new Harness().Setup())
            {
                h.Sm.GenerateActivationRequest(out var req);
                h.Sm.Lock(LockReason.Logout);
                File.Delete(LicenseBinding.PathFor(h.Paths));
                h.Restart();
                var before = File.ReadAllBytes(h.Paths.LicenseFile);
                Assert.Equal(LicenseStatus.ForeignEntitlement, h.Sm.ImportLicense(h.Issuer.License(req, Guid.NewGuid(), revision: 7)).Status);
                Assert.Equal(before, File.ReadAllBytes(h.Paths.LicenseFile)); // the installation stays usable
                Assert.Equal(AppState.Locked, h.Sm.State);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
            }
        }

        [Fact]
        public void After_a_hardware_change_without_the_anchor_a_reissued_license_of_the_same_entitlement_is_accepted()
        {
            using (var h = new Harness().Setup())
            {
                var id = BoundId(h);
                h.Sm.Lock(LockReason.Logout);
                File.Delete(LicenseBinding.PathFor(h.Paths));
                h.Signals.Disk = "REPLACED-DISK-0001"; h.Signals.Smbios = "00000000-0000-0000-0000-00000000BEEF"; // two of three signals changed
                h.Restart();
                Assert.False(h.Sm.License.IsValid); // the old device binding no longer matches
                h.Sm.GenerateActivationRequest(out var req);
                Assert.True(h.Sm.ImportLicense(h.Issuer.License(req, id, revision: 2)).IsValid); // publisher reissue
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.Equal(2, LicenseBinding.Read(h.Paths, GuardFor(h), InstallId(h)).MaxRevision);
            }
        }

        private static GuardKey GuardFor(Harness h) => new GuardKey(h.Paths, h.Dpapi);
        private static Guid InstallId(Harness h) => InstallationMarker.Read(h.Paths.MarkerFile).InstallId;

        [Fact]
        public void A_tampered_anchor_is_ignored_and_rewritten_from_the_database()
        {
            using (var h = new Harness().Setup())
            {
                var path = LicenseBinding.PathFor(h.Paths);
                var text = File.ReadAllText(path).Replace("\"max_revision\":1", "\"max_revision\":9");
                File.WriteAllText(path, text);
                h.Sm.Lock(LockReason.Logout);
                h.Restart();
                Assert.Equal(AppState.Locked, h.Sm.State); // MAC mismatch: treated as absent, revision 1 still usable
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                h.Sm.GenerateActivationRequest(out var req);
                Assert.Equal(LicenseStatus.ForeignEntitlement, h.Sm.ImportLicense(h.Issuer.License(req, Guid.NewGuid())).Status);
            }
        }
    }
}
