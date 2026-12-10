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
    public enum InterruptedGenerationResult
    {
        Success,
        /// <summary>The installation is not in the exact ambiguous state; nothing was checked.</summary>
        NotAvailable,
        /// <summary>A recovery key or the successor username is wrong (not further distinguished).</summary>
        InvalidCredentials,
        InvalidCode, Throttled, Busy, LicenseInvalid, PasswordPolicy, WrongState,
        /// <summary>Both keys opened their generations, but lineage, content or authority could not be proven. Fail closed.</summary>
        Refused,
        /// <summary>The validated request expired, was cancelled or was invalidated by a lock.</summary>
        Expired,
        /// <summary>The marker could not be replaced; nothing was committed (or the marker became unreadable: fail closed).</summary>
        CommitFailed,
        /// <summary>The target generation is committed and selected, but the successor's recovery sign-in did not finish yet.</summary>
        CommittedRecoveryPending,
    }

    /// <summary>Non-sensitive description of a validated interrupted operation (shown only after both keys were verified).</summary>
    public sealed class InterruptedGenerationSummary
    {
        public string OperationKind { get; internal set; }
        public long SourceGenerationNumber { get; internal set; }
        public long TargetGenerationNumber { get; internal set; }
        public string SuccessorUsername { get; internal set; }
    }

    public sealed class InterruptedGenerationOutcome
    {
        public InterruptedGenerationResult Result { get; internal set; }
        public TimeSpan RetryAfter { get; internal set; }
        public PasswordProblem PasswordProblem { get; internal set; }
        public InterruptedGenerationSummary Summary { get; internal set; }
        /// <summary>Result of the successor's standard recovery after the commit.</summary>
        public AuthResult RecoveryResult { get; internal set; }
        /// <summary>The replacement recovery key issued by the standard recovery, shown once.</summary>
        public string RecoveryKeyCode { get; internal set; }
        public bool Ok => Result == InterruptedGenerationResult.Success;
        internal static InterruptedGenerationOutcome Of(InterruptedGenerationResult r) => new InterruptedGenerationOutcome { Result = r };
    }

    /// <summary>
    /// Restricted recovery coordinator for the ambiguous S3′ state (ADR-P3A-05, D-3A-11). Never a session: no business
    /// permission, account management, export, backup or navigation is reachable through it. The only durable writes are
    /// the reviewed P7 marker replace and the P7a witness, after both recovery keys, the lineage of the authenticated
    /// source and target rows, both generations' content and the license entitlement were verified and the successor
    /// confirmed. RK_G establishes provenance only; LMK_G is wiped as soon as the comparison ends and is never kept.
    /// </summary>
    public sealed partial class SessionManager
    {
        /// <summary>Upper bound of entries read from installation\generations (candidate enumeration).</summary>
        private const int MaxGenerationEntries = 64;

        /// <summary>Tables a rotation or transfer is allowed to change (P3); every other table must be logically identical in G and G′.</summary>
        private static readonly string[] SecurityTables =
            { "installation_info", "account", "account_permission", "audit_event", "audit_state", "audit_segment", "audit_catalog", "rotation_operation" };

        private static readonly string[] CompletableTargetStates = { "confirmed", "committed", "retiring" };

        private sealed class AmbiguousContext
        {
            public byte[] TargetKey; public string Successor; public Guid InstallId; public Guid OpId; public string Kind;
            public string SourceId; public long SourceNumber; public string TargetId; public long TargetNumber;
            public long IssuedMono; public long LockEpoch;
            public void Wipe() { Bytes.Wipe(TargetKey); TargetKey = null; }
        }

        private AmbiguousContext _ambiguous;
        private long _lockEpoch;

        /// <summary>Caller holds _gate.</summary>
        private void DiscardAmbiguous()
        {
            _ambiguous?.Wipe();
            _ambiguous = null;
        }

        /// <summary>
        /// Pre-unlock hint (non-sensitive, attacker-influenced and therefore never authority): the marker's generation
        /// resolves, the witness is absent or unverifiable, and exactly one other final-name generation directory exists.
        /// </summary>
        public bool InterruptedGenerationCompletionAvailable
        {
            get
            {
                lock (_gate)
                {
                    if (_session != null || !_paths.IsInitialized) return false;
                    return FindAmbiguousCandidate(GenerationResolver.Resolve(_paths, _guard)) != null;
                }
            }
        }

        /// <summary>
        /// The single candidate target directory, or null. Bounded enumeration; only strict generation ids; any staging
        /// directory, unknown entry, reparse point or second candidate makes the state not completable.
        /// </summary>
        private GenerationLayout FindAmbiguousCandidate(GenerationResolution res)
        {
            if (res == null || !res.Ok || res.Witness != null) return null;
            var dir = Generations.GenerationsDir(_paths);
            try
            {
                if (!Directory.Exists(dir) || !SafePaths.IsRealDirectoryUnder(_paths.InstallationDir, dir)) return null;
                var entries = Directory.EnumerateFileSystemEntries(dir).Take(MaxGenerationEntries + 1).ToList();
                if (entries.Count > MaxGenerationEntries) return null;
                string found = null;
                foreach (var e in entries)
                {
                    var name = Path.GetFileName(e);
                    if (!res.Layout.IsLegacy && name == res.Layout.Id) continue;
                    if (!Generations.IsValidGenerationId(name) || !SafePaths.IsRealDirectoryUnder(_paths.InstallationDir, e)) return null;
                    if (found != null) return null;
                    found = name;
                }
                return found == null ? null : Generations.Final(_paths, found, 0);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        /// <summary>
        /// Step A1 (ADR-P3A-05): authenticates RK_G against the selected generation and RK′ against the single candidate,
        /// then proves lineage and content. Writes nothing except the failure throttle and the pre-unlock journal. On
        /// success a short-lived restricted context (RK′ only) waits for the successor's explicit confirmation.
        /// </summary>
        public InterruptedGenerationOutcome ValidateInterruptedGeneration(string sourceRecoveryCode, string successorUsername, string targetRecoveryCode)
        {
            lock (_gate)
            {
                DiscardAmbiguous();
                if (_session != null) return InterruptedGenerationOutcome.Of(InterruptedGenerationResult.WrongState);
                if (!_paths.IsInitialized) return InterruptedGenerationOutcome.Of(InterruptedGenerationResult.NotAvailable);
                if (!LicenseAllowsSignIn()) return InterruptedGenerationOutcome.Of(InterruptedGenerationResult.LicenseInvalid);
            }
            var wait = _throttle.RemainingWait("recovery");
            if (wait > TimeSpan.Zero) return new InterruptedGenerationOutcome { Result = InterruptedGenerationResult.Throttled, RetryAfter = wait };
            var canonical = Usernames.Canonicalize(successorUsername);
            var rkS = TypedCode.Decode(sourceRecoveryCode, 32, TypedCode.RecoveryKeyPurpose);
            var rkT = TypedCode.Decode(targetRecoveryCode, 32, TypedCode.RecoveryKeyPurpose);
            if (rkS == null || rkT == null) { Bytes.Wipe(rkS); Bytes.Wipe(rkT); return InterruptedGenerationOutcome.Of(InterruptedGenerationResult.InvalidCode); }
            if (!KdfGate.Wait(0)) { Bytes.Wipe(rkS); Bytes.Wipe(rkT); return InterruptedGenerationOutcome.Of(InterruptedGenerationResult.Busy); }
            LocalMasterKey lmkS = null, lmkT = null;
            try
            {
                var res = GenerationResolver.Resolve(_paths, _guard);
                var cand = FindAmbiguousCandidate(res);
                if (cand == null) { _journal.Append(AuditKinds.RotationRecovered, "generation", "ambiguous-completion-not-available"); return InterruptedGenerationOutcome.Of(InterruptedGenerationResult.NotAvailable); }
                var installId = res.Marker.InstallId;
                lmkS = UnwrapRecovery(res.Layout.RecoveryDir, rkS, installId, out var bS);
                lmkT = UnwrapRecovery(cand.RecoveryDir, rkT, installId, out var bT);
                if (lmkS == null || lmkT == null || canonical == null)
                {
                    _throttle.RecordFailure("recovery");
                    _journal.Append(AuditKinds.RecoveryFailure, "generation", "ambiguous-completion-wrong-key");
                    return InterruptedGenerationOutcome.Of(InterruptedGenerationResult.InvalidCredentials);
                }
                var why = ProveLineage(res, cand, lmkS, bS, lmkT, bT, canonical, out var lineage);
                if (why != null)
                {
                    _throttle.RecordFailure("recovery");
                    _journal.Append(AuditKinds.RecoveryFailure, "generation", "ambiguous-completion-refused: " + why);
                    return InterruptedGenerationOutcome.Of(why == "successor" ? InterruptedGenerationResult.InvalidCredentials
                        : why == "license" ? InterruptedGenerationResult.LicenseInvalid : InterruptedGenerationResult.Refused);
                }
                _throttle.RecordSuccess("recovery");
                lock (_gate)
                {
                    if (_session != null) return InterruptedGenerationOutcome.Of(InterruptedGenerationResult.WrongState);
                    DiscardAmbiguous();
                    lineage.TargetKey = (byte[])rkT.Clone();
                    lineage.Successor = canonical;
                    lineage.IssuedMono = _clock.MonotonicMilliseconds;
                    lineage.LockEpoch = _lockEpoch;
                    _ambiguous = lineage;
                }
                _journal.Append(AuditKinds.RotationRecovered, lineage.OpId.ToString("D"), "ambiguous-completion-validated");
                return new InterruptedGenerationOutcome
                {
                    Result = InterruptedGenerationResult.Success,
                    Summary = new InterruptedGenerationSummary
                    {
                        OperationKind = lineage.Kind, SourceGenerationNumber = lineage.SourceNumber, TargetGenerationNumber = lineage.TargetNumber, SuccessorUsername = canonical,
                    },
                };
            }
            finally
            {
                lmkS?.Dispose(); lmkT?.Dispose();
                SqliteConnection.ClearAllPools();
                Bytes.Wipe(rkS); Bytes.Wipe(rkT);
                KdfGate.Release();
            }
        }

        private static LocalMasterKey UnwrapRecovery(string recoveryDir, byte[] rk, Guid installId, out EnvelopeBinding binding)
        {
            binding = null;
            if (!Directory.Exists(recoveryDir)) return null;
            foreach (var f in Directory.GetFiles(recoveryDir, "*.pnke").Take(MaxGenerationEntries))
            {
                if (!SafePaths.IsRegularFile(f)) continue;
                try { return KeyEnvelopeV2.UnwrapWithRecoveryKey(File.ReadAllBytes(f), rk, installId, out binding); }
                catch (AuthenticationFailedException) { }
                catch (MalformedDataException) { }
                catch (IOException) { }
            }
            return null;
        }

        /// <summary>
        /// Null when the authenticated source row of G and the authenticated target row of the candidate describe the same
        /// operation, both generations verify, the business content is identical and the successor is the candidate's
        /// Owner; otherwise a short reason (no secret, no record content). The connections are closed before returning.
        /// </summary>
        private string ProveLineage(GenerationResolution res, GenerationLayout cand, LocalMasterKey lmkS, EnvelopeBinding bS,
            LocalMasterKey lmkT, EnvelopeBinding bT, string successor, out AmbiguousContext lineage)
        {
            lineage = null;
            SqliteConnection cS = null, cT = null;
            try
            {
                cS = OpenVerified(res.Layout.Database, lmkS);
                cT = OpenVerified(cand.Database, lmkT);
                if (cS == null || cT == null) return "database";
                if (MigrationRunner.CurrentVersion(cS) != MigrationRunner.CurrentVersion(cT)) return "schema";
                var installId = res.Marker.InstallId;

                // Source generation G: the selected generation, frozen by exactly one operation that names this candidate.
                var infoS = AccountStore.Installation(cS);
                var gS = GenerationStore.Read(cS);
                if (infoS == null || gS == null || infoS.InstallId != installId || infoS.RecoveryEnvelopeId != bS.EnvelopeId || infoS.RecoveryRevision != bS.Revision) return "source-binding";
                if (VerifySelectedGeneration(cS, res) != null) return "source-generation";
                var sources = GenerationStore.All(cS).Where(r => r.Role == "source").ToList();
                if (sources.Count != 1) return "source-row";
                var src = sources[0];
                if (src.State != "preparing" || src.InstallId != installId || src.SourceGenerationId != gS.GenerationId || src.SourceGenerationNumber != gS.GenerationNumber
                    || src.TargetGenerationId != cand.Id || src.TargetGenerationNumber != gS.GenerationNumber + 1 || (src.Kind != "rotation" && src.Kind != "transfer"))
                    return "source-row";
                if (AccountStore.ActiveOwnerCount(cS, null) != 1) return "source-owner";
                var ownerS = AccountStore.All(cS).Single(a => a.IsActiveOwner);
                if (ownerS.Id != src.InitiatorId) return "source-owner";
                var auditS = new AuditLog(cS, lmkS.AuditKey(), _clock);
                if (!auditS.Verify().Intact) return "source-audit";
                auditS.Head(out long headSeq, out byte[] headMac);
                var digestS = DatabaseDigest.Compute(cS, SecurityTables);

                // Candidate G′: confirmed (or later) target of exactly that operation, sealed from G's actual audit head.
                var infoT = AccountStore.Installation(cT);
                var gT = GenerationStore.Read(cT);
                if (infoT == null || gT == null || infoT.InstallId != installId || infoT.RecoveryEnvelopeId != bT.EnvelopeId || infoT.RecoveryRevision != bT.Revision || !infoT.RecoveryConfirmed)
                    return "target-binding";
                if (gT.GenerationId != cand.Id || gT.GenerationNumber != src.TargetGenerationNumber) return "target-generation";
                var rowsT = GenerationStore.All(cT);
                if (rowsT.Count != 1) return "target-row";
                var t = rowsT[0];
                if (t.Role != "target" || !t.SameIdentity(src) || !CompletableTargetStates.Contains(t.State)) return "target-row";
                if (t.SealedHeadSeq != headSeq || t.SealedHeadMac == null || !Bytes.FixedTimeEquals(t.SealedHeadMac, headMac)) return "lineage-seal";
                if (AccountStore.ActiveOwnerCount(cT, null) != 1) return "target-owner";
                var ownerT = AccountStore.All(cT).Single(a => a.IsActiveOwner);
                var expectedOwner = src.Kind == "transfer" ? src.RecipientId : src.InitiatorId;
                if (expectedOwner == null || ownerT.Id != expectedOwner.Value) return "target-owner";
                if (src.Kind == "transfer")
                {
                    var outgoing = AccountStore.ById(cT, src.InitiatorId);
                    if (outgoing == null || outgoing.Status != AccountStatus.Disabled || outgoing.EnvelopeId.HasValue) return "target-owner";
                }
                if (!new AuditLog(cT, lmkT.AuditKey(), _clock).Verify().Intact) return "target-audit";
                if (DatabaseDigest.Compute(cT, SecurityTables) != digestS) return "records";
                if (infoT.LicenseId != infoS.LicenseId || gT.LicenseMaxRevision < gS.LicenseMaxRevision) return "license-floor";
                if (!EntitlementPresent(infoT.LicenseId)) return "license";
                if (!string.Equals(ownerT.Username, successor, StringComparison.Ordinal)) return "successor";
                lineage = new AmbiguousContext
                {
                    InstallId = installId, OpId = src.OpId, Kind = src.Kind, SourceId = gS.GenerationId, SourceNumber = gS.GenerationNumber,
                    TargetId = gT.GenerationId, TargetNumber = gT.GenerationNumber,
                };
                return null;
            }
            catch (Exception ex) when (ex is SqliteException || ex is MigrationException || ex is DatabaseKeyException || ex is StorageSecurityException
                                       || ex is InvalidOperationException || ex is FormatException || ex is IOException)
            { return "database"; }
            finally { cS?.Dispose(); cT?.Dispose(); SqliteConnection.ClearAllPools(); }
        }

        /// <summary>Opens a generation database at the current schema (checksums verified, nothing applied) with page integrity and foreign keys intact.</summary>
        private static SqliteConnection OpenVerified(string database, LocalMasterKey lmk)
        {
            if (!File.Exists(database)) return null;
            var c = EncryptedDatabase.Open(database, lmk.DatabaseKey());
            try
            {
                // Verified without writing. Both generations may still be at an older supported schema (an operation interrupted
                // by an earlier release); the caller requires equal versions, and the upgrade runs after the completion settles G′.
                if (MigrationRunner.VerifyApplied(c, MigrationRunner.Embedded()) < SecuritySchemaVersion) { c.Dispose(); return null; }
                if (Sql1(c, "PRAGMA integrity_check;") != "ok" || Sql1(c, "SELECT count(*) FROM pragma_foreign_key_check;") != "0") { c.Dispose(); return null; }
                return c;
            }
            catch { c.Dispose(); throw; }
        }

        /// <summary>The installed license, or a valid pending reissue, verifies for this computer and carries the installation's entitlement.</summary>
        private bool EntitlementPresent(Guid licenseId)
        {
            var installed = CheckInstalledLicense(applyBinding: false);
            if (installed != null && installed.IsValid && Guid.ParseExact(installed.Claims.LicenseId, "D") == licenseId) return true;
            var pending = PendingRawCheck();
            return pending != null && pending.IsValid && Guid.ParseExact(pending.Claims.LicenseId, "D") == licenseId;
        }

        /// <summary>
        /// Steps A2-A5 (ADR-P3A-05): the successor's explicit confirmation with a new password. Admission under the gate
        /// re-checks the context and the on-disk state, then the reviewed P7 marker replace and P7a witness commit the
        /// candidate. The coordinator then forgets everything and the standard Owner recovery authenticates the successor
        /// again against the now-selected generation (re-binding, new password, replacement recovery key, maintenance).
        /// </summary>
        public InterruptedGenerationOutcome CompleteInterruptedGeneration(string newPassword)
        {
            AmbiguousContext ctx;
            lock (_gate)
            {
                ctx = _ambiguous;
                if (ctx == null || _session != null) return InterruptedGenerationOutcome.Of(InterruptedGenerationResult.WrongState);
                if (AmbiguousExpired(ctx)) { DiscardAmbiguous(); return InterruptedGenerationOutcome.Of(InterruptedGenerationResult.Expired); }
            }
            var problem = PasswordPolicy.Check(newPassword, ctx.Successor, out var pw);
            if (problem != PasswordProblem.None) return new InterruptedGenerationOutcome { Result = InterruptedGenerationResult.PasswordPolicy, PasswordProblem = problem };
            if (!KdfGate.Wait(0)) { Bytes.Wipe(pw); return InterruptedGenerationOutcome.Of(InterruptedGenerationResult.Busy); }
            byte[] rk = null;
            try
            {
                lock (_gate)
                {
                    if (_ambiguous != ctx || _session != null || AmbiguousExpired(ctx)) { DiscardAmbiguous(); return InterruptedGenerationOutcome.Of(InterruptedGenerationResult.Expired); }
                    _ambiguous = null; // single use from here on
                    // Admission: the on-disk state is still the validated ambiguous state, and the held key still opens the same target.
                    var res = GenerationResolver.Resolve(_paths, _guard);
                    var cand = FindAmbiguousCandidate(res);
                    if (cand == null || cand.Id != ctx.TargetId || res.Marker.InstallId != ctx.InstallId || res.Marker.GenerationId != ctx.SourceId || res.Marker.GenerationNumber != ctx.SourceNumber
                        || !TargetStillMatches(cand, ctx))
                    {
                        ctx.Wipe();
                        _journal.Append(AuditKinds.RecoveryFailure, ctx.OpId.ToString("D"), "ambiguous-completion-refused: changed before admission");
                        return InterruptedGenerationOutcome.Of(InterruptedGenerationResult.Refused);
                    }
                    _journal.Append(AuditKinds.RotationRecovered, ctx.OpId.ToString("D"), "ambiguous-completion-admitted");
                    FaultPoints.Hit(FaultPoints.AmbiguousAfterAdmission);
                    // A3 (P7 protocol): commit point. A failed replace is never assumed either way: the marker is read back.
                    var marker = new InstallationMarker { InstallId = res.Marker.InstallId, CreatedUtc = res.Marker.CreatedUtc, GenerationId = ctx.TargetId, GenerationNumber = ctx.TargetNumber };
                    try { DurableFile.Replace(_paths.MarkerFile, marker.Serialize()); }
                    catch (IOException)
                    {
                        bool committed;
                        try { committed = InstallationMarker.Read(_paths.MarkerFile).GenerationId == ctx.TargetId; }
                        catch (Exception ex) when (ex is IOException || ex is LicenseFormatException || ex is FormatException || ex is OverflowException) { committed = false; }
                        if (!committed)
                        {
                            ctx.Wipe();
                            _journal.Append(AuditKinds.RecoveryFailure, ctx.OpId.ToString("D"), "ambiguous-completion-marker-not-replaced");
                            _state = ComputeState();
                            return InterruptedGenerationOutcome.Of(InterruptedGenerationResult.CommitFailed);
                        }
                    }
                    FaultPoints.Hit(FaultPoints.AmbiguousAfterMarker);
                    _journal.Append(AuditKinds.RotationRecovered, ctx.OpId.ToString("D"), "ambiguous-completion-committed");
                    // A4 (P7a): witness of the committed generation under the current guard key (best effort; rewritten at sign-in).
                    try { new GenerationWitness { InstallId = ctx.InstallId, GenerationId = ctx.TargetId, GenerationNumber = ctx.TargetNumber, OpId = ctx.OpId.ToString("N") }.Write(_paths, _guard); }
                    catch (IOException) { }
                    FaultPoints.Hit(FaultPoints.AmbiguousAfterWitness);
                    rk = ctx.TargetKey; ctx.TargetKey = null;
                    _state = ComputeState();
                }
            }
            finally
            {
                if (rk == null) Bytes.Wipe(pw);
                KdfGate.Release();
            }
            RaiseChanged();
            // A5: the restricted authorization has ended. Fresh, independent authentication of the successor through the
            // standard recovery against the selected generation. RK′ stays valid until its replacement is confirmed.
            var r = RecoverOwnerCore(ctx.Successor, rk, pw);
            return new InterruptedGenerationOutcome
            {
                Result = r.Ok ? InterruptedGenerationResult.Success : InterruptedGenerationResult.CommittedRecoveryPending,
                RecoveryResult = r.Result, RecoveryKeyCode = r.RecoveryKeyCode, RetryAfter = r.RetryAfter,
            };
        }

        /// <summary>Discards a validated but unconfirmed completion (nothing was written).</summary>
        public void CancelInterruptedGeneration()
        {
            lock (_gate) DiscardAmbiguous();
        }

        private bool AmbiguousExpired(AmbiguousContext ctx)
            => ctx.LockEpoch != _lockEpoch || _clock.MonotonicMilliseconds - ctx.IssuedMono > (long)_options.InactivityTimeout.TotalMilliseconds;

        /// <summary>Caller holds _gate. The held RK′ still opens the candidate, whose target row is still the validated operation.</summary>
        private bool TargetStillMatches(GenerationLayout cand, AmbiguousContext ctx)
        {
            var lmk = UnwrapRecovery(cand.RecoveryDir, ctx.TargetKey, ctx.InstallId, out var b);
            if (lmk == null) return false;
            try
            {
                using (var c = EncryptedDatabase.Open(cand.Database, lmk.DatabaseKey()))
                {
                    var info = AccountStore.Installation(c);
                    var g = GenerationStore.Read(c);
                    var rows = GenerationStore.All(c);
                    return info != null && g != null && info.RecoveryEnvelopeId == b.EnvelopeId && info.RecoveryRevision == b.Revision && info.RecoveryConfirmed
                        && g.GenerationId == ctx.TargetId && g.GenerationNumber == ctx.TargetNumber
                        && rows.Count == 1 && rows[0].Role == "target" && rows[0].OpId == ctx.OpId && CompletableTargetStates.Contains(rows[0].State);
                }
            }
            catch (Exception ex) when (ex is SqliteException || ex is DatabaseKeyException || ex is StorageSecurityException || ex is IOException) { return false; }
            finally { lmk.Dispose(); SqliteConnection.ClearAllPools(); }
        }
    }
}
