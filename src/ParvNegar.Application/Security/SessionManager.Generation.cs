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
    /// <summary>Post-unlock state of a signed-in Owner (PHASE-03A-DESIGN §18.3, §18.8, §18.9).</summary>
    public enum MaintenanceStep { None, BackupOffer, Retirement, RetirementBlocked }

    public sealed class MaintenanceStatus
    {
        public MaintenanceStep Step { get; internal set; }
        public string OperationKind { get; internal set; }
        public long GenerationNumber { get; internal set; }
        /// <summary>The last backup attempt failed and the Owner has not chosen to continue yet.</summary>
        public bool BackupFailed { get; internal set; }
    }

    public sealed partial class SessionManager
    {
        // ------------------------------------------------------------------ pre-unlock license gate

        /// <summary>
        /// Sign-in is possible with a valid installed license, or (initialized installation) with a staged pending
        /// candidate that verifies for this hardware and product (§18.8 narrow exception). Caller holds _gate.
        /// </summary>
        private bool LicenseAllowsSignIn()
        {
            if (_license != null && _license.IsValid) return true;
            return _paths.IsInitialized && PendingLicenseCandidate() != null;
        }

        private string PendingLicenseFile => _paths.LicenseFile + ".pending";

        /// <summary>The staged license when it verifies (signature, product, edition, hardware) and is not foreign to the anchor; else null.</summary>
        private LicenseCheck PendingLicenseCandidate()
        {
            if (!File.Exists(PendingLicenseFile)) return null;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(PendingLicenseFile); } catch (IOException) { return null; }
            var check = LicenseVerifier.Verify(bytes, _trust, _options.Edition, _options.Architecture, DeviceBinding.Claims(_signals.Read()));
            if (!check.IsValid) return null;
            var anchor = ReadLicenseBinding();
            if (anchor != null && anchor.LicenseId != Guid.ParseExact(check.Claims.LicenseId, "D")) return null;
            return check;
        }

        // ------------------------------------------------------------------ generation authority after unlock

        /// <summary>Null when the opened database is the generation the marker selected and is not older than the witness (§18.1).</summary>
        private static string VerifySelectedGeneration(SqliteConnection c, GenerationResolution res)
        {
            var g = GenerationStore.Read(c);
            if (g == null) return "installation row missing";
            if (g.GenerationId != res.Marker.GenerationId || g.GenerationNumber != res.Marker.GenerationNumber) return "database generation differs from the marker";
            if (res.Witness != null && g.GenerationNumber < res.Witness.GenerationNumber) return "database generation older than the witness";
            var rows = GenerationStore.All(c);
            var source = rows.Count(r => r.Role == "source" && r.SourceGenerationId == g.GenerationId);
            var target = rows.Where(r => r.Role == "target" && r.TargetGenerationId == g.GenerationId).ToList();
            if (source > 1 || target.Count > 1 || (source == 1 && target.Count == 1 && target[0].State != "complete")) return "contradictory operation rows";
            if (target.Count == 1)
            {
                var t = target[0];
                if (t.InstallId != res.Marker.InstallId || t.TargetGenerationNumber != g.GenerationNumber) return "operation row bound to another generation";
                if (t.State == "prepared") return "unconfirmed generation selected";
            }
            return null;
        }

        /// <summary>True while the selected generation is frozen (source row) or not yet finished (target before complete).</summary>
        private static bool OperationPending(SqliteConnection c, string generationId)
            => GenerationStore.All(c).Any(r => (r.Role == "source" && r.SourceGenerationId == generationId)
                                             || (r.Role == "target" && r.TargetGenerationId == generationId && r.State != "complete"));

        /// <summary>Failure events go to the database unless the generation is frozen, then to the pre-unlock journal (§18.11).</summary>
        private void FailureAudit(SqliteConnection c, LocalMasterKey lmk, GenerationResolution res, string kind, string subject, string outcome, string detail)
        {
            if (OperationPending(c, res.Marker.GenerationId)) { _journal.Append(kind, subject, outcome); return; }
            new AuditLog(c, lmk.AuditKey(), _clock).Append(kind, null, subject, outcome, detail);
        }

        /// <summary>
        /// Sign-in steps after the credential check, in the approved precedence (§18.3): roll back an uncommitted
        /// operation (Owner), license gate (repair state), post-commit maintenance (Owner), witness, journal import,
        /// orphan cleanup. Caller holds _gate and has started <paramref name="s"/>.
        /// </summary>
        private AuthResult FinishSignIn(Session s, GenerationResolution res, bool rollbackDone = false)
        {
            var result = AuthResult.Success;
            if (!rollbackDone)
            {
                result = RollbackIfFrozen(s, res);
                if (result != AuthResult.Success && result != AuthResult.InterruptedOperationRolledBack) return result;
            }
            // Business schema upgrades are applied only now, after the generation is settled (never into a database whose
            // selection is still undecided, such as an ambiguous S3′ source). Transactional: a failure leaves the old version.
            try { MigrationRunner.Migrate(s.Connection, MigrationRunner.Embedded()); }
            catch (Exception ex) when (ex is MigrationException || ex is SqliteException)
            {
                Audit(AuditKinds.SecurityFailure, s.Account.Id.ToString("D"), "schema", "migration-failed", null);
                return AuthResult.Failed;
            }
            CloseLeftoverCorrections(s);
            var gate = LicenseGate(s);
            if (gate == AuthResult.LicenseInvalid) return gate;
            EvaluateMaintenance(s);
            WriteWitnessFromDatabase(s, res);
            ImportJournal();
            if (s.Mode == SessionMode.Normal) CleanupOrphanEnvelopes();
            return result;
        }

        /// <summary>Schema 3 holds every table that sign-in, recovery and generation checks read (accounts, installation, journal).</summary>
        internal const int SecuritySchemaVersion = 3;

        /// <summary>
        /// At open: verifies applied migrations (refuses a newer or altered schema) without writing, and brings a Phase 2 database
        /// up to the security schema that the checks below need. Later business migrations wait for <see cref="FinishSignIn"/>.
        /// </summary>
        private static void MigrateSecuritySchema(SqliteConnection c)
        {
            var all = MigrationRunner.Embedded();
            if (MigrationRunner.VerifyApplied(c, all) < SecuritySchemaVersion)
                MigrationRunner.Migrate(c, all.Take(SecuritySchemaVersion).ToList());
        }

        private void WriteWitnessFromDatabase(Session s, GenerationResolution res)
        {
            var g = GenerationStore.Read(s.Connection);
            var w = res.Witness;
            if (w != null && w.GenerationNumber == g.GenerationNumber && w.GenerationId == g.GenerationId) return;
            if (w == null && !(g.GenerationNumber == 1 && !GenerationStore.All(s.Connection).Any()))
                Audit(AuditKinds.SecurityFailure, null, "generation-witness", "missing", "re-created from generation " + g.GenerationNumber);
            try { new GenerationWitness { InstallId = s.InstallId, GenerationId = g.GenerationId, GenerationNumber = g.GenerationNumber }.Write(_paths, _guard); }
            catch (IOException) { } // rewritten at the next sign-in
        }

        // ------------------------------------------------------------------ rollback of an uncommitted operation (S1-S3)

        /// <summary>
        /// The selected generation holds an authenticated source row: the operation never committed (the marker still
        /// selects this generation). Roll back per D-3A-02: delete the exact staging and final target directories the
        /// row names (validated, expected content only), then the row. If a directory cannot be removed completely
        /// the row stays and the sign-in fails closed (retry later). Owner only; delegates were refused earlier.
        /// </summary>
        private AuthResult RollbackIfFrozen(Session s, GenerationResolution res)
        {
            var g = GenerationStore.Read(s.Connection);
            var src = GenerationStore.All(s.Connection).FirstOrDefault(r => r.Role == "source" && r.SourceGenerationId == g.GenerationId);
            if (src == null) return AuthResult.Success;
            // The generation is frozen (§18.11) until the rollback commits: a session that ends on a blocked rollback
            // records its lock or logout in the pre-unlock journal, never in the frozen database.
            s.Frozen = true;
            if (!s.Account.IsActiveOwner) return AuthResult.MaintenanceInProgress;
            if (!Generations.IsValidGenerationId(src.TargetGenerationId) || src.InstallId != s.InstallId) return AuthResult.GenerationInvalid;
            // A final-name target exists only after P6. Without a verified witness that still names this generation, a
            // commit cannot be ruled out (the marker alone proves nothing): fail closed, delete nothing (§18.1, §18.3).
            var finalTarget = Generations.Final(_paths, src.TargetGenerationId, src.TargetGenerationNumber);
            if (Directory.Exists(finalTarget.Dir) && (res.Witness == null || res.Witness.GenerationId != g.GenerationId || res.Witness.GenerationNumber != g.GenerationNumber))
            {
                _journal.Append(AuditKinds.RotationFailed, src.OpId.ToString("D"), "rollback-uncertain-commit");
                // Only the precise ambiguous state (witness absent, one real final-name target, no staging copy) is
                // reported as such; it can be resolved only by the explicit dual-key forward completion (ADR-P3A-05).
                return FindAmbiguousCandidate(res)?.Id == src.TargetGenerationId ? AuthResult.GenerationAmbiguous : AuthResult.GenerationInvalid;
            }
            FaultPoints.Hit(FaultPoints.RollbackBeforeDelete);
            bool clean = SafeDelete.Generation(_paths, Generations.Staging(_paths, src.TargetGenerationId, src.TargetGenerationNumber))
                      && SafeDelete.Generation(_paths, Generations.Final(_paths, src.TargetGenerationId, src.TargetGenerationNumber));
            if (!clean)
            {
                _journal.Append(AuditKinds.RotationFailed, src.OpId.ToString("D"), "rollback-incomplete");
                return AuthResult.GenerationInvalid;
            }
            FaultPoints.Hit(FaultPoints.RollbackAfterDelete);
            using (var tx = s.Connection.BeginTransaction(deferred: false))
            {
                GenerationStore.DeleteSource(s.Connection, tx, src.OpId);
                s.Audit.Append(AuditKinds.RotationFailed, s.Account.Id.ToString("D"), src.OpId.ToString("D"), "rolled-back", src.Kind + " interrupted before commit; previous recovery key stays valid", tx: tx);
                tx.Commit();
            }
            s.Frozen = false;
            s.Notice = SessionNotice.InterruptedOperationRolledBack;
            return AuthResult.InterruptedOperationRolledBack;
        }

        // ------------------------------------------------------------------ post-commit maintenance (S4-S6)

        private void EvaluateMaintenance(Session s)
        {
            if (s.Mode == SessionMode.LicenseRepair) return;
            var g = GenerationStore.Read(s.Connection);
            var t = GenerationStore.All(s.Connection).FirstOrDefault(r => r.Role == "target" && r.TargetGenerationId == g.GenerationId);
            if (t == null || t.State == "complete") { s.Mode = SessionMode.Normal; return; }
            s.Mode = SessionMode.Maintenance;
            if (t.State == "confirmed")
            {
                // S4a: the marker committed this generation but the process ended before P8. Roll forward.
                using (var tx = s.Connection.BeginTransaction(deferred: false))
                {
                    if (GenerationStore.SetTargetState(s.Connection, tx, t.OpId, "confirmed", "committed", "pending", _clock.UtcNow))
                        s.Audit.Append(AuditKinds.RotationRecovered, s.Account.Id.ToString("D"), t.OpId.ToString("D"), "rolled-forward", "commit verified after restart", tx: tx);
                    tx.Commit();
                }
            }
            else if (t.State == "retiring") TryRetire(s);
        }

        /// <summary>Current post-commit step of a signed-in Owner (None outside maintenance).</summary>
        public MaintenanceStatus GetMaintenanceStatus()
        {
            lock (_gate)
            {
                var s = _session;
                if (s == null || s.Mode != SessionMode.Maintenance) return new MaintenanceStatus { Step = MaintenanceStep.None };
                var g = GenerationStore.Read(s.Connection);
                var t = GenerationStore.All(s.Connection).FirstOrDefault(r => r.Role == "target" && r.TargetGenerationId == g.GenerationId);
                if (t == null) return new MaintenanceStatus { Step = MaintenanceStep.None };
                var step = t.State == "committed" ? MaintenanceStep.BackupOffer : s.RetirementBlocked ? MaintenanceStep.RetirementBlocked : MaintenanceStep.Retirement;
                return new MaintenanceStatus { Step = step, OperationKind = t.Kind, GenerationNumber = g.GenerationNumber, BackupFailed = t.BackupOffer == "failed" };
            }
        }

        /// <summary>Owner-only summary for the Security page (no secrets).</summary>
        public SecurityStatus GetSecurityStatus(SessionToken token)
        {
            lock (_gate)
            {
                var s = Demand(token, null);
                if (!s.Account.IsActiveOwner) throw new UnauthorizedOperationException(Permissions.RecoveryManage);
                var g = GenerationStore.Read(s.Connection);
                var info = AccountStore.Installation(s.Connection);
                return new SecurityStatus
                {
                    GenerationNumber = g.GenerationNumber, RecoveryConfirmed = info.RecoveryConfirmed, LicenseRevisionFloor = g.LicenseMaxRevision,
                    LicenseIdentityKnown = g.LicenseFloorState == 1,
                    AwaitingReEnrolment = AccountStore.All(s.Connection).Count(a => a.Status == AccountStatus.Active && !a.EnvelopeId.HasValue),
                };
            }
        }

        // ------------------------------------------------------------------ license floor gate (§18.8)

        /// <summary>
        /// Authoritative license check inside the encrypted database. Initializes the floor on the first schema-3
        /// sign-in from trusted evidence only, promotes an accepted pending candidate, refuses a foreign entitlement,
        /// and sends the Owner to LicenseRepairRequired (delegates are refused) when the installed license does not
        /// satisfy the floor. Caller holds _gate.
        /// </summary>
        private AuthResult LicenseGate(Session s)
        {
            var c = s.Connection;
            var info = AccountStore.Installation(c);
            var installed = CheckInstalledLicense(applyBinding: false);
            bool instSame = installed != null && installed.IsValid && Guid.ParseExact(installed.Claims.LicenseId, "D") == info.LicenseId;
            bool instForeign = installed != null && installed.IsValid && !instSame;
            var pending = PendingRawCheck();
            bool pendSame = pending != null && pending.IsValid && Guid.ParseExact(pending.Claims.LicenseId, "D") == info.LicenseId;
            if (pending != null && !pendSame) DiscardPendingLicense(s, pending.IsValid ? "foreign" : pending.Status.ToString());

            var g = GenerationStore.Read(c);
            if (g.LicenseFloorState == 0)
            {
                long revInst = instSame ? installed.Claims.LicenseRevision : 0;
                var anchor = ReadLicenseBinding();
                long revAnchor = anchor != null && anchor.LicenseId == info.LicenseId ? anchor.MaxRevision : 0;
                // Revision 1 is the minimum of every license: an anchor of 1 carries no ordering evidence (it is also the
                // placeholder that the Phase 2 anchor restore wrote), so it never blocks a verified candidate.
                if (revAnchor <= 1) revAnchor = 0;
                long floor = Math.Max(revInst, revAnchor);
                byte[] hash = revInst == floor && floor > 0 ? installed.PayloadSha256 : null;
                if (floor == 0 && pendSame) { floor = pending.Claims.LicenseRevision; hash = pending.PayloadSha256; }
                if (floor > 0)
                    using (var tx = c.BeginTransaction(deferred: false))
                    {
                        GenerationStore.InitializeLicenseFloor(c, tx, floor, hash);
                        s.Audit.Append(AuditKinds.LicenseFloor, s.Account.Id.ToString("D"), info.LicenseId.ToString("D"), hash != null ? "initialized" : "initialized-identity-unknown", "revision " + floor, tx: tx);
                        tx.Commit();
                    }
            }
            if (pendSame)
            {
                string r;
                using (var tx = c.BeginTransaction(deferred: false))
                {
                    r = GenerationStore.AdvanceLicenseFloor(c, tx, pending.Claims.LicenseRevision, pending.PayloadSha256);
                    s.Audit.Append(AuditKinds.LicenseFloor, s.Account.Id.ToString("D"), info.LicenseId.ToString("D"), "pending-" + r, "revision " + pending.Claims.LicenseRevision, tx: tx);
                    tx.Commit();
                }
                FaultPoints.Hit(FaultPoints.LicenseAfterFloorCommit);
                if (r == "accepted" || r == "unchanged")
                {
                    PromotePendingLicense();
                    installed = CheckInstalledLicense(applyBinding: false);
                    instSame = installed != null && installed.IsValid && Guid.ParseExact(installed.Claims.LicenseId, "D") == info.LicenseId;
                    instForeign = false;
                }
                else DiscardPendingLicense(s, r);
            }
            if (instForeign)
            {
                s.Audit.Append(AuditKinds.SecurityFailure, null, s.Account.Id.ToString("D"), "license-entitlement", "installed license is not this installation's entitlement");
                RestoreLicenseAnchorFromDatabase(s.InstallId, info.LicenseId);
                return AuthResult.LicenseInvalid;
            }
            string verdict = "missing";
            if (instSame)
                using (var tx = c.BeginTransaction(deferred: false))
                {
                    verdict = GenerationStore.AdvanceLicenseFloor(c, tx, installed.Claims.LicenseRevision, installed.PayloadSha256);
                    if (verdict != "unchanged") s.Audit.Append(AuditKinds.LicenseFloor, s.Account.Id.ToString("D"), info.LicenseId.ToString("D"), verdict, "revision " + installed.Claims.LicenseRevision, tx: tx);
                    tx.Commit();
                }
            WriteAnchorFromDatabase(s);
            _license = CheckInstalledLicense();
            if (verdict == "accepted" || verdict == "unchanged") { if (s.Mode == SessionMode.LicenseRepair) s.Mode = SessionMode.Normal; return AuthResult.Success; }
            if (!s.Account.IsActiveOwner) return AuthResult.LicenseInvalid;
            s.Mode = SessionMode.LicenseRepair;
            return AuthResult.Success;
        }

        private LicenseCheck PendingRawCheck()
        {
            if (!File.Exists(PendingLicenseFile)) return null;
            try { return LicenseVerifier.Verify(File.ReadAllBytes(PendingLicenseFile), _trust, _options.Edition, _options.Architecture, DeviceBinding.Claims(_signals.Read())); }
            catch (IOException) { return null; }
        }

        private void PromotePendingLicense()
        {
            DurableFile.Replace(_paths.LicenseFile, File.ReadAllBytes(PendingLicenseFile));
            FaultPoints.Hit(FaultPoints.LicenseAfterPromote);
            try { File.Delete(PendingLicenseFile); } catch (IOException) { }
        }

        private void DiscardPendingLicense(Session s, string why)
        {
            try { File.Delete(PendingLicenseFile); } catch (IOException) { }
            s.Audit.Append(AuditKinds.LicenseImport, s.Account.Id.ToString("D"), null, "pending-discarded", why);
        }

        /// <summary>The pre-unlock anchor is rebuilt from the authoritative floor (it never lowers it).</summary>
        private void WriteAnchorFromDatabase(Session s)
        {
            var info = AccountStore.Installation(s.Connection);
            var g = GenerationStore.Read(s.Connection);
            if (g.LicenseMaxRevision < 1) return;
            var current = LicenseBinding.Read(_paths, _guard, s.InstallId);
            if (current != null && current.LicenseId == info.LicenseId && current.MaxRevision == g.LicenseMaxRevision) return;
            try { new LicenseBinding { InstallId = s.InstallId, LicenseId = info.LicenseId, MaxRevision = Math.Max(g.LicenseMaxRevision, current != null && current.LicenseId == info.LicenseId ? current.MaxRevision : 0) }.Write(_paths, _guard); }
            catch (IOException) { }
        }

        /// <summary>
        /// Signed-in license import by the Owner (normal or repair state): staged file, compare-and-set of the
        /// encrypted floor, then publication (§18.8). Returns Conflict or Superseded without changing anything when
        /// the floor refuses the candidate.
        /// </summary>
        private LicenseCheck ImportLicenseSignedIn(Session s, byte[] file, LicenseCheck check)
        {
            var info = AccountStore.Installation(s.Connection);
            if (Guid.ParseExact(check.Claims.LicenseId, "D") != info.LicenseId)
                return new LicenseCheck { Status = LicenseStatus.ForeignEntitlement, Claims = check.Claims, MatchedSignals = check.MatchedSignals, PayloadSha256 = check.PayloadSha256, Detail = "installation bound to another license" };
            AtomicFile.Write(PendingLicenseFile, file);
            FaultPoints.Hit(FaultPoints.LicenseAfterPendingFile);
            string r;
            using (var tx = s.Connection.BeginTransaction(deferred: false))
            {
                if (GenerationStore.Read(s.Connection, tx).LicenseFloorState == 0) GenerationStore.InitializeLicenseFloor(s.Connection, tx, check.Claims.LicenseRevision, check.PayloadSha256);
                r = GenerationStore.AdvanceLicenseFloor(s.Connection, tx, check.Claims.LicenseRevision, check.PayloadSha256);
                s.Audit.Append(AuditKinds.LicenseImport, s.Account.Id.ToString("D"), check.Claims.LicenseId, r, "revision " + check.Claims.LicenseRevision, tx: tx);
                tx.Commit();
            }
            FaultPoints.Hit(FaultPoints.LicenseAfterFloorCommit);
            if (r != "accepted" && r != "unchanged")
            {
                try { File.Delete(PendingLicenseFile); } catch (IOException) { }
                return new LicenseCheck { Status = r == "lower" ? LicenseStatus.Superseded : LicenseStatus.Conflict, Claims = check.Claims, MatchedSignals = check.MatchedSignals, PayloadSha256 = check.PayloadSha256, Detail = "durable revision floor: " + r };
            }
            PromotePendingLicense();
            WriteAnchorFromDatabase(s);
            _license = CheckInstalledLicense();
            if (s.Mode == SessionMode.LicenseRepair)
            {
                s.Mode = SessionMode.Normal;
                EvaluateMaintenance(s);
            }
            return check;
        }
    }

    public enum SessionNotice { None, InterruptedOperationRolledBack }

    public sealed class SecurityStatus
    {
        public long GenerationNumber { get; internal set; }
        public bool RecoveryConfirmed { get; internal set; }
        public long LicenseRevisionFloor { get; internal set; }
        public bool LicenseIdentityKnown { get; internal set; }
        public int AwaitingReEnrolment { get; internal set; }
    }

    /// <summary>
    /// Destructive cleanup of one generation directory (PHASE-03A-DESIGN §18.5): the exact path from an authenticated
    /// row, real directories only (no reparse points at any level), and only expected entries. Unknown entries are
    /// left in place and the result is false (incomplete); nothing outside the directory is touched.
    /// </summary>
    internal static class SafeDelete
    {
        private static readonly string[] DataNames = { "parvnegar.db", "parvnegar.db.rekeying" };
        private static readonly string[] Sidecars = { "", "-wal", "-shm", "-journal" };

        /// <summary>True when the directory no longer exists afterwards.</summary>
        public static bool Generation(InstallationPaths paths, GenerationLayout layout)
        {
            if (!Directory.Exists(layout.Dir)) return true;
            if (layout.IsLegacy) return LegacyParts(paths, layout);
            if (!SafePaths.IsRealDirectoryUnder(paths.InstallationDir, layout.Dir)) return false;
            bool ok = Part(paths, layout.DataDir, IsDataFile) & Part(paths, layout.AccountsDir, IsEnvelopeFile) & Part(paths, layout.RecoveryDir, IsEnvelopeFile);
            if (!ok) return false;
            try
            {
                if (Directory.EnumerateFileSystemEntries(layout.Dir).Any()) return false;
                Directory.Delete(layout.Dir, false);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
            return !Directory.Exists(layout.Dir);
        }

        /// <summary>The legacy generation lives directly in installation\: only its data, accounts and recovery folders are removed.</summary>
        private static bool LegacyParts(InstallationPaths paths, GenerationLayout layout)
            => Part(paths, layout.DataDir, IsDataFile) & Part(paths, layout.AccountsDir, IsEnvelopeFile) & Part(paths, layout.RecoveryDir, IsEnvelopeFile);

        private static bool Part(InstallationPaths paths, string dir, Func<string, bool> expected)
        {
            if (!Directory.Exists(dir)) return true;
            if (!SafePaths.IsRealDirectoryUnder(paths.InstallationDir, dir)) return false;
            bool complete = true;
            foreach (var e in Directory.GetFileSystemEntries(dir))
            {
                var name = Path.GetFileName(e);
                if (!SafePaths.IsRegularFile(e) || !expected(name)) { complete = false; continue; }
                try { File.Delete(e); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { complete = false; }
            }
            if (!complete) return false;
            try { Directory.Delete(dir, false); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return false; }
            return !Directory.Exists(dir);
        }

        private static bool IsDataFile(string name) => DataNames.Any(n => Sidecars.Any(x => name == n + x));

        private static bool IsEnvelopeFile(string name)
        {
            if (name.EndsWith(".pnke", StringComparison.Ordinal) && Guid.TryParseExact(name.Substring(0, name.Length - 5), "D", out _)) return true;
            return name.StartsWith(".", StringComparison.Ordinal) && name.EndsWith(".tmp", StringComparison.Ordinal) && name.Contains(".pnke.");
        }
    }
}
