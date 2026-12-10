using System;
using System.Collections.Generic;
using System.Globalization;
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
    public enum SecurityIntent { Rotation, Transfer, YearCorrection }

    /// <summary>Opaque, single-use proof of a recent Owner re-authentication (D-3A-08). Never persisted.</summary>
    public sealed class SecurityTicket
    {
        internal SecurityTicket(Guid id) { Id = id; }
        internal Guid Id { get; }
    }

    public enum RotationStage { Preparing, CopyingDatabase, Rekeying, Verifying, WritingEnvelopes, AwaitingConfirmation, Committing, Done }

    public enum RotationResult
    {
        Success, InvalidTicket, Unauthorized, WrongState, LicenseInvalid, Busy, InsufficientSpace, IoFailure, AuditBroken,
        Cancelled, PasswordPolicy, InvalidRecipient, InvalidCredentials, Throttled, WrongCode, RolledBack, CommitUncertain, DeviceUnavailable,
        /// <summary>The marker commit is durable, but P8 (post-commit verification record) did not finish: neither rolled back nor complete; the next Owner sign-in finishes it.</summary>
        CommittedPendingMaintenance,
    }

    public sealed class RotationOutcome
    {
        public RotationResult Result { get; internal set; }
        /// <summary>The new recovery key, shown once (only after a successful preparation).</summary>
        public string RecoveryKeyCode { get; internal set; }
        public PasswordProblem PasswordProblem { get; internal set; }
        public TimeSpan RetryAfter { get; internal set; }
        public bool Ok => Result == RotationResult.Success;
        internal static RotationOutcome Of(RotationResult r) => new RotationOutcome { Result = r };
    }

    /// <summary>Recipient of an ownership transfer: an existing active delegate (proves the current password) or a new account.</summary>
    public sealed class TransferRecipient
    {
        public Guid? ExistingAccountId { get; set; }
        public string NewUsername { get; set; }
        public string NewDisplayName { get; set; }
        /// <summary>Existing delegate only: the recipient's current password (D-3A-07).</summary>
        public string CurrentPassword { get; set; }
        public string NewPassword { get; set; }
    }

    internal sealed class ReauthTicket
    {
        public Guid Id; public long SessionGeneration; public Guid AccountId; public Guid InstallId; public SecurityIntent Intent; public long IssuedMono; public byte[] Password;
        public void Wipe() { Bytes.Wipe(Password); Password = null; }
    }

    /// <summary>In-memory state of one running rotation or transfer (PHASE-03A-DESIGN §4.2, §18.3-§18.4).</summary>
    internal sealed class RotationOperation
    {
        public Guid OpId; public string Kind; public long SessionGeneration;
        public GenerationLayout Source; public GenerationLayout Staging; public GenerationLayout Final;
        public LocalMasterKey NewLmk; public byte[] OldDatabaseKey;
        public Guid NewOwnerId; public Guid? RecipientId; public Guid OutgoingOwnerId;
        public string LastGroup;
        public string SourceDigest;
        public bool Prepared, Admitted, Abandoned, Running;
        public readonly object Sync = new object();

        public void Wipe()
        {
            NewLmk?.Dispose(); NewLmk = null;
            Bytes.Wipe(OldDatabaseKey); OldDatabaseKey = null;
        }
    }

    public sealed partial class SessionManager
    {
        public static readonly TimeSpan ReauthenticationWindow = TimeSpan.FromMinutes(2);

        // ------------------------------------------------------------------ re-authentication (D-3A-08)

        /// <summary>
        /// The signed-in Owner proves the current password again (password + device against the current envelope,
        /// throttled like sign-in). The ticket is bound to this session, installation, account and intent and must be
        /// used within <see cref="ReauthenticationWindow"/> (monotonic clock). It is single use and never persisted.
        /// </summary>
        public AuthOutcome Reauthenticate(SessionToken token, string password, SecurityIntent intent, out SecurityTicket ticket)
        {
            ticket = null;
            Session s;
            lock (_gate)
            {
                s = Demand(token, null);
                if (!s.Account.IsActiveOwner || s.Mode != SessionMode.Normal || s.Rotation != null || s.Account.MustChangePassword || s.RecoveryKeyPendingConfirmation)
                    return AuthOutcome.Of(AuthResult.WrongState);
            }
            var key = ThrottleKey(s.Account.Username);
            var wait = _throttle.RemainingWait(key);
            if (wait > TimeSpan.Zero) return new AuthOutcome { Result = AuthResult.Throttled, RetryAfter = wait };
            if (!KdfGate.Wait(0)) return AuthOutcome.Of(AuthResult.Busy);
            var pw = PasswordPolicy.LoginBytes(password);
            try
            {
                lock (_gate)
                {
                    if (_session != s || token.Generation != _generation) return AuthOutcome.Of(AuthResult.WrongState);
                    if (!VerifyAccountPassword(s, s.Account, pw))
                    {
                        _throttle.RecordFailure(key);
                        s.Audit.Append(AuditKinds.LoginFailure, s.Account.Id.ToString("D"), s.Account.Id.ToString("D"), "reauthentication-failed", intent.ToString());
                        return AuthOutcome.Of(AuthResult.InvalidCredentials);
                    }
                    _throttle.RecordSuccess(key);
                    s.Ticket?.Wipe();
                    var t = new ReauthTicket
                    {
                        Id = Guid.NewGuid(), SessionGeneration = _generation, AccountId = s.Account.Id, InstallId = s.InstallId, Intent = intent,
                        IssuedMono = _clock.MonotonicMilliseconds, Password = (byte[])pw.Clone(),
                    };
                    s.Ticket = t;
                    ticket = new SecurityTicket(t.Id);
                    return AuthOutcome.Of(AuthResult.Success);
                }
            }
            finally { Bytes.Wipe(pw); KdfGate.Release(); }
        }

        /// <summary>Unwraps the account's current envelope in the session's generation with the given password and any loadable device secret.</summary>
        private bool VerifyAccountPassword(Session s, AccountRecord acc, byte[] pw)
        {
            if (pw == null || !acc.EnvelopeId.HasValue) return false;
            var path = s.Layout.AccountEnvelope(acc.EnvelopeId.Value);
            if (!File.Exists(path)) return false;
            var env = File.ReadAllBytes(path);
            var devices = LoadDeviceSecrets(s.InstallId);
            try
            {
                foreach (var d in devices)
                {
                    try
                    {
                        using (KeyEnvelopeV2.UnwrapWithPasswordAndDevice(env, pw, d, s.InstallId, out var b))
                            if (b.AccountId == acc.Id && b.EnvelopeId == acc.EnvelopeId && b.Revision == acc.EnvelopeRevision
                                && Bytes.FixedTimeEquals(b.UsernameHash, EnvelopeBinding.HashUsername(acc.Username))) return true;
                    }
                    catch (AuthenticationFailedException) { }
                    catch (MalformedDataException) { }
                }
                return false;
            }
            finally { foreach (var d in devices) Bytes.Wipe(d); }
        }

        // ------------------------------------------------------------------ preparation (P0-P4)

        /// <summary>LMK rotation by the Owner. Prepares the new generation and returns the new recovery key once (S2).</summary>
        public RotationOutcome BeginRotation(SessionToken token, SecurityTicket ticket, IProgress<RotationStage> progress = null)
            => BeginOperation(token, ticket, SecurityIntent.Rotation, null, progress);

        /// <summary>Ownership transfer (D-3A-06/07): same coordinator, fresh LMK, recipient credentials and recovery key.</summary>
        public RotationOutcome BeginTransfer(SessionToken token, SecurityTicket ticket, TransferRecipient recipient, IProgress<RotationStage> progress = null)
            => BeginOperation(token, ticket, SecurityIntent.Transfer, recipient ?? throw new ArgumentNullException(nameof(recipient)), progress);

        private RotationOutcome BeginOperation(SessionToken token, SecurityTicket ticket, SecurityIntent intent, TransferRecipient recipient, IProgress<RotationStage> progress)
        {
            if (!KdfGate.Wait(0)) return RotationOutcome.Of(RotationResult.Busy);
            byte[] ownerPw = null, recipientPw = null;
            RotationOperation op = null;
            Session s = null;
            try
            {
                Guid newOwnerId; AccountRecord existingRecipient = null; string newUsername = null, newDisplay = null;
                // ---------------- P0: preconditions (under the gate)
                lock (_gate)
                {
                    s = Demand(token, null);
                    var t = s.Ticket;
                    s.Ticket = null;
                    if (t == null || ticket == null || t.Id != ticket.Id || t.SessionGeneration != _generation || t.AccountId != s.Account.Id || t.InstallId != s.InstallId
                        || t.Intent != intent || _clock.MonotonicMilliseconds - t.IssuedMono > (long)ReauthenticationWindow.TotalMilliseconds)
                    { t?.Wipe(); return RotationOutcome.Of(RotationResult.InvalidTicket); }
                    ownerPw = t.Password; t.Password = null;
                    if (!s.Account.IsActiveOwner) return RotationOutcome.Of(RotationResult.Unauthorized);
                    if (s.Mode != SessionMode.Normal || s.Rotation != null || s.Frozen || s.RecoveryKeyPendingConfirmation || s.Account.MustChangePassword) return RotationOutcome.Of(RotationResult.WrongState);
                    if (_license == null || !_license.IsValid) return RotationOutcome.Of(RotationResult.LicenseInvalid);
                    var info = AccountStore.Installation(s.Connection);
                    if (!info.RecoveryConfirmed) return RotationOutcome.Of(RotationResult.WrongState);
                    if (OperationPending(s.Connection, s.Layout.Id) || File.Exists(_paths.Installed.DeviceSecretFile + ".new") || File.Exists(PendingLicenseFile)) return RotationOutcome.Of(RotationResult.WrongState);
                    if (!s.Audit.Verify().Intact) return RotationOutcome.Of(RotationResult.AuditBroken);
                    if (!EnoughSpace(s.Layout)) return RotationOutcome.Of(RotationResult.InsufficientSpace);
                    newOwnerId = s.Account.Id;
                    if (intent == SecurityIntent.Transfer)
                    {
                        var check = ValidateRecipient(s, recipient, out existingRecipient, out newUsername, out newDisplay, out recipientPw);
                        if (check != null) return check;
                        newOwnerId = existingRecipient?.Id ?? Guid.NewGuid();
                    }
                    var g = GenerationStore.Read(s.Connection);
                    var newId = Generations.NewId();
                    op = new RotationOperation
                    {
                        OpId = Guid.NewGuid(), Kind = intent == SecurityIntent.Transfer ? "transfer" : "rotation", SessionGeneration = _generation,
                        Source = s.Layout, Staging = Generations.Staging(_paths, newId, g.GenerationNumber + 1), Final = Generations.Final(_paths, newId, g.GenerationNumber + 1),
                        NewOwnerId = newOwnerId, RecipientId = intent == SecurityIntent.Transfer ? newOwnerId : (Guid?)null, OutgoingOwnerId = s.Account.Id,
                        OldDatabaseKey = s.Lmk.DatabaseKey(), Running = true,
                    };
                    // ---------------- P1: authenticated source row; the source generation is frozen from here on.
                    using (var tx = s.Connection.BeginTransaction(deferred: false))
                    {
                        GenerationStore.Insert(s.Connection, tx, new RotationRow
                        {
                            OpId = op.OpId, Kind = op.Kind, Role = "source", InstallId = s.InstallId, SourceGenerationId = g.GenerationId, SourceGenerationNumber = g.GenerationNumber,
                            TargetGenerationId = newId, TargetGenerationNumber = g.GenerationNumber + 1, InitiatorId = s.Account.Id, RecipientId = op.RecipientId, State = "preparing",
                        }, _clock.UtcNow);
                        s.Audit.Append(AuditKinds.RotationBegin, s.Account.Id.ToString("D"), op.OpId.ToString("D"), op.Kind, "generation " + g.GenerationNumber + " to " + (g.GenerationNumber + 1), tx: tx);
                        tx.Commit();
                    }
                    s.Frozen = true;
                    s.Rotation = op;
                    _state = ComputeState();
                }
                RaiseChanged();
                FaultPoints.Hit(FaultPoints.RotationAfterBegin);
                progress?.Report(RotationStage.CopyingDatabase);

                // ---------------- P2: consistent snapshot of the encrypted main file (all handles closed).
                lock (_gate)
                {
                    if (!StillCurrent(s, op)) return Abort(s, op, RotationResult.Cancelled);
                    op.SourceDigest = DatabaseDigest.Compute(s.Connection);
                    var busy = Sql1(s.Connection, "PRAGMA wal_checkpoint(TRUNCATE);");
                    if (busy != "0") return Abort(s, op, RotationResult.IoFailure);
                    s.CloseConnection();
                    try
                    {
                        Directory.CreateDirectory(op.Staging.DataDir);
                        Directory.CreateDirectory(op.Staging.AccountsDir);
                        Directory.CreateDirectory(op.Staging.RecoveryDir);
                        File.Copy(op.Source.Database, op.Staging.Database + ".rekeying");
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                    {
                        s.ReopenConnection(op.Source.Database);
                        return Abort(s, op, IsDiskFull(ex) ? RotationResult.InsufficientSpace : RotationResult.IoFailure);
                    }
                    s.ReopenConnection(op.Source.Database);
                }
                FaultPoints.Hit(FaultPoints.RotationAfterCopy);
                progress?.Report(RotationStage.Rekeying);

                // ---------------- P2b: rekey the copy (outside the gate; cancellation observed at safe points).
                op.NewLmk = LocalMasterKey.Generate();
                var rekeying = op.Staging.Database + ".rekeying";
                try
                {
                    using (var c2 = EncryptedDatabase.Open(rekeying, op.OldDatabaseKey))
                    {
                        FaultPoints.Hit(FaultPoints.RotationBeforeRekey);
                        EncryptedDatabase.Rekey(c2, op.NewLmk.DatabaseKey());
                        EncryptedDatabase.Checkpoint(c2);
                    }
                    SqliteConnection.ClearAllPools();
                }
                catch (Exception ex) when (ex is SqliteException || ex is IOException || ex is StorageSecurityException || ex is DatabaseKeyException)
                { return AbortLocked(s, op, RotationResult.IoFailure); }
                FaultPoints.Hit(FaultPoints.RotationAfterRekey);
                if (Abandoned(s, op)) return AbortLocked(s, op, RotationResult.Cancelled);
                progress?.Report(RotationStage.Verifying);
                if (!VerifyRekeyed(op, rekeying)) return AbortLocked(s, op, RotationResult.IoFailure);
                File.Move(rekeying, op.Staging.Database);
                FaultPoints.Hit(FaultPoints.RotationAfterRekeyVerified);
                if (Abandoned(s, op)) return AbortLocked(s, op, RotationResult.Cancelled);
                progress?.Report(RotationStage.WritingEnvelopes);

                // ---------------- P3: the new generation's authoritative content, in one transaction of the new database.
                var device = LoadPrimaryDeviceSecret(s.InstallId);
                if (device == null) return AbortLocked(s, op, RotationResult.DeviceUnavailable);
                string code;
                try
                {
                    PrepareTarget(s, op, existingRecipient, newUsername, newDisplay, intent == SecurityIntent.Transfer ? recipientPw : ownerPw, device, out code);
                }
                catch (Exception ex) when (ex is SqliteException || ex is IOException || ex is InvalidOperationException || ex is UnauthorizedAccessException || ex is AuthenticationFailedException)
                { Bytes.Wipe(device); return AbortLocked(s, op, RotationResult.IoFailure); }
                Bytes.Wipe(device);
                if (Abandoned(s, op)) return AbortLocked(s, op, RotationResult.Cancelled);
                lock (op.Sync) { op.Prepared = true; op.Running = false; }
                progress?.Report(RotationStage.AwaitingConfirmation);
                lock (_gate) _state = ComputeState();
                RaiseChanged();
                return new RotationOutcome { Result = RotationResult.Success, RecoveryKeyCode = code };
            }
            finally
            {
                Bytes.Wipe(ownerPw); Bytes.Wipe(recipientPw);
                if (op != null) lock (op.Sync) op.Running = false;
                KdfGate.Release();
            }
        }

        private RotationOutcome ValidateRecipient(Session s, TransferRecipient r, out AccountRecord existing, out string username, out string display, out byte[] newPw)
        {
            existing = null; username = null; display = null; newPw = null;
            if (r.ExistingAccountId.HasValue)
            {
                var acc = AccountStore.ById(s.Connection, r.ExistingAccountId.Value);
                if (acc == null || acc.Id == s.Account.Id || acc.Role != AccountRole.Delegate || acc.Status != AccountStatus.Active || !acc.EnvelopeId.HasValue)
                    return RotationOutcome.Of(RotationResult.InvalidRecipient);
                var key = ThrottleKey(acc.Username);
                var wait = _throttle.RemainingWait(key);
                if (wait > TimeSpan.Zero) return new RotationOutcome { Result = RotationResult.Throttled, RetryAfter = wait };
                var cur = PasswordPolicy.LoginBytes(r.CurrentPassword);
                try
                {
                    if (!VerifyAccountPassword(s, acc, cur))
                    {
                        _throttle.RecordFailure(key);
                        s.Audit.Append(AuditKinds.LoginFailure, s.Account.Id.ToString("D"), acc.Id.ToString("D"), "transfer-recipient-proof-failed");
                        return RotationOutcome.Of(RotationResult.InvalidCredentials);
                    }
                    _throttle.RecordSuccess(key);
                }
                finally { Bytes.Wipe(cur); }
                existing = acc;
                username = acc.Username;
            }
            else
            {
                username = Usernames.Canonicalize(r.NewUsername);
                if (username == null || AccountStore.ByUsername(s.Connection, username) != null) return RotationOutcome.Of(RotationResult.InvalidRecipient);
                display = string.IsNullOrWhiteSpace(r.NewDisplayName) ? username : r.NewDisplayName.Trim();
            }
            var problem = PasswordPolicy.Check(r.NewPassword, username, out newPw);
            if (problem != PasswordProblem.None) return new RotationOutcome { Result = RotationResult.PasswordPolicy, PasswordProblem = problem };
            return null;
        }

        private bool EnoughSpace(GenerationLayout g)
        {
            try
            {
                long db = new FileInfo(g.Database).Length;
                long wal = File.Exists(g.Database + "-wal") ? new FileInfo(g.Database + "-wal").Length : 0;
                var root = Path.GetPathRoot(Path.GetFullPath(g.Database));
                return new DriveInfo(root).AvailableFreeSpace >= 2 * (db + wal) + 64L * 1024 * 1024;
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException) { return false; }
        }

        private static string Sql1(SqliteConnection c, string sql)
        {
            using (var cmd = c.CreateCommand()) { cmd.CommandText = sql; return Convert.ToString(cmd.ExecuteScalar(), CultureInfo.InvariantCulture); }
        }

        private static bool IsDiskFull(Exception ex) => (ex.HResult & 0xFFFF) == 112 || (ex.HResult & 0xFFFF) == 39;

        /// <summary>Old key refused, new key opens, page integrity, foreign keys, schema checksums and logical content equal to the source snapshot.</summary>
        private static bool VerifyRekeyed(RotationOperation op, string path)
        {
            try
            {
                try { using (EncryptedDatabase.Open(path, op.OldDatabaseKey)) { } return false; }
                catch (DatabaseKeyException) { }
                using (var c = EncryptedDatabase.Open(path, op.NewLmk.DatabaseKey()))
                {
                    if (Sql1(c, "PRAGMA integrity_check;") != "ok") return false;
                    if (Sql1(c, "SELECT count(*) FROM pragma_foreign_key_check;") != "0") return false;
                    MigrationRunner.Migrate(c, MigrationRunner.Embedded()); // verifies every applied checksum; applies nothing (same schema)
                    var ok = DatabaseDigest.Compute(c) == op.SourceDigest;
                    EncryptedDatabase.Checkpoint(c);
                    return ok;
                }
            }
            catch (Exception ex) when (ex is SqliteException || ex is MigrationException || ex is StorageSecurityException || ex is IOException) { return false; }
            finally { SqliteConnection.ClearAllPools(); }
        }

        /// <summary>
        /// P3 + P4: one transaction in the new generation (generation identity, accounts, sealed audit, target row),
        /// then the new Owner envelope and the pending recovery envelope, each verified against the target database.
        /// </summary>
        private void PrepareTarget(Session s, RotationOperation op, AccountRecord existingRecipient, string newUsername, string newDisplay, byte[] newOwnerPw, byte[] device, out string code)
        {
            var now = _clock.UtcNow;
            var envId = Guid.NewGuid();
            var recId = Guid.NewGuid();
            long envRev; long recRev; string ownerUsername;
            using (var c = EncryptedDatabase.Open(op.Staging.Database, op.NewLmk.DatabaseKey()))
            {
                using (var tx = c.BeginTransaction(deferred: false))
                {
                    var src = GenerationStore.Read(c, tx);
                    var info = AccountStore.Installation(c, tx);
                    recRev = info.RecoveryRevision + 1;
                    AccountStore.Exec(c, tx, "DELETE FROM rotation_operation;");
                    AccountStore.Exec(c, tx, "UPDATE installation_info SET generation_id=$g, generation_number=$n, recovery_envelope_id=$r, recovery_revision=$rv, recovery_confirmed=0 WHERE id=1;",
                        ("$g", op.Final.Id), ("$n", op.Final.Number), ("$r", recId.ToString("D")), ("$rv", recRev));
                    // Accounts: exactly one active Owner with a fresh envelope; every other account loses its envelope.
                    foreach (var a in AccountStore.All(c, tx).Where(a => a.Id != op.NewOwnerId))
                    {
                        if (a.Id == op.OutgoingOwnerId && op.Kind == "transfer")
                        {
                            AccountStore.SetStatusRole(c, tx, a.Id, AccountStatus.Disabled, AccountRole.Owner, now);
                            AccountStore.SetEnvelope(c, tx, a.Id, a.EnvelopeRevision, null, a.EnvelopeRevision + 1, false, now);
                        }
                        else AccountStore.SetEnvelope(c, tx, a.Id, a.EnvelopeRevision, null, a.EnvelopeRevision + 1, a.Status == AccountStatus.Active || a.MustChangePassword, now);
                    }
                    if (op.Kind == "transfer" && existingRecipient == null)
                    {
                        envRev = 1;
                        ownerUsername = newUsername;
                        AccountStore.Insert(c, tx, new AccountRecord
                        {
                            Id = op.NewOwnerId, Username = newUsername, DisplayName = newDisplay, Role = AccountRole.Owner, Status = AccountStatus.Active,
                            EnvelopeId = envId, EnvelopeRevision = 1, MustChangePassword = false, AuthzVersion = 1, CreatedUtc = now,
                        }, op.OutgoingOwnerId);
                    }
                    else
                    {
                        var owner = AccountStore.ById(c, op.NewOwnerId, tx);
                        envRev = owner.EnvelopeRevision + 1;
                        ownerUsername = owner.Username;
                        if (op.Kind == "transfer")
                        {
                            AccountStore.SetStatusRole(c, tx, owner.Id, AccountStatus.Active, AccountRole.Owner, now);
                            AccountStore.Exec(c, tx, "DELETE FROM account_permission WHERE account_id=$a;", ("$a", owner.Id.ToString("D")));
                        }
                        if (!AccountStore.SetEnvelope(c, tx, owner.Id, owner.EnvelopeRevision, envId, envRev, false, now)) throw new InvalidOperationException("new owner changed");
                    }
                    if (AccountStore.ActiveOwnerCount(c, tx) != 1) throw new InvalidOperationException("owner invariant");
                    var seal = AuditLog.SealAndTransition(c, tx, op.NewLmk.AuditKey(), _clock, s.InstallId, src.GenerationId, src.GenerationNumber, op.OpId);
                    GenerationStore.Insert(c, tx, new RotationRow
                    {
                        OpId = op.OpId, Kind = op.Kind, Role = "target", InstallId = s.InstallId, SourceGenerationId = src.GenerationId, SourceGenerationNumber = src.GenerationNumber,
                        TargetGenerationId = op.Final.Id, TargetGenerationNumber = op.Final.Number, InitiatorId = op.OutgoingOwnerId, RecipientId = op.RecipientId, State = "prepared",
                        SealedHeadSeq = seal.LastSeq, SealedHeadMac = seal.HeadMac, SealedFinalHash = seal.FinalHash,
                    }, now);
                    tx.Commit();
                }
                FaultPoints.Hit(FaultPoints.RotationAfterStagingCommit);
                var binding = new EnvelopeBinding(op.NewOwnerId, s.InstallId, envId, (uint)envRev, EnvelopeBinding.HashUsername(ownerUsername));
                AtomicFile.Write(op.Staging.AccountEnvelope(envId), KeyEnvelopeV2.WrapWithPasswordAndDevice(op.NewLmk, newOwnerPw, device, binding, _options.Kdf));
                FaultPoints.Hit(FaultPoints.RotationAfterOwnerEnvelope);
                // The staged Owner envelope must really open the target, with the binding the target expects.
                using (var check = KeyEnvelopeV2.UnwrapWithPasswordAndDevice(File.ReadAllBytes(op.Staging.AccountEnvelope(envId)), newOwnerPw, device, s.InstallId, out var b))
                {
                    var acc = AccountStore.ById(c, op.NewOwnerId);
                    if (!Bytes.FixedTimeEquals(check.DatabaseKey(), op.NewLmk.DatabaseKey()) || acc == null || !acc.IsActiveOwner || acc.EnvelopeId != b.EnvelopeId || acc.EnvelopeRevision != b.Revision)
                        throw new InvalidOperationException("staged owner envelope does not match the target");
                }
                var rk = CryptoRandom.Bytes(32);
                try
                {
                    AtomicFile.Write(op.Staging.RecoveryEnvelope(recId), KeyEnvelopeV2.WrapWithRecoveryKey(op.NewLmk, rk, s.InstallId, recId, (uint)recRev));
                    using (var check = KeyEnvelopeV2.UnwrapWithRecoveryKey(File.ReadAllBytes(op.Staging.RecoveryEnvelope(recId)), rk, s.InstallId, out var rb))
                    {
                        var info = AccountStore.Installation(c);
                        if (!Bytes.FixedTimeEquals(check.DatabaseKey(), op.NewLmk.DatabaseKey()) || info.RecoveryEnvelopeId != rb.EnvelopeId || info.RecoveryRevision != rb.Revision)
                            throw new InvalidOperationException("staged recovery envelope does not match the target");
                    }
                    code = TypedCode.Encode(rk, TypedCode.RecoveryKeyPurpose);
                    op.LastGroup = code.Split('-').Last();
                }
                finally { Bytes.Wipe(rk); }
                EncryptedDatabase.Checkpoint(c);
            }
            SqliteConnection.ClearAllPools();
            FaultPoints.Hit(FaultPoints.RotationAfterPendingRecovery);
        }

        // ------------------------------------------------------------------ confirmation and commit (P5-P8)

        /// <summary>
        /// The Owner (or transfer recipient) re-types the last group of the new recovery key. Then the commit is admitted
        /// under the gate (linearization point, §18.4), the staging directory is renamed, the marker is replaced (the
        /// commit point), the witness is written and the new generation is verified from the marker path. The session
        /// always ends afterwards; a fresh sign-in continues with the post-commit maintenance steps.
        /// </summary>
        public RotationOutcome ConfirmOperationRecoveryKey(string lastGroupTyped)
        {
            Session s; RotationOperation op;
            lock (_gate)
            {
                s = _session;
                op = s?.Rotation;
                if (op == null || !op.Prepared || op.Admitted) return RotationOutcome.Of(RotationResult.WrongState);
                var typed = Encoding.ASCII.GetBytes((lastGroupTyped ?? "").Trim().ToUpperInvariant());
                if (!Bytes.FixedTimeEquals(typed, Encoding.ASCII.GetBytes(op.LastGroup))) return RotationOutcome.Of(RotationResult.WrongCode);
                if (!StillCurrent(s, op)) return Abort(s, op, RotationResult.RolledBack);
                // P5: confirmation recorded in the staged target only (S3).
                try
                {
                    using (var c = EncryptedDatabase.Open(op.Staging.Database, op.NewLmk.DatabaseKey()))
                    {
                        using (var tx = c.BeginTransaction(deferred: false))
                        {
                            if (AccountStore.Exec(c, tx, "UPDATE installation_info SET recovery_confirmed=1 WHERE id=1 AND recovery_confirmed=0;") != 1
                                || !GenerationStore.SetTargetState(c, tx, op.OpId, "prepared", "confirmed", null, _clock.UtcNow))
                                throw new InvalidOperationException("target not in the prepared state");
                            new AuditLog(c, op.NewLmk.AuditKey(), _clock).Append(AuditKinds.RecoveryKeyConfirmed, op.NewOwnerId.ToString("D"), null, "confirmed", op.Kind, tx: tx);
                            tx.Commit();
                        }
                        // Source and target rows of this operation must agree on every identity column before publication.
                        var target = GenerationStore.All(c).SingleOrDefault(r => r.Role == "target" && r.OpId == op.OpId);
                        var source = GenerationStore.All(s.Connection).SingleOrDefault(r => r.Role == "source" && r.OpId == op.OpId);
                        if (target == null || source == null || !source.SameIdentity(target)) throw new InvalidOperationException("source and target rows disagree");
                        EncryptedDatabase.Checkpoint(c);
                    }
                    SqliteConnection.ClearAllPools();
                }
                catch (Exception ex) when (ex is SqliteException || ex is InvalidOperationException || ex is IOException)
                { return Abort(s, op, RotationResult.IoFailure); }
                FaultPoints.Hit(FaultPoints.RotationAfterConfirm);
                // Admission (§18.4): same session, no lock request, Owner still active, license valid.
                if (!StillCurrent(s, op)) return Abort(s, op, RotationResult.RolledBack);
                var owner = AccountStore.ById(s.Connection, op.OutgoingOwnerId);
                if (owner == null || !owner.IsActiveOwner || _license == null || !_license.IsValid)
                    return Abort(s, op, RotationResult.RolledBack);
                op.Admitted = true;
            }
            RaiseChanged();
            return Commit(s, op);
        }

        private RotationOutcome Commit(Session s, RotationOperation op)
        {
            try
            {
                // P6: the staged directory gets its final name (still unselected).
                // Directory rename (MoveFileEx without write-through). No directory flush is issued: process-crash
                // consistency relies on NTFS metadata journaling; power-loss durability is not claimed (ARCHITECTURE §3).
                // Every file inside was written write-through or by SQLite (synchronous=FULL) and closed before this point.
                Directory.Move(op.Staging.Dir, op.Final.Dir);
                FaultPoints.Hit(FaultPoints.RotationAfterStagingRename);
                // P7: commit point. A failed replace is never assumed either way: the marker is read back.
                var oldMarker = InstallationMarker.Read(_paths.MarkerFile);
                var marker = new InstallationMarker { InstallId = oldMarker.InstallId, CreatedUtc = oldMarker.CreatedUtc, GenerationId = op.Final.Id, GenerationNumber = op.Final.Number };
                try { DurableFile.Replace(_paths.MarkerFile, marker.Serialize()); }
                catch (IOException)
                {
                    InstallationMarker now;
                    try { now = InstallationMarker.Read(_paths.MarkerFile); }
                    catch (Exception ex) when (ex is IOException || ex is LicenseFormatException || ex is FormatException) { return EndAfterCommit(s, op, RotationResult.CommitUncertain); }
                    if (now.GenerationId != op.Final.Id) { op.Admitted = false; lock (_gate) return Abort(s, op, RotationResult.IoFailure); }
                }
                FaultPoints.Hit(FaultPoints.RotationAfterMarker);
                // P7a: witness of the committed generation (best effort; rewritten at the next sign-in).
                try { new GenerationWitness { InstallId = s.InstallId, GenerationId = op.Final.Id, GenerationNumber = op.Final.Number, OpId = op.OpId.ToString("N") }.Write(_paths, _guard); }
                catch (IOException) { }
                FaultPoints.Hit(FaultPoints.RotationAfterWitness);
                // P8: open the new generation from the marker path and record the commit.
                var res = GenerationResolver.Resolve(_paths, _guard);
                if (!res.Ok || res.Layout.Id != op.Final.Id) return EndAfterCommit(s, op, RotationResult.CommitUncertain);
                using (var c = EncryptedDatabase.Open(res.Layout.Database, op.NewLmk.DatabaseKey()))
                {
                    var g = GenerationStore.Read(c);
                    if (g.GenerationId != op.Final.Id || g.GenerationNumber != op.Final.Number || AccountStore.Installation(c).InstallId != s.InstallId)
                        return EndAfterCommit(s, op, RotationResult.CommitUncertain);
                    using (var tx = c.BeginTransaction(deferred: false))
                    {
                        if (GenerationStore.SetTargetState(c, tx, op.OpId, "confirmed", "committed", "pending", _clock.UtcNow))
                        {
                            var log = new AuditLog(c, op.NewLmk.AuditKey(), _clock);
                            if (op.Kind == "transfer")
                                log.Append(AuditKinds.OwnershipTransfer, op.OutgoingOwnerId.ToString("D"), op.NewOwnerId.ToString("D"), "committed", "generation " + op.Final.Number, tx: tx);
                            log.Append(AuditKinds.RotationComplete, op.OutgoingOwnerId.ToString("D"), op.OpId.ToString("D"), "committed", "generation " + op.Final.Number, tx: tx);
                        }
                        tx.Commit();
                    }
                }
                SqliteConnection.ClearAllPools();
                FaultPoints.Hit(FaultPoints.RotationAfterCommitRecorded);
                return EndAfterCommit(s, op, RotationResult.Success);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SqliteException || ex is DatabaseKeyException || ex is StorageSecurityException)
            {
                // Before the marker replace nothing is committed: roll back. After it, the next sign-in rolls forward.
                bool committed;
                try { committed = InstallationMarker.Read(_paths.MarkerFile).GenerationId == op.Final.Id; }
                catch (Exception) { return EndAfterCommit(s, op, RotationResult.CommitUncertain); }
                if (!committed) { op.Admitted = false; lock (_gate) return Abort(s, op, RotationResult.IoFailure); }
                return EndAfterCommit(s, op, RotationResult.CommittedPendingMaintenance);
            }
        }

        private RotationOutcome EndAfterCommit(Session s, RotationOperation op, RotationResult result)
        {
            lock (_gate)
            {
                op.Wipe();
                if (_session == s) { s.Rotation = null; EndSession(LockReason.Explicit, raise: false); }
                _state = ComputeState();
            }
            RaiseChanged();
            return RotationOutcome.Of(result);
        }

        // ------------------------------------------------------------------ cancel and abort (before admission)

        /// <summary>Cancels a prepared but not admitted operation: the source generation stays authoritative (S1-S3 → S0).</summary>
        public RotationOutcome CancelOperation()
        {
            Session s; RotationOperation op;
            lock (_gate)
            {
                s = _session; op = s?.Rotation;
                if (op == null || op.Admitted) return RotationOutcome.Of(RotationResult.WrongState);
                lock (op.Sync) { if (op.Running) { op.Abandoned = true; return RotationOutcome.Of(RotationResult.Cancelled); } }
                var r = Abort(s, op, RotationResult.Cancelled);
                RaiseChangedLater();
                return r;
            }
        }

        private void RaiseChangedLater() => ThreadPool.QueueUserWorkItem(_ => RaiseChanged());

        private bool StillCurrent(Session s, RotationOperation op)
            => _session == s && s.Rotation == op && op.SessionGeneration == _generation && Volatile.Read(ref _lockRequested) == 0 && !s.Cancellation.IsCancellationRequested && !op.Abandoned;

        private bool Abandoned(Session s, RotationOperation op)
        {
            lock (op.Sync) if (op.Abandoned) return true;
            return Volatile.Read(ref _lockRequested) != 0 || s.Cancellation.IsCancellationRequested;
        }

        private RotationOutcome AbortLocked(Session s, RotationOperation op, RotationResult r) { lock (_gate) return Abort(s, op, r); }

        /// <summary>
        /// Rollback of an uncommitted operation inside the running session. Caller holds _gate. Staging and final target
        /// directories are removed with the §18.5 rules; the source row is deleted only after both are gone. When the
        /// session already ended (lock), the source row stays and the next Owner sign-in finishes the rollback.
        /// </summary>
        private RotationOutcome Abort(Session s, RotationOperation op, RotationResult r)
        {
            if (op.Admitted) return RotationOutcome.Of(RotationResult.CommitUncertain);
            SqliteConnection.ClearAllPools();
            bool clean = SafeDelete.Generation(_paths, op.Staging) & SafeDelete.Generation(_paths, op.Final);
            if (_session == s && s.Connection != null && clean)
            {
                using (var tx = s.Connection.BeginTransaction(deferred: false))
                {
                    GenerationStore.DeleteSource(s.Connection, tx, op.OpId);
                    s.Audit.Append(AuditKinds.RotationFailed, s.Account.Id.ToString("D"), op.OpId.ToString("D"), r == RotationResult.Cancelled ? "cancelled" : "rolled-back", op.Kind + " " + r, tx: tx);
                    tx.Commit();
                }
                s.Frozen = false;
            }
            else _journal.Append(AuditKinds.RotationFailed, op.OpId.ToString("D"), clean ? "abandoned" : "rollback-incomplete");
            op.Wipe();
            if (s.Rotation == op) s.Rotation = null;
            _state = ComputeState();
            return RotationOutcome.Of(r);
        }

        /// <summary>Called by EndSession (lock, logout): an unadmitted operation stops; a running worker cleans up at its next safe point.</summary>
        private void AbandonRotation(Session s)
        {
            var op = s.Rotation;
            if (op == null) return;
            lock (op.Sync)
            {
                op.Abandoned = true;
                if (op.Running || op.Admitted) return;
            }
            SqliteConnection.ClearAllPools();
            SafeDelete.Generation(_paths, op.Staging);
            SafeDelete.Generation(_paths, op.Final);
            _journal.Append(AuditKinds.RotationFailed, op.OpId.ToString("D"), "abandoned-by-lock");
            op.Wipe();
            s.Rotation = null;
        }

        // ------------------------------------------------------------------ post-commit: fresh backup offer and retirement (§18.9)

        public enum BackupOfferResult { Created, Failed, WrongState, PasswordPolicy }

        /// <summary>
        /// Owner-only minimal backup of the active generation, verified by a test restore before it is reported. A
        /// failure never rolls back the commit and is never reported as a backup.
        /// </summary>
        public BackupOfferResult CreateFreshBackup(SessionToken token, string archivePath, string passphrase)
        {
            if (string.IsNullOrEmpty(passphrase) || passphrase.Length < 15) return BackupOfferResult.PasswordPolicy;
            lock (_gate)
            {
                var s = MaintenanceSession(token, out var t);
                if (s == null || t.State != "committed" || (t.BackupOffer != "pending" && t.BackupOffer != "failed")) return BackupOfferResult.WrongState;
                var pass = Encoding.UTF8.GetBytes(passphrase);
                bool ok = false;
                try
                {
                    ok = WriteVerifiedBackup(s, archivePath, pass);
                }
                finally { Bytes.Wipe(pass); }
                FaultPoints.Hit(FaultPoints.BackupOfferAfterArchive);
                using (var tx = s.Connection.BeginTransaction(deferred: false))
                {
                    GenerationStore.SetBackupOffer(s.Connection, tx, t.OpId, t.BackupOffer, ok ? "accepted" : "failed", _clock.UtcNow);
                    s.Audit.Append(AuditKinds.BackupCreate, s.Account.Id.ToString("D"), t.OpId.ToString("D"), ok ? "verified" : "failed", "fresh backup offer", tx: tx);
                    tx.Commit();
                }
                FaultPoints.Hit(FaultPoints.BackupOfferAfterDecision);
                if (ok) TryRetire(s);
                _state = ComputeState();
                RaiseChangedLater();
                return ok ? BackupOfferResult.Created : BackupOfferResult.Failed;
            }
        }

        /// <summary>The Owner declines the fresh backup (or continues after a failed one); retirement follows.</summary>
        public bool DeclineFreshBackup(SessionToken token)
        {
            lock (_gate)
            {
                var s = MaintenanceSession(token, out var t);
                if (s == null || t.State != "committed" || (t.BackupOffer != "pending" && t.BackupOffer != "failed")) return false;
                using (var tx = s.Connection.BeginTransaction(deferred: false))
                {
                    GenerationStore.SetBackupOffer(s.Connection, tx, t.OpId, t.BackupOffer, t.BackupOffer == "failed" ? "failed" : "declined", _clock.UtcNow);
                    if (!GenerationStore.SetTargetState(s.Connection, tx, t.OpId, "committed", "retiring", null, _clock.UtcNow)) return false;
                    s.Audit.Append(AuditKinds.BackupCreate, s.Account.Id.ToString("D"), t.OpId.ToString("D"), t.BackupOffer == "failed" ? "continued-after-failure" : "declined", "fresh backup offer", tx: tx);
                    tx.Commit();
                }
                FaultPoints.Hit(FaultPoints.BackupOfferAfterDecision);
                TryRetire(s);
                _state = ComputeState();
                RaiseChangedLater();
                return true;
            }
        }

        /// <summary>Retries retirement of the previous generation after an I/O or permission problem.</summary>
        public bool RetryRetirement(SessionToken token)
        {
            lock (_gate)
            {
                var s = MaintenanceSession(token, out var t);
                if (s == null || t.State != "retiring") return false;
                var done = TryRetire(s);
                _state = ComputeState();
                RaiseChangedLater();
                return done;
            }
        }

        private Session MaintenanceSession(SessionToken token, out RotationRow target)
        {
            target = null;
            var s = Demand(token, null);
            if (s.Mode != SessionMode.Maintenance || !s.Account.IsActiveOwner || s.RecoveryKeyPendingConfirmation) return null;
            var g = GenerationStore.Read(s.Connection);
            target = GenerationStore.All(s.Connection).FirstOrDefault(r => r.Role == "target" && r.TargetGenerationId == g.GenerationId);
            return target == null ? null : s;
        }

        /// <summary>R6-R7: deletes the previous generation named by the authenticated target row, then records completion.</summary>
        private bool TryRetire(Session s)
        {
            var g = GenerationStore.Read(s.Connection);
            var t = GenerationStore.All(s.Connection).FirstOrDefault(r => r.Role == "target" && r.TargetGenerationId == g.GenerationId);
            if (t == null) return false;
            if (t.State == "committed")
            {
                if (t.BackupOffer == "pending") return false;
                using (var tx = s.Connection.BeginTransaction(deferred: false))
                {
                    GenerationStore.SetTargetState(s.Connection, tx, t.OpId, "committed", "retiring", null, _clock.UtcNow);
                    tx.Commit();
                }
                t.State = "retiring";
            }
            if (t.State != "retiring") return t.State == "complete";
            FaultPoints.Hit(FaultPoints.RetireAfterRetiring);
            GenerationLayout old;
            if (t.SourceGenerationId == Generations.LegacyId) old = Generations.Legacy(_paths);
            else if (Generations.IsValidGenerationId(t.SourceGenerationId)) old = Generations.Final(_paths, t.SourceGenerationId, t.SourceGenerationNumber);
            else { s.RetirementBlocked = true; return false; }
            if (string.Equals(Path.GetFullPath(old.Database), Path.GetFullPath(s.Layout.Database), StringComparison.OrdinalIgnoreCase)) { s.RetirementBlocked = true; return false; }
            SqliteConnection.ClearAllPools();
            FaultPoints.Hit(FaultPoints.RetireDuring);
            bool gone = SafeDelete.Generation(_paths, old);
            if (old.IsLegacy) gone = !Directory.Exists(old.DataDir) && !Directory.Exists(old.AccountsDir) && !Directory.Exists(old.RecoveryDir);
            if (!gone)
            {
                s.RetirementBlocked = true;
                s.Audit.Append(AuditKinds.GenerationRetired, s.Account.Id.ToString("D"), t.OpId.ToString("D"), "incomplete", "generation " + t.SourceGenerationNumber);
                return false;
            }
            using (var tx = s.Connection.BeginTransaction(deferred: false))
            {
                GenerationStore.SetTargetState(s.Connection, tx, t.OpId, "retiring", "complete", null, _clock.UtcNow);
                s.Audit.Append(AuditKinds.GenerationRetired, s.Account.Id.ToString("D"), t.OpId.ToString("D"), "complete", "generation " + t.SourceGenerationNumber, tx: tx);
                tx.Commit();
            }
            FaultPoints.Hit(FaultPoints.RetireAfterComplete);
            s.RetirementBlocked = false;
            s.Mode = SessionMode.Normal;
            CleanupOrphanEnvelopes();
            return true;
        }

        /// <summary>
        /// Backup layout v2 (§18.9): meta/layout.json, database/parvnegar.db (checkpointed, connection closed) and the
        /// memory-only keys/lmk entry. Verified by restoring into an isolated staging folder, opening the database with
        /// the restored key and comparing generation identity and logical content. An unverified archive is deleted.
        /// </summary>
        private bool WriteVerifiedBackup(Session s, string archivePath, byte[] pass)
        {
            string digest;
            var g = GenerationStore.Read(s.Connection);
            int schema = MigrationRunner.CurrentVersion(s.Connection);
            var meta = StrictJson.Canonical(JsonValue.Obj(
                ("created_at", JsonValue.Str(_clock.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))),
                ("format", JsonValue.Str("PARVNEGAR-BACKUP-LAYOUT-V2")),
                ("generation_id", JsonValue.Str(g.GenerationId)),
                ("generation_number", JsonValue.Int(g.GenerationNumber)),
                ("install_id", JsonValue.Str(s.InstallId.ToString("D"))),
                ("schema_version", JsonValue.Int(schema))));
            digest = DatabaseDigest.Compute(s.Connection);
            EncryptedDatabase.Checkpoint(s.Connection);
            s.CloseConnection();
            bool created = false;
            var verify = Path.Combine(_paths.Root, "backup-verify-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var m = BackupEntrySource.FromBytes("meta/layout.json", meta))
                using (var k = BackupEntrySource.FromMasterKey("keys/lmk", s.Lmk))
                    BackupArchive.Create(archivePath, new[] { m, new BackupEntrySource("database/parvnegar.db", s.Layout.Database), k }, pass, schema, _options.Kdf);
                created = true;
                using (var info = BackupArchive.RestoreToStaging(archivePath, pass, verify, new BackupLimits { MaxSchemaVersion = schema }))
                {
                    var restoredMeta = StrictJson.Parse(File.ReadAllBytes(Path.Combine(verify, "meta", "layout.json")));
                    if (restoredMeta.Get("generation_id").AsString("generation_id") != g.GenerationId || restoredMeta.Get("install_id").AsString("install_id") != s.InstallId.ToString("D")) return Fail();
                    var key = info.GetKeyEntry("keys/lmk");
                    try
                    {
                        using (var lmk = LocalMasterKey.FromBytes(key))
                        using (var c = EncryptedDatabase.Open(Path.Combine(verify, "database", "parvnegar.db"), lmk.DatabaseKey()))
                        {
                            var rg = GenerationStore.Read(c);
                            if (rg.GenerationId != g.GenerationId || rg.GenerationNumber != g.GenerationNumber || DatabaseDigest.Compute(c) != digest) return Fail();
                        }
                    }
                    finally { Bytes.Wipe(key); SqliteConnection.ClearAllPools(); }
                }
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is SqliteException || ex is MalformedDataException
                                       || ex is AuthenticationFailedException || ex is LicenseFormatException || ex is DatabaseKeyException || ex is UnsupportedBackupException)
            { return Fail(); }
            finally
            {
                try { if (Directory.Exists(verify)) Directory.Delete(verify, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                s.ReopenConnection(s.Layout.Database);
            }

            bool Fail()
            {
                if (created) try { File.Delete(archivePath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                return false;
            }
        }
    }
}
