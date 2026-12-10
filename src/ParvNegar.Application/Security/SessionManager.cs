using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Data.Sqlite;
using ParvNegar.Licensing;
using ParvNegar.Security;
using ParvNegar.Storage;

namespace ParvNegar.Application.Security
{
    /// <summary>Authentication and session states (SESSION-SECURITY.md §2).</summary>
    public enum AppState
    {
        Unlicensed,
        LicensedNotInitialized,
        ProvisioningRequired,
        Locked,
        Authenticated,
        PasswordChangeRequired,
        RecoveryKeyConfirmationRequired,
        RecoveryRequired,
        InvalidInstallation,
        /// <summary>Owner-only restricted state: post-commit verification, fresh-backup offer and retirement of the previous key generation (PHASE-03A-DESIGN §18.3).</summary>
        SecurityMaintenance,
        /// <summary>Owner-only restricted state: the license does not satisfy the durable revision floor; only a license import is allowed (§18.8).</summary>
        LicenseRepairRequired,
    }

    public enum LockReason { Explicit, Inactivity, WindowsLock, SessionSwitch, Suspend, Logout, AccountChanged }

    public enum AuthResult
    {
        Success, InvalidCredentials, Throttled, AccountDisabled, Busy, LicenseInvalid, NotInitialized, DeviceUnavailable,
        PasswordPolicy, WrongState, InvalidCode, InvalidProvisioning, AlreadyInitialized, StaleArtifact, Failed,
        /// <summary>The database has zero or several active Owners (O-MULTIOWNER). Fail closed; nobody signs in.</summary>
        OwnerInvariantViolation,
        /// <summary>A key-generation operation is in progress or must be finished by the Owner; other accounts wait.</summary>
        MaintenanceInProgress,
        /// <summary>The selected key generation is inconsistent (marker, witness or database disagree). Fail closed; nothing is deleted.</summary>
        GenerationInvalid,
        /// <summary>A previous interrupted key-generation operation was rolled back at this sign-in; the previous recovery key stays valid.</summary>
        InterruptedOperationRolledBack,
        /// <summary>
        /// An interrupted key-generation operation reached its final directory name but local evidence cannot show whether it
        /// committed (ADR-P3A-05). Nothing is changed; only the explicit dual-key forward completion can resolve it.
        /// </summary>
        GenerationAmbiguous,
    }

    public sealed class AuthOutcome
    {
        public AuthResult Result { get; internal set; }
        public TimeSpan RetryAfter { get; internal set; }
        public PasswordProblem PasswordProblem { get; internal set; }
        /// <summary>A newly generated recovery key, shown once (setup, recovery and rotation only).</summary>
        public string RecoveryKeyCode { get; internal set; }
        public bool Ok => Result == AuthResult.Success;
        internal static AuthOutcome Of(AuthResult r) => new AuthOutcome { Result = r };
    }

    public sealed class UnauthorizedOperationException : Exception
    {
        public UnauthorizedOperationException(string permission) : base("Not authorized: " + permission) { Permission = permission; }
        public string Permission { get; }
    }

    public sealed class SessionExpiredException : Exception
    {
        public SessionExpiredException() : base("The session is locked or has ended.") { }
    }

    /// <summary>Opaque handle of one authenticated session. Invalid after lock, logout or account change.</summary>
    public sealed class SessionToken
    {
        internal SessionToken(long generation, Guid accountId) { Generation = generation; AccountId = accountId; }
        internal long Generation { get; }
        public Guid AccountId { get; }
    }

    public sealed class SessionOptions
    {
        public string Edition { get; set; } = "legacy";
        public string Architecture { get; set; } = "x86";
        public string AppVersion { get; set; } = "0.2.0";
        public Argon2idParameters Kdf { get; set; } = Argon2idParameters.Default;
        public TimeSpan InactivityTimeout { get; set; } = TimeSpan.FromMinutes(15);
    }

    /// <summary>
    /// The single owner of security state in the process: license state, setup, login, the open encrypted
    /// database and the unlocked LMK. All protected work runs through <see cref="Run{T}"/>, which re-checks
    /// the session and the caller's authorization against the database inside the transaction, so a lock
    /// or a permission change can never be bypassed by a queued operation.
    /// </summary>
    public sealed partial class SessionManager : IDisposable
    {
        /// <summary>One Argon2id at a time per process: 64 MiB each must fit a 32-bit process on a 2 GB PC.</summary>
        private static readonly SemaphoreSlim KdfGate = new SemaphoreSlim(1, 1);

        private readonly object _gate = new object();
        private readonly InstallationPaths _paths;
        private readonly TrustStore _trust;
        private readonly IDeviceSignalSource _signals;
        private readonly IDeviceSecretProtector _dpapi;
        private readonly IClock _clock;
        private readonly SessionOptions _options;
        private readonly GuardKey _guard;
        private readonly LoginThrottle _throttle;
        private readonly PreUnlockJournal _journal;
        private readonly DataRootGuard _rootGuard;

        private LicenseCheck _license;
        private GenerationResolution _resolution;
        private OwnerProvisioning _pendingProvisioning;
        private Session _session;
        private long _generation;
        private long _lastActivity;
        private int _lockRequested;
        private AppState _state;

        public SessionManager(InstallationPaths paths, TrustStore trust, IDeviceSignalSource signals, IDeviceSecretProtector dpapi, IClock clock, SessionOptions options)
        {
            _paths = paths; _trust = trust; _signals = signals; _dpapi = dpapi; _clock = clock; _options = options ?? new SessionOptions();
            // Installation-wide exclusive guard first: nothing in the data root is read or written without it.
            _rootGuard = DataRootGuard.Acquire(paths.Root);
            try
            {
                _guard = new GuardKey(paths, dpapi);
                _throttle = new LoginThrottle(paths, _guard, clock);
                _journal = new PreUnlockJournal(paths, _guard, clock);
                CleanupIncompleteSetups();
                Refresh();
            }
            catch { _rootGuard.Dispose(); throw; }
        }

        public event EventHandler StateChanged;
        public event EventHandler<LockReason> Locked;

        public AppState State { get { lock (_gate) return _state; } }
        public LicenseCheck License => _license;
        public OwnerProvisioning PendingProvisioning => _pendingProvisioning;
        public InstallationPaths Paths => _paths;
        public TimeSpan InactivityTimeout => _options.InactivityTimeout;
        public bool HasSession { get { lock (_gate) return _session != null; } }

        /// <summary>Snapshot of the signed-in account (null when locked).</summary>
        public AccountRecord CurrentAccount { get { lock (_gate) return _session?.Account; } }
        public SessionToken Token { get { lock (_gate) return _session == null ? null : new SessionToken(_generation, _session.Account.Id); } }

        // ------------------------------------------------------------------ state

        public void Refresh()
        {
            lock (_gate)
            {
                _license = CheckInstalledLicense();
                var old = _state;
                _state = ComputeState();
                if (old != _state || _license != null) RaiseChanged();
            }
        }

        private AppState ComputeState()
        {
            if (_session != null)
            {
                // Precedence (PHASE-03A-DESIGN §18.3): license repair, password change, recovery-key confirmation, maintenance.
                if (_session.Mode == SessionMode.LicenseRepair) return AppState.LicenseRepairRequired;
                if (_session.Account.MustChangePassword) return AppState.PasswordChangeRequired;
                if (_session.RecoveryKeyPendingConfirmation) return AppState.RecoveryKeyConfirmationRequired;
                if (_session.Mode == SessionMode.Maintenance || _session.Rotation != null) return AppState.SecurityMaintenance;
                return AppState.Authenticated;
            }
            if (!LicenseAllowsSignIn()) return AppState.Unlicensed;
            if (Directory.Exists(_paths.InstallationDir) && !_paths.IsInitialized) return AppState.InvalidInstallation;
            if (!_paths.IsInitialized) return _pendingProvisioning != null ? AppState.ProvisioningRequired : AppState.LicensedNotInitialized;
            InstallationMarker marker;
            try { marker = InstallationMarker.Read(_paths.MarkerFile); }
            catch (Exception ex) when (ex is IOException || ex is LicenseFormatException || ex is FormatException) { return AppState.InvalidInstallation; }
            var res = GenerationResolver.Resolve(_paths, _guard);
            _resolution = res;
            if (!res.Ok) return AppState.InvalidInstallation;
            if (LoadDeviceSecrets(marker.InstallId).Count == 0) return AppState.RecoveryRequired;
            return AppState.Locked;
        }

        private LicenseCheck CheckInstalledLicense(bool applyBinding = true)
        {
            if (!File.Exists(_paths.LicenseFile)) return null;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(_paths.LicenseFile); }
            catch (IOException) { return new LicenseCheck { Status = LicenseStatus.Malformed, Detail = "unreadable" }; }
            var check = LicenseVerifier.Verify(bytes, _trust, _options.Edition, _options.Architecture, DeviceBinding.Claims(_signals.Read()));
            if (applyBinding && check.IsValid)
            {
                // A foreign or older license copied into the license folder by hand is not used by a bound installation.
                var anchor = ReadLicenseBinding();
                if (anchor != null && anchor.LicenseId != Guid.ParseExact(check.Claims.LicenseId, "D"))
                    return new LicenseCheck { Status = LicenseStatus.ForeignEntitlement, Claims = check.Claims, MatchedSignals = check.MatchedSignals, Detail = "installation bound to another license" };
                if (anchor != null && check.Claims.LicenseRevision < anchor.MaxRevision)
                    return new LicenseCheck { Status = LicenseStatus.Superseded, Claims = check.Claims, MatchedSignals = check.MatchedSignals, Detail = "revision below the bound revision" };
            }
            return check;
        }

        private void RaiseChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

        // ------------------------------------------------------------------ licensing

        /// <summary>Creates (or re-creates) the activation request. It contains no secrets and no school data.</summary>
        public byte[] GenerateActivationRequest(out ActivationRequest request)
        {
            var readings = _signals.Read();
            var claims = DeviceBinding.Claims(readings);
            request = ActivationRequest.Create(Guid.NewGuid(), _clock.UtcNow, _options.AppVersion, _options.Edition, _options.Architecture, Environment.OSVersion.Version, claims);
            var bytes = request.Serialize();
            AtomicFile.Write(_paths.PendingRequestFile, bytes);
            _journal.Append("activation.request", request.RequestId, "created");
            return bytes;
        }

        public ActivationRequest PendingRequest()
        {
            try { return File.Exists(_paths.PendingRequestFile) ? ActivationRequest.Parse(File.ReadAllBytes(_paths.PendingRequestFile)) : null; }
            catch (LicenseFormatException) { return null; }
        }

        /// <summary>
        /// Verifies and installs a license file. An invalid file never replaces a valid installed license, and a
        /// lower revision of the installed license (same license_id) never replaces the higher one. This
        /// anti-downgrade rule uses the installed license file only: it cannot detect a rollback of the whole
        /// data folder (LICENSING-ARCHITECTURE.md, review follow-up §10).
        /// </summary>
        public LicenseCheck ImportLicense(byte[] file)
        {
            var check = LicenseVerifier.Verify(file, _trust, _options.Edition, _options.Architecture, DeviceBinding.Claims(_signals.Read()));
            if (check.IsValid) check = ApplyEntitlementRules(check);
            _journal.Append(AuditKinds.LicenseImport, check.Claims?.LicenseId, check.Status.ToString());
            if (check.IsValid)
            {
                lock (_gate)
                {
                    var s = _session;
                    if (_paths.IsInitialized && s != null && s.Account.IsActiveOwner && !s.Frozen && s.Rotation == null)
                        check = ImportLicenseSignedIn(s, file, check);
                    else if (_paths.IsInitialized)
                    {
                        // Initialized installation without an authoritative floor at hand: stage only; the valid installed
                        // file is never replaced before the encrypted floor accepts the candidate at the next sign-in (§18.8).
                        AtomicFile.Write(PendingLicenseFile, file);
                        check.Staged = true;
                    }
                    else
                    {
                        AtomicFile.Write(_paths.LicenseFile, file);
                        AdvanceLicenseBinding(check.Claims);
                    }
                    _state = ComputeState();
                }
                Refresh();
            }
            return check;
        }

        /// <summary>
        /// Entitlement rules for a signature- and hardware-valid license (LICENSING-ARCHITECTURE.md §6a):
        /// an initialized installation accepts only its own license_id (re-import of the same revision is
        /// idempotent, a higher revision replaces it), never an older revision known locally and never a
        /// foreign license_id. The bound id comes from the database while signed in, otherwise from the
        /// MAC-protected binding anchor. Before setup any valid license may be installed.
        /// </summary>
        private LicenseCheck ApplyEntitlementRules(LicenseCheck check)
        {
            var newId = Guid.ParseExact(check.Claims.LicenseId, "D");
            Guid? bound = null;
            long maxRevision = 0;
            if (_paths.IsInitialized)
            {
                lock (_gate)
                    if (_session != null) bound = AccountStore.Installation(_session.Connection)?.LicenseId;
                var anchor = ReadLicenseBinding();
                if (anchor != null && (bound == null || anchor.LicenseId == bound.Value)) { bound = anchor.LicenseId; maxRevision = anchor.MaxRevision; }
            }
            var installed = CheckInstalledLicense(applyBinding: false);
            // Anchor missing or unverifiable before sign-in (deleted, tampered, or the guard key changed): a
            // currently valid installed license of this initialized installation is the provisional binding, so a
            // foreign license cannot replace a working one. When no valid license is installed (Windows reinstall,
            // replaced PC) any valid license may still be imported; the database decides at sign-in and recovery.
            if (_paths.IsInitialized && !bound.HasValue && installed != null && installed.IsValid)
                bound = Guid.ParseExact(installed.Claims.LicenseId, "D");
            if (installed != null && installed.IsValid && Guid.ParseExact(installed.Claims.LicenseId, "D") == newId)
                maxRevision = Math.Max(maxRevision, installed.Claims.LicenseRevision);
            if (bound.HasValue && bound.Value != newId)
                return new LicenseCheck { Status = LicenseStatus.ForeignEntitlement, Claims = check.Claims, MatchedSignals = check.MatchedSignals, Detail = "installation bound to another license" };
            if (check.Claims.LicenseRevision < maxRevision)
                return new LicenseCheck { Status = LicenseStatus.Superseded, Claims = check.Claims, MatchedSignals = check.MatchedSignals,
                    Detail = "revision " + check.Claims.LicenseRevision + " < installed " + maxRevision };
            return check;
        }

        /// <summary>
        /// Called after a successful credential check found that the installed license is not the database
        /// entitlement. When the pre-unlock anchor is missing or unverifiable, it is re-created from the
        /// authoritative database binding, so the original license can be imported again before sign-in and the
        /// foreign one is refused. The revision floor restarts at 1: the database stores no revision (documented).
        /// </summary>
        private void RestoreLicenseAnchorFromDatabase(Guid installId, Guid licenseId)
        {
            if (ReadLicenseBinding() != null) return;
            long floor = 1;
            lock (_gate) if (_session != null) floor = Math.Max(1, GenerationStore.Read(_session.Connection).LicenseMaxRevision);
            try { new LicenseBinding { InstallId = installId, LicenseId = licenseId, MaxRevision = floor }.Write(_paths, _guard); }
            catch (IOException) { } // the database binding stays authoritative
        }

        private LicenseBinding ReadLicenseBinding()
        {
            if (!_paths.IsInitialized) return null;
            try { return LicenseBinding.Read(_paths, _guard, InstallationMarker.Read(_paths.MarkerFile).InstallId); }
            catch (Exception ex) when (ex is IOException || ex is LicenseFormatException || ex is FormatException) { return null; }
        }

        /// <summary>
        /// Writes or raises the binding anchor, only when the bound id is known (from the database while signed
        /// in, or from an existing anchor) and equals this license. Caller holds _gate.
        /// </summary>
        private void AdvanceLicenseBinding(LicenseClaims claims)
        {
            if (!_paths.IsInitialized || claims == null) return;
            var id = Guid.ParseExact(claims.LicenseId, "D");
            Guid installId;
            Guid? bound;
            if (_session != null) { installId = _session.InstallId; bound = AccountStore.Installation(_session.Connection)?.LicenseId; }
            else { var anchor = ReadLicenseBinding(); if (anchor == null) return; installId = anchor.InstallId; bound = anchor.LicenseId; }
            if (bound != id) return;
            var current = LicenseBinding.Read(_paths, _guard, installId);
            var rev = Math.Max(claims.LicenseRevision, current != null && current.LicenseId == id ? current.MaxRevision : 0);
            if (current != null && current.LicenseId == id && current.MaxRevision == rev) return;
            try { new LicenseBinding { InstallId = installId, LicenseId = id, MaxRevision = rev }.Write(_paths, _guard); }
            catch (IOException) { } // the database binding stays authoritative
        }

        // ------------------------------------------------------------------ provisioning and setup

        public AuthOutcome LoadProvisioning(byte[] file)
        {
            lock (_gate)
            {
                if (_paths.IsInitialized) return AuthOutcome.Of(AuthResult.AlreadyInitialized);
                if (_license == null || !_license.IsValid) return AuthOutcome.Of(AuthResult.LicenseInvalid);
                OwnerProvisioning p;
                try { p = OwnerProvisioning.Verify(file, _trust, out var sig); if (p == null) return AuthOutcome.Of(AuthResult.InvalidProvisioning); }
                catch (Exception ex) when (ex is LicenseFormatException || ex is WrongProductException) { return AuthOutcome.Of(AuthResult.InvalidProvisioning); }
                var pending = PendingRequest();
                // Bound to this license and to the activation request generated on this computer.
                if (p.LicenseId != _license.Claims.LicenseId || p.RequestId != _license.Claims.RequestId || pending == null || pending.RequestId != p.RequestId)
                {
                    _journal.Append("provisioning.load", p.ProvisioningId, "stale-or-foreign");
                    return AuthOutcome.Of(AuthResult.StaleArtifact);
                }
                _pendingProvisioning = p;
                _state = ComputeState();
            }
            RaiseChanged();
            return AuthOutcome.Of(AuthResult.Success);
        }

        /// <summary>
        /// One-time, crash-safe first-run setup. Everything is built in a staging folder and published by a
        /// single folder rename; a failure deletes the staging folder and leaves no installation behind.
        /// </summary>
        public AuthOutcome CompleteSetup(string bootstrapCode, string newPassword)
        {
            OwnerProvisioning p;
            lock (_gate)
            {
                if (_paths.IsInitialized || Directory.Exists(_paths.InstallationDir)) return AuthOutcome.Of(AuthResult.AlreadyInitialized);
                p = _pendingProvisioning;
                if (p == null) return AuthOutcome.Of(AuthResult.WrongState);
                if (_license == null || !_license.IsValid) return AuthOutcome.Of(AuthResult.LicenseInvalid);
            }
            var wait = _throttle.RemainingWait("bootstrap");
            if (wait > TimeSpan.Zero) return new AuthOutcome { Result = AuthResult.Throttled, RetryAfter = wait };
            var secret = TypedCode.Decode(bootstrapCode, 20, TypedCode.BootstrapPurpose);
            if (secret == null) return AuthOutcome.Of(AuthResult.InvalidCode); // typing error: detected by the check value, not counted
            bool ok = p.VerifyBootstrapSecret(secret);
            Bytes.Wipe(secret);
            if (!ok)
            {
                _throttle.RecordFailure("bootstrap");
                _journal.Append(AuditKinds.BootstrapFailure, p.ProvisioningId, "wrong-code");
                return AuthOutcome.Of(AuthResult.InvalidCredentials);
            }
            var problem = PasswordPolicy.Check(newPassword, p.OwnerUsername, out var pw);
            if (problem != PasswordProblem.None) return new AuthOutcome { Result = AuthResult.PasswordPolicy, PasswordProblem = problem };
            if (!KdfGate.Wait(0)) { Bytes.Wipe(pw); return AuthOutcome.Of(AuthResult.Busy); }
            try
            {
                using (var setupLock = AcquireSetupLock())
                {
                    if (setupLock == null || _paths.IsInitialized || Directory.Exists(_paths.InstallationDir)) return AuthOutcome.Of(AuthResult.AlreadyInitialized);
                    var recoveryKey = CryptoRandom.Bytes(32);
                    try
                    {
                        var session = BuildInstallation(p, pw, recoveryKey, out var recoveryEnvelopeId);
                        _throttle.RecordSuccess("bootstrap");
                        if (File.Exists(_paths.PendingRequestFile)) File.Delete(_paths.PendingRequestFile); // provisioning is one-time
                        var code = TypedCode.Encode(recoveryKey, TypedCode.RecoveryKeyPurpose);
                        lock (_gate)
                        {
                            _pendingProvisioning = null;
                            StartSession(session);
                            // The setup key is already the active recovery key (recovery_confirmed = 0). If the process
                            // ends before the owner confirms it, the next owner sign-in requires a new key.
                            _session.RecoveryKeyPendingConfirmation = true;
                            _session.PendingRecovery = new PendingRecoveryKey(recoveryEnvelopeId, 1, LastGroup(code), alreadyActive: true);
                            AdvanceLicenseBinding(_license?.Claims);
                            _state = ComputeState();
                        }
                        FaultPoints.Hit(FaultPoints.RecoveryKeyBeforePresentation);
                        RaiseChanged();
                        return new AuthOutcome { Result = AuthResult.Success, RecoveryKeyCode = code };
                    }
                    finally { Bytes.Wipe(recoveryKey); }
                }
            }
            finally { Bytes.Wipe(pw); KdfGate.Release(); }
        }

        private Session BuildInstallation(OwnerProvisioning p, byte[] pw, byte[] recoveryKey, out Guid recoveryEnvelopeId)
        {
            var staging = Path.Combine(_paths.Root, "installation.staging-" + Guid.NewGuid().ToString("N"));
            var layout = new InstallationLayout(staging);
            var installId = Guid.NewGuid();
            var now = _clock.UtcNow;
            SqliteConnection c = null;
            LocalMasterKey lmk = null;
            try
            {
                Directory.CreateDirectory(layout.AccountsDir);
                Directory.CreateDirectory(layout.RecoveryDir);
                Directory.CreateDirectory(layout.DataDir);
                var device = DeviceSecret.CreateFile(layout.DeviceSecretFile, installId, _dpapi);
                lmk = LocalMasterKey.Generate();
                var ownerId = Guid.NewGuid();
                var envId = Guid.NewGuid();
                var recId = Guid.NewGuid();
                recoveryEnvelopeId = recId;
                File.WriteAllBytes(layout.AccountEnvelope(envId), KeyEnvelopeV2.WrapWithPasswordAndDevice(lmk, pw, device,
                    new EnvelopeBinding(ownerId, installId, envId, 1, EnvelopeBinding.HashUsername(p.OwnerUsername)), _options.Kdf));
                File.WriteAllBytes(layout.RecoveryEnvelope(recId), KeyEnvelopeV2.WrapWithRecoveryKey(lmk, recoveryKey, installId, recId, 1));
                Bytes.Wipe(device);

                c = EncryptedDatabase.Create(layout.Database, lmk.DatabaseKey());
                MigrationRunner.Migrate(c, MigrationRunner.Embedded());
                using (var tx = c.BeginTransaction(deferred: false))
                {
                    AccountStore.Exec(c, tx, "INSERT INTO installation_info(id, install_id, license_id, provisioning_id, created_utc, recovery_envelope_id, recovery_revision, recovery_confirmed, device_generation) VALUES (1,$i,$l,$p,$t,$r,1,0,1);",
                        ("$i", installId.ToString("D")), ("$l", p.LicenseId), ("$p", p.ProvisioningId), ("$t", AccountStore.Ts(now)), ("$r", recId.ToString("D")));
                    AccountStore.Insert(c, tx, new AccountRecord
                    {
                        Id = ownerId, Username = p.OwnerUsername, DisplayName = p.OwnerUsername, Role = AccountRole.Owner, Status = AccountStatus.Active,
                        EnvelopeId = envId, EnvelopeRevision = 1, MustChangePassword = false, AuthzVersion = 1, CreatedUtc = now,
                    }, null);
                    // The durable license floor starts with the verified license that this setup is bound to (§18.8).
                    if (_license != null && _license.IsValid && _license.Claims.LicenseId == p.LicenseId)
                        GenerationStore.InitializeLicenseFloor(c, tx, _license.Claims.LicenseRevision, _license.PayloadSha256);
                    AuditLog.Initialize(c, tx);
                    var audit = new AuditLog(c, lmk.AuditKey(), _clock);
                    audit.Append(AuditKinds.Setup, ownerId.ToString("D"), p.ProvisioningId, "success", "license " + p.LicenseId, tx: tx);
                    audit.Append(AuditKinds.AccountCreate, null, ownerId.ToString("D"), "owner", "provisioned", tx: tx);
                    tx.Commit();
                }
                EncryptedDatabase.Checkpoint(c);
                c.Dispose(); c = null;
                SqliteConnection.ClearAllPools();
                File.WriteAllBytes(layout.Marker, new InstallationMarker { InstallId = installId, CreatedUtc = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc) }.Serialize());
                FaultPoints.Hit(FaultPoints.SetupBeforePublish);
                Directory.Move(staging, _paths.InstallationDir); // the single publishing step
                FaultPoints.Hit(FaultPoints.SetupAfterPublish);

                var live = Generations.Legacy(_paths);
                try { new GenerationWitness { InstallId = installId, GenerationId = Generations.LegacyId, GenerationNumber = 1 }.Write(_paths, _guard); }
                catch (IOException) { } // rewritten from the database at the next sign-in
                var conn = EncryptedDatabase.Open(live.Database, lmk.DatabaseKey());
                var account = AccountStore.ById(conn, ownerId);
                var s = new Session(conn, lmk, account, installId, _clock) { Layout = live };
                lmk = null; // owned by the session now
                return s;
            }
            catch
            {
                c?.Dispose();
                SqliteConnection.ClearAllPools();
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
            finally { lmk?.Dispose(); }
        }

        private FileStream AcquireSetupLock()
        {
            Directory.CreateDirectory(_paths.Root);
            try { return new FileStream(_paths.SetupLockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
            catch (IOException) { return null; }
        }

        private void CleanupIncompleteSetups()
        {
            using (var l = AcquireSetupLock())
            {
                if (l == null) return; // another process is setting up
                foreach (var d in _paths.StagingDirs())
                    try { Directory.Delete(d, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        // ------------------------------------------------------------------ device secrets

        /// <summary>The device secret, plus a pending replacement left by an interrupted device re-binding.</summary>
        private List<byte[]> LoadDeviceSecrets(Guid installId)
        {
            var list = new List<byte[]>();
            foreach (var f in new[] { _paths.Installed.DeviceSecretFile, _paths.Installed.DeviceSecretFile + ".new" })
            {
                if (!File.Exists(f)) continue;
                try { list.Add(DeviceSecret.LoadFile(f, installId, _dpapi)); }
                catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException || ex is IOException) { }
            }
            return list;
        }

        /// <summary>The primary device secret only (null when unreadable or missing).</summary>
        private byte[] LoadPrimaryDeviceSecret(Guid installId)
        {
            var f = _paths.Installed.DeviceSecretFile;
            if (!File.Exists(f)) return null;
            try { return DeviceSecret.LoadFile(f, installId, _dpapi); }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException || ex is IOException) { return null; }
        }

        // ------------------------------------------------------------------ helpers shared by the partial files

        private static string ThrottleKey(string canonicalUsername) => "u:" + Bytes.ToHex(EnvelopeBinding.HashUsername(canonicalUsername ?? "")).Substring(0, 24);

        private IEnumerable<(string path, EnvelopeBinding binding, byte[] bytes)> AccountEnvelopeCandidates(GenerationLayout layout, byte[] usernameHash)
        {
            var dir = layout.AccountsDir;
            if (!Directory.Exists(dir)) yield break;
            var found = new List<(string, EnvelopeBinding, byte[])>();
            foreach (var f in Directory.GetFiles(dir, "*.pnke"))
            {
                byte[] bytes;
                try { bytes = File.ReadAllBytes(f); } catch (IOException) { continue; }
                EnvelopeBinding b;
                try { b = KeyEnvelopeV2.PeekBinding(bytes, out var kind); if (kind != KeyEnvelopeKind.PasswordAndDevice) continue; }
                catch (MalformedDataException) { continue; }
                if (Bytes.FixedTimeEquals(b.UsernameHash, usernameHash)) found.Add((f, b, bytes));
            }
            foreach (var x in found.OrderByDescending(x => x.Item2.Revision).Take(3)) yield return x;
        }

        private void Audit(string kind, string actor, string subject, string outcome, string detail = null)
        {
            var s = _session;
            if (s == null) { _journal.Append(kind, subject, outcome); return; }
            s.Audit.Append(kind, actor, subject, outcome, detail);
        }

        public void Dispose()
        {
            lock (_gate) { EndSession(LockReason.Logout, raise: false); DiscardAmbiguous(); }
            _rootGuard.Dispose();
        }
    }

    /// <summary>
    /// A recovery key that was generated and shown but is not yet authoritative (RECOVERY-POLICY.md §4). Only
    /// its envelope id, revision and the last group of the code are kept, never the key itself.
    /// </summary>
    internal sealed class PendingRecoveryKey
    {
        public PendingRecoveryKey(Guid envelopeId, long revision, string lastGroup, bool alreadyActive)
        { EnvelopeId = envelopeId; Revision = revision; LastGroup = lastGroup; AlreadyActive = alreadyActive; }
        public Guid EnvelopeId { get; }
        public long Revision { get; }
        public string LastGroup { get; }
        /// <summary>True only for the setup key, which is the installation's first and only recovery envelope.</summary>
        public bool AlreadyActive { get; }
    }

    internal sealed class Session : IDisposable
    {
        public Session(SqliteConnection c, LocalMasterKey lmk, AccountRecord account, Guid installId, IClock clock)
        {
            Connection = c; Lmk = lmk; Account = account; InstallId = installId; _clock = clock;
            AuditKey = lmk.AuditKey();
            Audit = new AuditLog(c, AuditKey, clock);
            Cancellation = new CancellationTokenSource();
        }

        public SqliteConnection Connection { get; private set; }
        public LocalMasterKey Lmk { get; private set; }
        public AccountRecord Account { get; set; }
        public Guid InstallId { get; }
        public byte[] AuditKey { get; private set; }
        public AuditLog Audit { get; set; }
        public CancellationTokenSource Cancellation { get; }
        public bool RecoveryKeyPendingConfirmation { get; set; }
        public PendingRecoveryKey PendingRecovery { get; set; }
        /// <summary>The key generation this session unlocked (selected by the marker, verified against the database).</summary>
        public GenerationLayout Layout { get; set; }
        public SessionMode Mode { get; set; }
        public SessionNotice Notice { get; set; }
        public bool RetirementBlocked { get; set; }
        /// <summary>The selected generation is frozen by a running rotation or transfer: audit writes go to the pre-unlock journal.</summary>
        public bool Frozen { get; set; }
        internal RotationOperation Rotation { get; set; }
        internal ReauthTicket Ticket { get; set; }
        internal YearCorrectionGrant Correction { get; set; }

        private readonly IClock _clock;

        /// <summary>Closes the session's database handle (snapshot or backup of the main file). Caller holds the gate.</summary>
        public void CloseConnection() { Connection?.Dispose(); Connection = null; SqliteConnection.ClearAllPools(); }

        public void ReopenConnection(string database)
        {
            Connection = EncryptedDatabase.Open(database, Lmk.DatabaseKey());
            Audit = new AuditLog(Connection, AuditKey, _clock);
        }

        public void Dispose()
        {
            Cancellation.Cancel();
            Connection?.Dispose();
            Connection = null;
            SqliteConnection.ClearAllPools();
            Lmk?.Dispose();
            Lmk = null;
            Bytes.Wipe(AuditKey);
            AuditKey = null;
        }
    }
}
