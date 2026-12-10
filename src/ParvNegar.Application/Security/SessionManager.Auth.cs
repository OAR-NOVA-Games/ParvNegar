using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.Data.Sqlite;
using ParvNegar.Licensing;
using ParvNegar.Security;
using ParvNegar.Storage;

namespace ParvNegar.Application.Security
{
    public sealed partial class SessionManager
    {
        // ------------------------------------------------------------------ login

        /// <summary>
        /// Normal unlock: valid license + canonical username + password + this installation's device secret
        /// → authenticated PNKE v2 envelope → LMK → encrypted DB → active account whose envelope id and
        /// revision equal the envelope's authenticated binding. Anything else is a generic failure.
        /// </summary>
        public AuthOutcome Login(string username, string password)
        {
            lock (_gate)
            {
                if (_session != null) return AuthOutcome.Of(AuthResult.WrongState);
                if (!LicenseAllowsSignIn()) return AuthOutcome.Of(AuthResult.LicenseInvalid);
                if (!_paths.IsInitialized) return AuthOutcome.Of(AuthResult.NotInitialized);
            }
            var canonical = Usernames.Canonicalize(username);
            var key = ThrottleKey(canonical ?? username ?? "");
            var wait = _throttle.RemainingWait(key);
            if (wait > TimeSpan.Zero)
            {
                _journal.Append(AuditKinds.LoginThrottled, key.Substring(2, 12), "wait " + (int)wait.TotalSeconds + "s");
                return new AuthOutcome { Result = AuthResult.Throttled, RetryAfter = wait };
            }
            if (!KdfGate.Wait(0)) return AuthOutcome.Of(AuthResult.Busy);
            var pw = PasswordPolicy.LoginBytes(password);
            try
            {
                var res = GenerationResolver.Resolve(_paths, _guard);
                if (!res.Ok) { _journal.Append(AuditKinds.SecurityFailure, "generation", res.Problem.ToString()); Refresh(); return AuthOutcome.Of(AuthResult.GenerationInvalid); }
                var marker = res.Marker;
                var devices = LoadDeviceSecrets(marker.InstallId);
                if (devices.Count == 0) { Refresh(); return AuthOutcome.Of(AuthResult.DeviceUnavailable); }
                Session session = null;
                AuthResult failure = AuthResult.InvalidCredentials;
                var candidates = canonical == null ? new List<(string path, EnvelopeBinding binding, byte[] bytes)>() : AccountEnvelopeCandidates(res.Layout, EnvelopeBinding.HashUsername(canonical)).ToList();
                if (candidates.Count == 0 || pw == null)
                {
                    BurnKdf(); // same cost for unknown usernames
                }
                foreach (var cand in candidates)
                {
                    if (pw == null) break;
                    foreach (var device in devices)
                    {
                        LocalMasterKey lmk;
                        EnvelopeBinding binding;
                        try { lmk = KeyEnvelopeV2.UnwrapWithPasswordAndDevice(cand.bytes, pw, device, marker.InstallId, out binding); }
                        catch (AuthenticationFailedException) { continue; }
                        catch (MalformedDataException) { continue; }
                        var r = OpenAndValidate(lmk, binding, canonical, res, out session);
                        if (r == AuthResult.Success) { PromotePendingDevice(device); break; }
                        failure = r;
                    }
                    if (session != null) break;
                }
                foreach (var d in devices) Bytes.Wipe(d);

                if (session == null)
                {
                    if (failure == AuthResult.OwnerInvariantViolation || failure == AuthResult.GenerationInvalid || failure == AuthResult.GenerationAmbiguous || failure == AuthResult.MaintenanceInProgress)
                    {
                        _journal.Append(AuditKinds.LoginFailure, key.Substring(2, 12), failure.ToString());
                        return AuthOutcome.Of(failure);
                    }
                    if (failure != AuthResult.AccountDisabled) _throttle.RecordFailure(key);
                    _journal.Append(AuditKinds.LoginFailure, key.Substring(2, 12), failure.ToString());
                    return AuthOutcome.Of(failure == AuthResult.AccountDisabled ? AuthResult.AccountDisabled : AuthResult.InvalidCredentials);
                }
                _throttle.RecordSuccess(key);
                AuthResult finish;
                lock (_gate)
                {
                    StartSession(session);
                    finish = FinishSignIn(session, res);
                    if (finish == AuthResult.Success || finish == AuthResult.InterruptedOperationRolledBack)
                        Audit(AuditKinds.LoginSuccess, session.Account.Id.ToString("D"), session.Account.Id.ToString("D"), "success", "mode " + session.Mode);
                    else EndSession(LockReason.Explicit, raise: false);
                    _state = ComputeState();
                }
                if (finish == AuthResult.LicenseInvalid) Refresh();
                RaiseChanged();
                return AuthOutcome.Of(finish);
            }
            finally { Bytes.Wipe(pw); KdfGate.Release(); }
        }

        /// <summary>
        /// Checks the authoritative account record and the selected key generation. Rejects swapped, stale, disabled,
        /// deleted and transplanted envelopes, a database that disagrees with the marker or the witness (§18.1), and an
        /// installation without exactly one active Owner. License, rollback and maintenance rules run afterwards
        /// (<see cref="FinishSignIn"/>).
        /// </summary>
        private AuthResult OpenAndValidate(LocalMasterKey lmk, EnvelopeBinding binding, string canonical, GenerationResolution res, out Session session)
        {
            session = null;
            SqliteConnection c = null;
            var installId = res.Marker.InstallId;
            try
            {
                c = EncryptedDatabase.Open(res.Layout.Database, lmk.DatabaseKey());
                MigrateSecuritySchema(c);
                var info = AccountStore.Installation(c);
                var acc = AccountStore.ById(c, binding.AccountId);
                bool consistent = info != null && info.InstallId == installId && acc != null
                    && string.Equals(acc.Username, canonical, StringComparison.Ordinal)
                    && Bytes.FixedTimeEquals(EnvelopeBinding.HashUsername(acc.Username), binding.UsernameHash)
                    && acc.EnvelopeId == binding.EnvelopeId && acc.EnvelopeRevision == binding.Revision;
                if (!consistent || acc.Status == AccountStatus.Deleted)
                {
                    FailureAudit(c, lmk, res, AuditKinds.SecurityFailure, binding.AccountId.ToString("D"), "envelope-rejected",
                        acc == null ? "unknown account" : acc.EnvelopeRevision != binding.Revision ? "stale revision " + binding.Revision + " (current " + acc.EnvelopeRevision + ")" : "binding mismatch");
                    c.Dispose(); lmk.Dispose();
                    return AuthResult.InvalidCredentials;
                }
                var generationCheck = VerifySelectedGeneration(c, res);
                if (generationCheck != null)
                {
                    _journal.Append(AuditKinds.SecurityFailure, "generation", generationCheck);
                    c.Dispose(); lmk.Dispose();
                    return AuthResult.GenerationInvalid;
                }
                // Single Owner invariant (O-MULTIOWNER): an installation with zero or several active Owners is
                // inconsistent. Nobody signs in; no Owner is chosen, demoted or deleted automatically.
                var activeOwners = AccountStore.ActiveOwnerCount(c, null);
                if (activeOwners != 1)
                {
                    FailureAudit(c, lmk, res, AuditKinds.SecurityFailure, acc.Id.ToString("D"), "owner-invariant", "active owners: " + activeOwners);
                    c.Dispose(); lmk.Dispose();
                    return AuthResult.OwnerInvariantViolation;
                }
                if (acc.Status == AccountStatus.Disabled)
                {
                    FailureAudit(c, lmk, res, AuditKinds.LoginFailure, acc.Id.ToString("D"), "disabled", null);
                    c.Dispose(); lmk.Dispose();
                    return AuthResult.AccountDisabled;
                }
                // A delegate never enters a generation that a rotation or transfer has frozen or not yet finished.
                if (!acc.IsActiveOwner && OperationPending(c, res.Marker.GenerationId))
                {
                    FailureAudit(c, lmk, res, AuditKinds.LoginFailure, acc.Id.ToString("D"), "maintenance", null);
                    c.Dispose(); lmk.Dispose();
                    return AuthResult.MaintenanceInProgress;
                }
                session = new Session(c, lmk, acc, installId, _clock) { Layout = res.Layout, RecoveryKeyPendingConfirmation = acc.Role == AccountRole.Owner && !info.RecoveryConfirmed };
                return AuthResult.Success;
            }
            catch (Exception ex) when (ex is DatabaseKeyException || ex is SqliteException || ex is MigrationException || ex is StorageSecurityException)
            {
                c?.Dispose(); lmk.Dispose();
                return AuthResult.Failed;
            }
        }

        private void BurnKdf()
        {
            var b = Argon2id.Derive(new byte[] { 0 }, new byte[16], _options.Kdf, 32);
            Bytes.Wipe(b);
        }

        private void StartSession(Session s)
        {
            Interlocked.Exchange(ref _lastActivity, _clock.MonotonicMilliseconds);
            Interlocked.Exchange(ref _lockRequested, 0);
            _generation++;
            DiscardAmbiguous();
            Volatile.Write(ref _session, s);
        }

        private void ImportJournal()
        {
            if (_session.Frozen) return; // a frozen generation is not written; the journal waits for the next session
            var records = _journal.ReadAll(out bool intact);
            foreach (var r in records)
                _session.Audit.Append(r.Kind, null, r.Subject, r.Outcome, r.Verified ? "pre-unlock journal" : "pre-unlock journal (integrity NOT verified)", "pre-unlock", r.Utc == DateTime.MinValue ? (DateTime?)null : r.Utc);
            if (!intact) _session.Audit.Append(AuditKinds.SecurityFailure, null, "pre-unlock-journal", "chain-broken");
            _journal.Clear();
        }

        private void CleanupOrphanEnvelopes()
        {
            var referenced = new HashSet<Guid>(AccountStore.All(_session.Connection).Where(a => a.EnvelopeId.HasValue).Select(a => a.EnvelopeId.Value));
            foreach (var f in Directory.GetFiles(_session.Layout.AccountsDir, "*.pnke"))
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(f), "D", out var id) && !referenced.Contains(id))
                    try { File.Delete(f); } catch (IOException) { }
            var info = AccountStore.Installation(_session.Connection);
            foreach (var f in Directory.GetFiles(_session.Layout.RecoveryDir, "*.pnke"))
                if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(f), "D", out var id) && id != info.RecoveryEnvelopeId)
                    try { File.Delete(f); } catch (IOException) { }
        }

        private void PromotePendingDevice(byte[] usedDevice)
        {
            var pending = _paths.Installed.DeviceSecretFile + ".new";
            if (!File.Exists(pending)) return;
            try
            {
                var marker = InstallationMarker.Read(_paths.MarkerFile);
                var p = DeviceSecret.LoadFile(pending, marker.InstallId, _dpapi);
                bool usedPending = Bytes.FixedTimeEquals(p, usedDevice);
                Bytes.Wipe(p);
                if (usedPending) File.Copy(pending, _paths.Installed.DeviceSecretFile, true);
                File.Delete(pending);
            }
            catch (Exception ex) when (ex is IOException || ex is System.Security.Cryptography.CryptographicException) { }
        }

        // ------------------------------------------------------------------ lock, inactivity, logout

        /// <summary>Meaningful interaction inside the application (keyboard or mouse input in a ParvNegar window).</summary>
        public void Touch()
        {
            // Late input never revives an expired session: once the timeout has elapsed, only a lock follows.
            if (Volatile.Read(ref _session) != null && !InactivityElapsed()) Interlocked.Exchange(ref _lastActivity, _clock.MonotonicMilliseconds);
        }

        /// <summary>
        /// Called by a timer to lock promptly. The timeout is also enforced at the authorization boundary:
        /// <see cref="Demand"/> refuses any protected operation once the timeout has elapsed, even if this timer
        /// never ran (UI thread blocked, timer suspended).
        /// </summary>
        public bool CheckInactivity()
        {
            if (!InactivityElapsed()) return false;
            Lock(LockReason.Inactivity);
            return true;
        }

        private bool InactivityElapsed()
        {
            var s = Volatile.Read(ref _session);
            return s != null && _clock.MonotonicMilliseconds - Interlocked.Read(ref _lastActivity) >= (long)_options.InactivityTimeout.TotalMilliseconds;
        }

        /// <summary>
        /// Non-blocking lock for Windows event handlers (SESSION-SECURITY.md §5). It immediately (1) marks the
        /// session as locking, so every new or queued protected operation is refused and a running one cannot
        /// commit, and (2) cancels the session's cancellation token. It then completes the lock (database closed,
        /// keys wiped) within <paramref name="wait"/> if no protected operation is running, otherwise on a worker
        /// thread as soon as that operation has rolled back. It never waits longer than <paramref name="wait"/>.
        /// </summary>
        public bool RequestLock(LockReason reason, TimeSpan wait)
        {
            BeginLock();
            bool taken = false, had = false;
            try
            {
                Monitor.TryEnter(_gate, wait, ref taken);
                if (taken) had = CompleteLock(reason);
            }
            finally { if (taken) Monitor.Exit(_gate); }
            if (taken) { RaiseLocked(had, reason); return true; }
            ThreadPool.QueueUserWorkItem(_ => Lock(reason));
            return false;
        }

        public void Lock(LockReason reason)
        {
            BeginLock();
            bool had;
            lock (_gate) had = CompleteLock(reason);
            RaiseLocked(had, reason);
        }

        private void RaiseLocked(bool had, LockReason reason)
        {
            if (had) Locked?.Invoke(this, reason);
            RaiseChanged();
        }

        private void BeginLock()
        {
            var s = Volatile.Read(ref _session);
            if (s == null) return;
            Interlocked.Exchange(ref _lockRequested, 1);
            try { s.Cancellation.Cancel(); } catch (ObjectDisposedException) { } catch (AggregateException) { }
        }

        /// <summary>Caller holds <see cref="_gate"/>; the caller raises the events after releasing it.</summary>
        private bool CompleteLock(LockReason reason)
        {
            bool had = _session != null;
            // A lock also invalidates a validated, unconfirmed ambiguous-generation completion (ADR-P3A-05).
            _lockEpoch++;
            DiscardAmbiguous();
            EndSession(reason, raise: false);
            _state = ComputeState();
            return had;
        }

        private void EndSession(LockReason reason, bool raise)
        {
            var s = _session;
            Interlocked.Exchange(ref _lockRequested, 0);
            if (s == null) return;
            CloseCorrection(s, reason == LockReason.Logout ? "logout" : "lock");
            if (s.Frozen || s.Connection == null) _journal.Append(reason == LockReason.Logout ? AuditKinds.Logout : AuditKinds.SessionLock, s.Account.Id.ToString("D"), reason.ToString());
            else
                try { s.Audit.Append(reason == LockReason.Logout ? AuditKinds.Logout : AuditKinds.SessionLock, s.Account.Id.ToString("D"), null, reason.ToString()); }
                catch (Exception ex) when (ex is SqliteException || ex is InvalidOperationException) { }
            AbandonRotation(s);
            _generation++;          // invalidates every outstanding token
            Volatile.Write(ref _session, null);
            DiscardPendingRecoveryEnvelope(s);
            s.Dispose();            // closes the database, wipes the LMK and the audit key, cancels background work
        }

        /// <summary>The session's cancellation token: cancelled the moment a lock is requested.</summary>
        public CancellationToken SessionCancellation(SessionToken token)
        {
            lock (_gate) return Demand(token, null).Cancellation.Token;
        }

        // ------------------------------------------------------------------ protected operations and authorization

        /// <summary>
        /// Runs a protected operation for the session that issued <paramref name="token"/>. Authorization is
        /// evaluated against the database inside the same transaction and the transaction commits only if the
        /// session is still the same one, no lock was requested meanwhile and the inactivity timeout has not
        /// elapsed. Policy: an operation that is running when a lock is requested is rolled back, never
        /// committed; queued operations fail with <see cref="SessionExpiredException"/>.
        /// </summary>
        public T Run<T>(SessionToken token, string permission, Func<SqliteConnection, SqliteTransaction, Guid, T> work)
        {
            lock (_gate)
            {
                var s = Demand(token, permission);
                using (var tx = s.Connection.BeginTransaction(deferred: false))
                {
                    Demand(token, permission, tx);
                    var result = work(s.Connection, tx, s.Account.Id);
                    if (token.Generation != _generation || _session != s || Volatile.Read(ref _lockRequested) != 0
                        || s.Cancellation.IsCancellationRequested || InactivityElapsed())
                        throw new SessionExpiredException(); // disposing the transaction rolls it back
                    tx.Commit();
                    Interlocked.Exchange(ref _lastActivity, _clock.MonotonicMilliseconds);
                    return result;
                }
            }
        }

        public bool IsAuthorized(SessionToken token, string permission)
        {
            lock (_gate)
            {
                try { Demand(token, permission); return true; }
                catch (UnauthorizedOperationException) { return false; }
                catch (SessionExpiredException) { return false; }
            }
        }

        public IReadOnlyCollection<string> EffectivePermissions()
        {
            lock (_gate)
            {
                if (_session == null) return new string[0];
                var acc = AccountStore.ById(_session.Connection, _session.Account.Id);
                if (acc == null || acc.Status != AccountStatus.Active) return new string[0];
                if (acc.Role == AccountRole.Owner) return Permissions.Grantable.Concat(Permissions.OwnerOnly).ToArray();
                return AccountStore.Permissions(_session.Connection, acc.Id).Where(Permissions.IsGrantable).ToArray();
            }
        }

        private Session Demand(SessionToken token, string permission, SqliteTransaction tx = null)
        {
            var s = _session;
            if (token == null || s == null || token.Generation != _generation || token.AccountId != s.Account.Id) throw new SessionExpiredException();
            if (Volatile.Read(ref _lockRequested) != 0) throw new SessionExpiredException();
            if (InactivityElapsed())
            {
                // The 15-minute limit holds at the authorization boundary, independent of the UI timer.
                ThreadPoolLock(LockReason.Inactivity);
                throw new SessionExpiredException();
            }
            var acc = AccountStore.ById(s.Connection, s.Account.Id, tx);
            if (acc == null || acc.Status != AccountStatus.Active || acc.EnvelopeId != s.Account.EnvelopeId)
            {
                // Disabled, deleted or reset while signed in: end the session.
                ThreadPoolLock(LockReason.AccountChanged);
                throw new SessionExpiredException();
            }
            s.Account = acc;
            if (permission == null) return s;
            // Restricted states never run business work (§18.3, §18.8): only their dedicated operations are available.
            if (s.Mode != SessionMode.Normal || s.Rotation != null || s.Frozen) throw new UnauthorizedOperationException(permission);
            if (acc.MustChangePassword || s.RecoveryKeyPendingConfirmation) throw new UnauthorizedOperationException(permission);
            if (acc.Role == AccountRole.Owner) return s;
            if (Permissions.IsOwnerOnly(permission) || !Permissions.IsGrantable(permission)) throw new UnauthorizedOperationException(permission);
            if (!AccountStore.Permissions(s.Connection, acc.Id, tx).Contains(permission)) throw new UnauthorizedOperationException(permission);
            return s;
        }

        /// <summary>Lock from inside the gate (authorization boundary): events are raised on a worker thread.</summary>
        private void ThreadPoolLock(LockReason reason)
        {
            bool had = CompleteLock(reason);
            ThreadPool.QueueUserWorkItem(_ => RaiseLocked(had, reason));
        }

        // ------------------------------------------------------------------ own password change

        public AuthOutcome ChangePassword(string currentPassword, string newPassword)
        {
            Session s;
            lock (_gate) { s = _session; if (s == null) return AuthOutcome.Of(AuthResult.WrongState); }
            var problem = PasswordPolicy.Check(newPassword, s.Account.Username, out var newPw);
            if (problem != PasswordProblem.None) return new AuthOutcome { Result = AuthResult.PasswordPolicy, PasswordProblem = problem };
            var key = ThrottleKey(s.Account.Username);
            var wait = _throttle.RemainingWait(key);
            if (wait > TimeSpan.Zero) { Bytes.Wipe(newPw); return new AuthOutcome { Result = AuthResult.Throttled, RetryAfter = wait }; }
            if (!KdfGate.Wait(0)) { Bytes.Wipe(newPw); return AuthOutcome.Of(AuthResult.Busy); }
            var cur = PasswordPolicy.LoginBytes(currentPassword);
            try
            {
                lock (_gate)
                {
                    if (_session != s) return AuthOutcome.Of(AuthResult.WrongState);
                    var acc = AccountStore.ById(s.Connection, s.Account.Id);
                    var devices = LoadDeviceSecrets(s.InstallId);
                    if (devices.Count == 0) return AuthOutcome.Of(AuthResult.DeviceUnavailable);
                    // Re-authenticate with the current password against the current envelope.
                    bool verified = false;
                    byte[] device = null;
                    if (cur != null && acc.EnvelopeId.HasValue && File.Exists(s.Layout.AccountEnvelope(acc.EnvelopeId.Value)))
                    {
                        var env = File.ReadAllBytes(s.Layout.AccountEnvelope(acc.EnvelopeId.Value));
                        foreach (var d in devices)
                        {
                            try { using (KeyEnvelopeV2.UnwrapWithPasswordAndDevice(env, cur, d, s.InstallId, out var b)) verified = b.Revision == acc.EnvelopeRevision; }
                            catch (AuthenticationFailedException) { continue; }
                            if (verified) { device = d; break; }
                        }
                    }
                    if (!verified)
                    {
                        _throttle.RecordFailure(key);
                        s.Audit.Append(AuditKinds.PasswordChange, acc.Id.ToString("D"), acc.Id.ToString("D"), "wrong-current-password");
                        return AuthOutcome.Of(AuthResult.InvalidCredentials);
                    }
                    _throttle.RecordSuccess(key);
                    ReplaceEnvelope(s, acc, newPw, device, mustChange: false, AuditKinds.PasswordChange, acc.Id, recoveryKeyUsed: false);
                    foreach (var d in devices) Bytes.Wipe(d);
                    s.Account = AccountStore.ById(s.Connection, acc.Id);
                    _state = ComputeState();
                }
                RaiseChanged();
                return AuthOutcome.Of(AuthResult.Success);
            }
            finally { Bytes.Wipe(cur); Bytes.Wipe(newPw); KdfGate.Release(); }
        }

        /// <summary>
        /// Crash-safe envelope replacement: (1) write the new envelope file, (2) one DB transaction moves the
        /// account to the new envelope id and revision (optimistic check on the old revision) and appends the
        /// audit event, (3) delete the old file. A crash before (2) leaves an orphan that the next sign-in
        /// removes; a crash after (2) leaves a stale envelope that the revision check rejects.
        /// With <paramref name="recoveryKeyUsed"/> the same transaction marks the recovery key as used
        /// (recovery_confirmed = 0): the key stays valid, but the next owner sign-in must establish a new one.
        /// </summary>
        private void ReplaceEnvelope(Session s, AccountRecord acc, byte[] newPw, byte[] device, bool mustChange, string auditKind, Guid actor, bool recoveryKeyUsed)
        {
            var newId = Guid.NewGuid();
            var newRev = acc.EnvelopeRevision + 1;
            var path = s.Layout.AccountEnvelope(newId);
            AtomicFile.Write(path, KeyEnvelopeV2.WrapWithPasswordAndDevice(s.Lmk, newPw, device,
                new EnvelopeBinding(acc.Id, s.InstallId, newId, (uint)newRev, EnvelopeBinding.HashUsername(acc.Username)), _options.Kdf));
            try
            {
                FaultPoints.Hit(FaultPoints.EnvelopeAfterNewFile);
                using (var tx = s.Connection.BeginTransaction(deferred: false))
                {
                    if (!AccountStore.SetEnvelope(s.Connection, tx, acc.Id, acc.EnvelopeRevision, newId, newRev, mustChange, _clock.UtcNow))
                        throw new InvalidOperationException("Account changed concurrently.");
                    if (recoveryKeyUsed) AccountStore.Exec(s.Connection, tx, "UPDATE installation_info SET recovery_confirmed=0 WHERE id=1;");
                    s.Audit.Append(auditKind, actor.ToString("D"), acc.Id.ToString("D"), "success", "revision " + newRev, tx: tx);
                    tx.Commit();
                }
            }
            catch { try { File.Delete(path); } catch (IOException) { } throw; }
            FaultPoints.Hit(FaultPoints.EnvelopeAfterCommit);
            if (acc.EnvelopeId.HasValue) try { File.Delete(s.Layout.AccountEnvelope(acc.EnvelopeId.Value)); } catch (IOException) { }
            FaultPoints.Hit(FaultPoints.EnvelopeAfterOldRemoved);
        }

        // ------------------------------------------------------------------ recovery key confirmation and rotation

        /// <summary>
        /// The owner confirms that the recovery key shown last was stored, by re-typing its last group. The
        /// expected group is held by the session, never supplied by the UI. Only this step makes a new key
        /// authoritative: one transaction moves installation_info to the pending envelope and sets
        /// recovery_confirmed = 1; the previous recovery envelope is deleted afterwards (RECOVERY-POLICY.md §4).
        /// </summary>
        public bool ConfirmRecoveryKeySaved(string lastGroupTyped)
        {
            lock (_gate)
            {
                var s = _session;
                var pending = s?.PendingRecovery;
                if (s == null || !s.RecoveryKeyPendingConfirmation || pending == null) return false;
                var typed = Encoding.ASCII.GetBytes((lastGroupTyped ?? "").Trim().ToUpperInvariant());
                if (!Bytes.FixedTimeEquals(typed, Encoding.ASCII.GetBytes(pending.LastGroup))) return false;
                var info = AccountStore.Installation(s.Connection);
                Guid? previous = null;
                FaultPoints.Hit(FaultPoints.RecoveryKeyBeforeConfirmCommit);
                using (var tx = s.Connection.BeginTransaction(deferred: false))
                {
                    if (pending.AlreadyActive)
                    {
                        if (AccountStore.Exec(s.Connection, tx, "UPDATE installation_info SET recovery_confirmed=1 WHERE id=1 AND recovery_envelope_id=$e;",
                            ("$e", pending.EnvelopeId.ToString("D"))) != 1) return false;
                    }
                    else
                    {
                        if (!File.Exists(s.Layout.RecoveryEnvelope(pending.EnvelopeId))) return false;
                        if (AccountStore.Exec(s.Connection, tx, "UPDATE installation_info SET recovery_envelope_id=$e, recovery_revision=$r, recovery_confirmed=1 WHERE id=1 AND recovery_revision=$old;",
                            ("$e", pending.EnvelopeId.ToString("D")), ("$r", pending.Revision), ("$old", pending.Revision - 1)) != 1) return false;
                        previous = info.RecoveryEnvelopeId;
                    }
                    s.Audit.Append(AuditKinds.RecoveryKeyConfirmed, s.Account.Id.ToString("D"), null, "confirmed", "recovery revision " + pending.Revision, tx: tx);
                    tx.Commit();
                }
                FaultPoints.Hit(FaultPoints.RecoveryKeyAfterConfirmCommit);
                if (previous.HasValue) try { File.Delete(s.Layout.RecoveryEnvelope(previous.Value)); } catch (IOException) { }
                FaultPoints.Hit(FaultPoints.RecoveryKeyAfterOldRemoved);
                s.PendingRecovery = null;
                s.RecoveryKeyPendingConfirmation = false;
                _state = ComputeState();
            }
            RaiseChanged();
            return true;
        }

        /// <summary>
        /// Owner-only: generates a new recovery key and returns it once. The new key is pending: the current key
        /// stays valid until the owner confirms the new one (<see cref="ConfirmRecoveryKeySaved"/>), so an
        /// interruption can never leave the installation without a working recovery key. Protected work is
        /// refused until the confirmation. Also used when an owner signs in while recovery_confirmed = 0.
        /// </summary>
        public AuthOutcome RotateRecoveryKey(SessionToken token)
        {
            string code;
            lock (_gate)
            {
                var s = Demand(token, null);
                if (s.Account.Role != AccountRole.Owner || s.Account.MustChangePassword) throw new UnauthorizedOperationException(Permissions.RecoveryManage);
                code = IssuePendingRecoveryKey(s);
                s.RecoveryKeyPendingConfirmation = true;
                _state = ComputeState();
            }
            FaultPoints.Hit(FaultPoints.RecoveryKeyBeforePresentation);
            RaiseChanged();
            return new AuthOutcome { Result = AuthResult.Success, RecoveryKeyCode = code };
        }

        /// <summary>Writes a pending recovery envelope (not referenced by the database) and returns its code.</summary>
        private string IssuePendingRecoveryKey(Session s)
        {
            DiscardPendingRecoveryEnvelope(s);
            var info = AccountStore.Installation(s.Connection);
            var rk = CryptoRandom.Bytes(32);
            try
            {
                var newId = Guid.NewGuid();
                var rev = info.RecoveryRevision + 1;
                AtomicFile.Write(s.Layout.RecoveryEnvelope(newId), KeyEnvelopeV2.WrapWithRecoveryKey(s.Lmk, rk, s.InstallId, newId, (uint)rev));
                FaultPoints.Hit(FaultPoints.RecoveryKeyAfterPendingEnvelope);
                var code = TypedCode.Encode(rk, TypedCode.RecoveryKeyPurpose);
                s.PendingRecovery = new PendingRecoveryKey(newId, rev, LastGroup(code), alreadyActive: false);
                s.Audit.Append(AuditKinds.RecoveryKeyRotate, s.Account.Id.ToString("D"), null, "pending", "recovery revision " + rev + " awaits confirmation");
                return code;
            }
            finally { Bytes.Wipe(rk); }
        }

        /// <summary>Deletes an unconfirmed pending recovery envelope. The active (or setup) key is never touched.</summary>
        private void DiscardPendingRecoveryEnvelope(Session s)
        {
            var p = s.PendingRecovery;
            s.PendingRecovery = null;
            if (p == null || p.AlreadyActive) return;
            try { File.Delete(s.Layout.RecoveryEnvelope(p.EnvelopeId)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private static string LastGroup(string code) => code.Split('-').Last();
    }
}
