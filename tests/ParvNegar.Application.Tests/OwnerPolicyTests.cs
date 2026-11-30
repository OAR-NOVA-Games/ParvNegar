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
                h.Restart();
                var foreignFile = h.Issuer.License(req, Guid.NewGuid());
                Assert.True(h.Sm.ImportLicense(foreignFile).IsValid); // cannot be decided before unlock
                Assert.Equal(AuthResult.LicenseInvalid, h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Result);
                Assert.False(h.Sm.HasSession);
                Assert.Equal(AuthResult.LicenseInvalid, h.Sm.RecoverOwner(Harness.Owner, h.RecoveryCode, "recovered owner password 1405 ok").Result);
                Assert.False(h.Sm.HasSession);
                // The original entitlement is imported again: sign-in works and the anchor is re-created.
                Assert.True(h.Sm.ImportLicense(h.LicenseFile).IsValid);
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Assert.True(File.Exists(LicenseBinding.PathFor(h.Paths)));
                Assert.Equal(LicenseStatus.ForeignEntitlement, h.Sm.ImportLicense(foreignFile).Status);
            }
        }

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
