using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using ParvNegar.Licensing;
using ParvNegar.Security;
using ParvNegar.Storage;

namespace ParvNegar.Application.Security
{
    public sealed class AccountSummary
    {
        public Guid Id; public string Username; public string DisplayName; public AccountRole Role; public AccountStatus Status;
        public bool MustChangePassword; public bool HasPassword; public string[] Permissions;
    }

    public sealed partial class SessionManager
    {
        // ------------------------------------------------------------------ owner recovery

        /// <summary>
        /// Owner recovery with the installation's recovery key (RECOVERY-POLICY.md). Requires a valid license.
        /// Same device: the owner gets a new password and envelope; the old envelope is removed.
        /// Device secret unreadable (Windows reinstalled or data moved to replacement hardware): additionally a
        /// new device secret is created, every other account's envelope is removed and those accounts must be
        /// reset by the owner (device re-binding). The transaction that makes the new password authoritative
        /// also marks the used recovery key (recovery_confirmed = 0). A new recovery key is then generated as a
        /// pending key and returned once; the used key stays valid until the owner confirms the new one, and an
        /// owner who signs in while recovery_confirmed = 0 must establish a new key before any protected work.
        /// No account is ever created by recovery.
        /// </summary>
        public AuthOutcome RecoverOwner(string username, string recoveryCode, string newPassword)
        {
            lock (_gate)
            {
                if (_session != null) return AuthOutcome.Of(AuthResult.WrongState);
                if (!LicenseAllowsSignIn()) return AuthOutcome.Of(AuthResult.LicenseInvalid);
                if (!_paths.IsInitialized) return AuthOutcome.Of(AuthResult.NotInitialized);
            }
            var canonical = Usernames.Canonicalize(username);
            if (canonical == null) return AuthOutcome.Of(AuthResult.InvalidCredentials);
            var problem = PasswordPolicy.Check(newPassword, canonical, out var pw);
            if (problem != PasswordProblem.None) return new AuthOutcome { Result = AuthResult.PasswordPolicy, PasswordProblem = problem };
            var wait = _throttle.RemainingWait("recovery");
            if (wait > TimeSpan.Zero) { Bytes.Wipe(pw); return new AuthOutcome { Result = AuthResult.Throttled, RetryAfter = wait }; }
            var rk = TypedCode.Decode(recoveryCode, 32, TypedCode.RecoveryKeyPurpose);
            if (rk == null) { Bytes.Wipe(pw); return AuthOutcome.Of(AuthResult.InvalidCode); }
            return RecoverOwnerCore(canonical, rk, pw);
        }

        /// <summary>
        /// Recovery after the inputs are validated. Takes ownership of <paramref name="rk"/> and <paramref name="pw"/> and
        /// wipes both. Also the fresh successor authentication after an ambiguous-generation completion (ADR-P3A-05).
        /// </summary>
        private AuthOutcome RecoverOwnerCore(string canonical, byte[] rk, byte[] pw)
        {
            if (!KdfGate.Wait(0)) { Bytes.Wipe(pw); Bytes.Wipe(rk); return AuthOutcome.Of(AuthResult.Busy); }
            try
            {
                // Recovery follows the marker to the selected generation only; retired generations are never searched (§18.3).
                var res = GenerationResolver.Resolve(_paths, _guard);
                if (!res.Ok) { _journal.Append(AuditKinds.SecurityFailure, "generation", res.Problem.ToString()); Refresh(); return AuthOutcome.Of(AuthResult.GenerationInvalid); }
                var marker = res.Marker;
                LocalMasterKey lmk = null;
                EnvelopeBinding binding = null;
                foreach (var f in Directory.Exists(res.Layout.RecoveryDir) ? Directory.GetFiles(res.Layout.RecoveryDir, "*.pnke") : new string[0])
                {
                    try { lmk = KeyEnvelopeV2.UnwrapWithRecoveryKey(File.ReadAllBytes(f), rk, marker.InstallId, out binding); break; }
                    catch (AuthenticationFailedException) { }
                    catch (MalformedDataException) { }
                    catch (IOException) { }
                }
                if (lmk == null) return RecoveryFailed("wrong-key");

                SqliteConnection c;
                try { c = EncryptedDatabase.Open(res.Layout.Database, lmk.DatabaseKey()); MigrateSecuritySchema(c); }
                catch (Exception ex) when (ex is DatabaseKeyException || ex is SqliteException || ex is MigrationException) { lmk.Dispose(); return RecoveryFailed("database"); }
                var info = AccountStore.Installation(c);
                var owner = AccountStore.ByUsername(c, canonical);
                if (info == null || info.InstallId != marker.InstallId || info.RecoveryEnvelopeId != binding.EnvelopeId || info.RecoveryRevision != binding.Revision
                    || owner == null || !owner.IsActiveOwner)
                {
                    FailureAudit(c, lmk, res, AuditKinds.RecoveryFailure, owner?.Id.ToString("D"), "rejected",
                        info != null && info.RecoveryRevision != binding.Revision ? "stale recovery envelope" : "not an active owner");
                    c.Dispose(); lmk.Dispose();
                    return RecoveryFailed("rejected");
                }
                var generationCheck = VerifySelectedGeneration(c, res);
                if (generationCheck != null)
                {
                    _journal.Append(AuditKinds.SecurityFailure, "generation", generationCheck);
                    c.Dispose(); lmk.Dispose();
                    return AuthOutcome.Of(AuthResult.GenerationInvalid);
                }
                // Single Owner invariant (O-MULTIOWNER): never pick one of several Owners, never act without one.
                var activeOwners = AccountStore.ActiveOwnerCount(c, null);
                if (activeOwners != 1)
                {
                    FailureAudit(c, lmk, res, AuditKinds.RecoveryFailure, owner.Id.ToString("D"), "rejected", "owner-invariant: active owners " + activeOwners);
                    c.Dispose(); lmk.Dispose();
                    _journal.Append(AuditKinds.RecoveryFailure, null, "owner-invariant");
                    return AuthOutcome.Of(AuthResult.OwnerInvariantViolation);
                }
                var session = new Session(c, lmk, owner, marker.InstallId, _clock) { Layout = res.Layout };
                // Re-binding is decided by the primary device secret only. A device.pnds.new left by an interrupted
                // re-binding is discarded and the re-binding is redone, whether or not its transaction committed.
                var device = LoadPrimaryDeviceSecret(marker.InstallId);
                bool rebind = device == null;
                string newCode = null;
                AuthResult finish;
                lock (_gate)
                {
                    StartSession(session);
                    try
                    {
                        // An interrupted, uncommitted operation is rolled back before the recovered password is written.
                        finish = RollbackIfFrozen(session, res);
                        if (finish != AuthResult.Success && finish != AuthResult.InterruptedOperationRolledBack) throw new RollbackBlockedException(finish);
                        if (rebind) device = RebindDevice(session, marker.InstallId, pw);
                        else ReplaceEnvelope(session, owner, pw, device, mustChange: false, AuditKinds.Recovery, owner.Id, recoveryKeyUsed: true);
                        FaultPoints.Hit(FaultPoints.RecoveryAfterPasswordCommit);
                        _throttle.RecordSuccess("recovery");
                        session.Account = AccountStore.ById(c, owner.Id);
                        var gate = FinishSignIn(session, res, rollbackDone: true);
                        if (gate == AuthResult.LicenseInvalid) throw new LicenseGateException();
                        // The new password is already in force; a failed schema upgrade only refuses this session (retry by signing in).
                        if (gate == AuthResult.Failed) throw new RollbackBlockedException(AuthResult.Failed);
                        session.RecoveryKeyPendingConfirmation = true;
                        newCode = IssuePendingRecoveryKey(session);
                        _state = ComputeState();
                    }
                    catch (RollbackBlockedException blocked)
                    {
                        // Ambiguous or incomplete rollback (§18.3): fail closed, nothing written, nothing deleted.
                        EndSession(LockReason.Explicit, raise: false);
                        _state = ComputeState();
                        finish = blocked.Result;
                    }
                    catch (LicenseGateException)
                    {
                        EndSession(LockReason.Explicit, raise: false);
                        _state = ComputeState();
                        finish = AuthResult.LicenseInvalid;
                    }
                    catch
                    {
                        // Never leave a half-recovered session open: the persistent state is consistent at every step.
                        EndSession(LockReason.Explicit, raise: false);
                        _state = ComputeState();
                        throw;
                    }
                }
                Bytes.Wipe(device);
                if (finish == AuthResult.LicenseInvalid) { Refresh(); return AuthOutcome.Of(AuthResult.LicenseInvalid); }
                if (newCode == null) { RaiseChanged(); return AuthOutcome.Of(finish); }
                FaultPoints.Hit(FaultPoints.RecoveryKeyBeforePresentation);
                RaiseChanged();
                return new AuthOutcome { Result = AuthResult.Success, RecoveryKeyCode = newCode };
            }
            finally { Bytes.Wipe(pw); Bytes.Wipe(rk); KdfGate.Release(); }
        }

        private sealed class LicenseGateException : Exception { }

        private sealed class RollbackBlockedException : Exception
        {
            public RollbackBlockedException(AuthResult r) { Result = r; }
            public AuthResult Result { get; }
        }

        private AuthOutcome RecoveryFailed(string why)
        {
            _throttle.RecordFailure("recovery");
            _journal.Append(AuditKinds.RecoveryFailure, null, why);
            return AuthOutcome.Of(AuthResult.InvalidCredentials);
        }

        /// <summary>
        /// Device re-binding after the device secret became unreadable. Order: new device secret written as
        /// device.pnds.new and the owner's new envelope (both unused yet), then one DB transaction (owner moves to
        /// the new envelope; every other account loses its envelope and must be reset; device_generation + 1;
        /// recovery key marked as used), then device.pnds.new replaces device.pnds, then old envelopes are
        /// deleted. A crash after the transaction is finished by the next sign-in, which also accepts the pending
        /// device secret; a crash before it leaves the old state, and recovery can simply be repeated.
        /// </summary>
        private byte[] RebindDevice(Session s, Guid installId, byte[] pw)
        {
            var layout = s.Layout;
            var deviceFile = _paths.Installed.DeviceSecretFile;
            var pending = deviceFile + ".new";
            if (File.Exists(pending)) File.Delete(pending);
            var device = DeviceSecret.CreateFile(pending, installId, _dpapi);
            FaultPoints.Hit(FaultPoints.RebindAfterPendingDevice);
            var owner = AccountStore.ById(s.Connection, s.Account.Id);
            var newId = Guid.NewGuid();
            var newRev = owner.EnvelopeRevision + 1;
            AtomicFile.Write(layout.AccountEnvelope(newId), KeyEnvelopeV2.WrapWithPasswordAndDevice(s.Lmk, pw, device,
                new EnvelopeBinding(owner.Id, installId, newId, (uint)newRev, EnvelopeBinding.HashUsername(owner.Username)), _options.Kdf));
            FaultPoints.Hit(FaultPoints.EnvelopeAfterNewFile);
            var others = AccountStore.All(s.Connection).Where(a => a.Id != owner.Id && a.EnvelopeId.HasValue).ToList();
            using (var tx = s.Connection.BeginTransaction(deferred: false))
            {
                if (!AccountStore.SetEnvelope(s.Connection, tx, owner.Id, owner.EnvelopeRevision, newId, newRev, false, _clock.UtcNow)) throw new InvalidOperationException("owner changed");
                foreach (var a in others) AccountStore.SetEnvelope(s.Connection, tx, a.Id, a.EnvelopeRevision, null, a.EnvelopeRevision + 1, true, _clock.UtcNow);
                AccountStore.Exec(s.Connection, tx, "UPDATE installation_info SET device_generation=device_generation+1, recovery_confirmed=0 WHERE id=1;");
                s.Audit.Append(AuditKinds.DeviceRebind, owner.Id.ToString("D"), null, "success", others.Count + " other account(s) need a password reset", tx: tx);
                s.Audit.Append(AuditKinds.Recovery, owner.Id.ToString("D"), owner.Id.ToString("D"), "success", "with device re-binding", tx: tx);
                tx.Commit();
            }
            FaultPoints.Hit(FaultPoints.RebindAfterCommit);
            AtomicFile.Write(deviceFile, File.ReadAllBytes(pending));
            File.Delete(pending);
            FaultPoints.Hit(FaultPoints.RebindAfterDeviceReplaced);
            if (owner.EnvelopeId.HasValue) try { File.Delete(layout.AccountEnvelope(owner.EnvelopeId.Value)); } catch (IOException) { }
            foreach (var a in others) try { File.Delete(layout.AccountEnvelope(a.EnvelopeId.Value)); } catch (IOException) { }
            return device;
        }

        // ------------------------------------------------------------------ account administration (owner only)

        public IReadOnlyList<AccountSummary> ListAccounts(SessionToken token) => Run(token, Permissions.AccountsManage, (c, tx, actor) =>
            (IReadOnlyList<AccountSummary>)AccountStore.All(c, tx).Select(a => new AccountSummary
            {
                Id = a.Id, Username = a.Username, DisplayName = a.DisplayName, Role = a.Role, Status = a.Status, MustChangePassword = a.MustChangePassword,
                HasPassword = a.EnvelopeId.HasValue, Permissions = AccountStore.Permissions(c, a.Id, tx).OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            }).ToList());

        /// <summary>Creates a delegated administrator with a temporary password (must be changed at first sign-in) and no permissions.</summary>
        public AuthOutcome CreateDelegate(SessionToken token, string username, string displayName, string temporaryPassword, out Guid accountId)
        {
            accountId = Guid.Empty;
            var canonical = Usernames.Canonicalize(username);
            if (canonical == null) return AuthOutcome.Of(AuthResult.InvalidCredentials);
            var problem = PasswordPolicy.Check(temporaryPassword, canonical, out var pw);
            if (problem != PasswordProblem.None) return new AuthOutcome { Result = AuthResult.PasswordPolicy, PasswordProblem = problem };
            if (!KdfGate.Wait(0)) { Bytes.Wipe(pw); return AuthOutcome.Of(AuthResult.Busy); }
            try
            {
                var id = Guid.NewGuid();
                var envId = Guid.NewGuid();
                lock (_gate)
                {
                    var s = Demand(token, Permissions.AccountsManage);
                    if (AccountStore.ByUsername(s.Connection, canonical) != null) return AuthOutcome.Of(AuthResult.Failed);
                    var device = LoadDeviceSecrets(s.InstallId).FirstOrDefault();
                    if (device == null) return AuthOutcome.Of(AuthResult.DeviceUnavailable);
                    var path = s.Layout.AccountEnvelope(envId);
                    AtomicFile.Write(path, KeyEnvelopeV2.WrapWithPasswordAndDevice(s.Lmk, pw, device, new EnvelopeBinding(id, s.InstallId, envId, 1, EnvelopeBinding.HashUsername(canonical)), _options.Kdf));
                    Bytes.Wipe(device);
                    try
                    {
                        Run(token, Permissions.AccountsManage, (c, tx, actor) =>
                        {
                            AccountStore.Insert(c, tx, new AccountRecord
                            {
                                Id = id, Username = canonical, DisplayName = string.IsNullOrWhiteSpace(displayName) ? canonical : displayName.Trim(), Role = AccountRole.Delegate,
                                Status = AccountStatus.Active, EnvelopeId = envId, EnvelopeRevision = 1, MustChangePassword = true, AuthzVersion = 1, CreatedUtc = _clock.UtcNow,
                            }, actor);
                            s.Audit.Append(AuditKinds.AccountCreate, actor.ToString("D"), id.ToString("D"), "delegate", "no permissions", tx: tx);
                            return 0;
                        });
                    }
                    catch { try { File.Delete(path); } catch (IOException) { } throw; }
                }
                accountId = id;
                return AuthOutcome.Of(AuthResult.Success);
            }
            finally { Bytes.Wipe(pw); KdfGate.Release(); }
        }

        /// <summary>Owner resets a delegate's password to a temporary one (must change at next sign-in). Owners use recovery instead.</summary>
        public AuthOutcome ResetDelegatePassword(SessionToken token, Guid accountId, string temporaryPassword)
        {
            if (!KdfGate.Wait(0)) return AuthOutcome.Of(AuthResult.Busy);
            byte[] pw = null;
            try
            {
                lock (_gate)
                {
                    var s = Demand(token, Permissions.DelegatePasswordReset);
                    var acc = AccountStore.ById(s.Connection, accountId);
                    if (acc == null || acc.Status == AccountStatus.Deleted || acc.Role != AccountRole.Delegate) throw new UnauthorizedOperationException(Permissions.DelegatePasswordReset);
                    var problem = PasswordPolicy.Check(temporaryPassword, acc.Username, out pw);
                    if (problem != PasswordProblem.None) return new AuthOutcome { Result = AuthResult.PasswordPolicy, PasswordProblem = problem };
                    var device = LoadDeviceSecrets(s.InstallId).FirstOrDefault();
                    if (device == null) return AuthOutcome.Of(AuthResult.DeviceUnavailable);
                    ReplaceEnvelope(s, acc, pw, device, mustChange: true, AuditKinds.PasswordReset, s.Account.Id, recoveryKeyUsed: false);
                    Bytes.Wipe(device);
                }
                return AuthOutcome.Of(AuthResult.Success);
            }
            finally { Bytes.Wipe(pw); KdfGate.Release(); }
        }

        public void SetAccountStatus(SessionToken token, Guid accountId, AccountStatus status)
        {
            Run(token, Permissions.AccountsManage, (c, tx, actor) =>
            {
                var acc = AccountStore.ById(c, accountId, tx) ?? throw new UnauthorizedOperationException(Permissions.AccountsManage);
                if (acc.Status == AccountStatus.Deleted) throw new UnauthorizedOperationException(Permissions.AccountsManage);
                if (acc.IsActiveOwner && status != AccountStatus.Active && AccountStore.ActiveOwnerCount(c, tx) <= 1)
                    throw new LastOwnerException();
                // Re-enabling a disabled Owner record while another Owner is active would create a second active Owner.
                if (acc.Role == AccountRole.Owner && !acc.IsActiveOwner && status == AccountStatus.Active && AccountStore.ActiveOwnerCount(c, tx) >= 1)
                    throw new OwnershipTransferRequiredException();
                AccountStore.SetStatusRole(c, tx, acc.Id, status, acc.Role, _clock.UtcNow);
                if (status == AccountStatus.Deleted)
                {
                    AccountStore.SetEnvelope(c, tx, acc.Id, acc.EnvelopeRevision, null, acc.EnvelopeRevision + 1, false, _clock.UtcNow);
                    AccountStore.Exec(c, tx, "DELETE FROM account_permission WHERE account_id=$a;", ("$a", acc.Id.ToString("D")));
                }
                _session.Audit.Append(status == AccountStatus.Active ? AuditKinds.AccountEnable : status == AccountStatus.Disabled ? AuditKinds.AccountDisable : AuditKinds.AccountDelete,
                    actor.ToString("D"), acc.Id.ToString("D"), "success", tx: tx);
                if (status == AccountStatus.Deleted && acc.EnvelopeId.HasValue)
                    try { File.Delete(_session.Layout.AccountEnvelope(acc.EnvelopeId.Value)); } catch (IOException) { }
                return 0;
            });
        }

        public void SetRole(SessionToken token, Guid accountId, AccountRole role)
        {
            Run(token, Permissions.AccountsManage, (c, tx, actor) =>
            {
                var acc = AccountStore.ById(c, accountId, tx) ?? throw new UnauthorizedOperationException(Permissions.AccountsManage);
                if (acc.Status == AccountStatus.Deleted) throw new UnauthorizedOperationException(Permissions.AccountsManage);
                // Single Owner (owner decision O-MULTIOWNER, 2026-11-30): a role change never creates an Owner.
                // Ownership moves only through the dedicated transfer operation, which is deferred behind gate G-OWNER-TRANSFER.
                if (role == AccountRole.Owner && acc.Role != AccountRole.Owner) throw new OwnershipTransferRequiredException();
                if (acc.IsActiveOwner && role != AccountRole.Owner && AccountStore.ActiveOwnerCount(c, tx) <= 1) throw new LastOwnerException();
                if (acc.Role == role) return 0;
                AccountStore.SetStatusRole(c, tx, acc.Id, acc.Status, role, _clock.UtcNow);
                _session.Audit.Append(AuditKinds.PermissionChange, actor.ToString("D"), acc.Id.ToString("D"), "role " + role, tx: tx);
                return 0;
            });
        }

        public void SetPermissions(SessionToken token, Guid accountId, IEnumerable<string> permissions)
        {
            var set = permissions.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
            if (set.Any(p => !Permissions.IsGrantable(p))) throw new UnauthorizedOperationException(string.Join(",", set.Where(p => !Permissions.IsGrantable(p))));
            Run(token, Permissions.PermissionsAssign, (c, tx, actor) =>
            {
                var acc = AccountStore.ById(c, accountId, tx) ?? throw new UnauthorizedOperationException(Permissions.PermissionsAssign);
                if (acc.Role != AccountRole.Delegate || acc.Status == AccountStatus.Deleted || acc.Id == actor) throw new UnauthorizedOperationException(Permissions.PermissionsAssign);
                AccountStore.ReplacePermissions(c, tx, acc.Id, set, actor, _clock.UtcNow);
                _session.Audit.Append(AuditKinds.PermissionChange, actor.ToString("D"), acc.Id.ToString("D"), "success", string.Join(",", set), tx: tx);
                return 0;
            });
        }

        public IReadOnlyList<AuditEvent> ReadAudit(SessionToken token, int limit)
        {
            lock (_gate) return Demand(token, Permissions.AuditView).Audit.Read(limit);
        }

        public AuditVerification VerifyAudit(SessionToken token)
        {
            lock (_gate) return Demand(token, Permissions.AuditView).Audit.Verify();
        }
    }

    /// <summary>
    /// The operation would create a second active Owner. Ownership transfer is a dedicated, authenticated,
    /// crash-safe operation (RECOVERY-POLICY.md §7, gate G-OWNER-TRANSFER); it is not available in Phase 2.
    /// </summary>
    public sealed class OwnershipTransferRequiredException : Exception
    {
        public OwnershipTransferRequiredException() : base("An installation has exactly one active owner. Ownership transfer is a separate operation that is not available yet.") { }
    }

    public sealed class LastOwnerException : Exception
    {
        public LastOwnerException() : base("The last active owner cannot be disabled, deleted or demoted.") { }
    }
}
