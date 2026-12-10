using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace ParvNegar.Application.Security
{
    /// <summary>The data root is used by another ParvNegar process (any Windows account or session).</summary>
    public sealed class DataRootInUseException : Exception
    {
        public DataRootInUseException() : base("The ParvNegar data folder is in use by another ParvNegar process.") { }
    }

    /// <summary>The data root cannot be locked safely: access denied, a reparse point, or another I/O failure.</summary>
    public sealed class DataRootUnavailableException : Exception
    {
        public DataRootUnavailableException(string reason, Exception inner = null) : base("The ParvNegar data folder cannot be used: " + reason, inner) { Reason = reason; }
        public string Reason { get; }
    }

    /// <summary>
    /// Installation-wide exclusive guard (SESSION-SECURITY.md §8). One process at a time may open a data root:
    /// the guard is an exclusive (FileShare.None) handle on &lt;root&gt;\parvnegar.lock, held for the whole lifetime
    /// of the <see cref="SessionManager"/> that uses the root. The kernel enforces the share mode for every
    /// process of every Windows account and every Windows session on the PC, so two sessions (fast user
    /// switching, Remote Desktop, a second account) can never open the same installation at the same time.
    /// The operating system closes the handle when a process ends for any reason (normal exit, crash, kill),
    /// so an abandoned guard never needs manual clean-up. There is no weaker fallback: when the guard cannot
    /// be taken the caller fails closed.
    /// </summary>
    public sealed class DataRootGuard : IDisposable
    {
        public const string LockFileName = "parvnegar.lock";
        private FileStream _handle;

        private DataRootGuard(FileStream handle, string root) { _handle = handle; Root = root; }

        public string Root { get; }

        public static DataRootGuard Acquire(string root)
        {
            root = Path.GetFullPath(root);
            try
            {
                Directory.CreateDirectory(root);
                if ((new DirectoryInfo(root).Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new DataRootUnavailableException("reparse-point");
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
                throw new DataRootUnavailableException("root-inaccessible", ex);
            }
            var path = Path.Combine(root, LockFileName);
            try
            {
                if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new DataRootUnavailableException("reparse-point");
                var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.None);
                return new DataRootGuard(fs, root);
            }
            catch (UnauthorizedAccessException ex) { throw new DataRootUnavailableException("access-denied", ex); }
            catch (IOException ex) when (IsSharingViolation(ex)) { throw new DataRootInUseException(); }
            catch (IOException ex) { throw new DataRootUnavailableException("io", ex); }
        }

        private static bool IsSharingViolation(IOException ex)
        {
            int code = ex.HResult & 0xFFFF;
            return code == 32 || code == 33; // ERROR_SHARING_VIOLATION, ERROR_LOCK_VIOLATION
        }

        public bool IsHeld => _handle != null;

        public void Dispose()
        {
            _handle?.Dispose();
            _handle = null;
        }
    }

    /// <summary>
    /// Deterministic fault-injection points for crash-safety tests (PHASE-02-REVIEW-FOLLOWUP.md §5). The hook is
    /// internal, null in every product build and settable only by the test assemblies named in
    /// InternalsVisibleTo: it is never configured from files, arguments or environment variables.
    /// </summary>
    internal static class FaultPoints
    {
        /// <summary>Per thread, so parallel tests never see each other's hooks.</summary>
        [ThreadStatic] internal static Action<string> Hook;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Hit(string point) => Hook?.Invoke(point);

        public const string SetupBeforePublish = "setup.before-publish";
        public const string SetupAfterPublish = "setup.after-publish";
        public const string EnvelopeAfterNewFile = "envelope.after-new-file";
        public const string EnvelopeAfterCommit = "envelope.after-commit";
        public const string EnvelopeAfterOldRemoved = "envelope.after-old-removed";
        public const string RebindAfterPendingDevice = "rebind.after-pending-device";
        public const string RebindAfterCommit = "rebind.after-commit";
        public const string RebindAfterDeviceReplaced = "rebind.after-device-replaced";
        public const string RecoveryAfterPasswordCommit = "recovery.after-password-commit";
        public const string RecoveryKeyAfterPendingEnvelope = "recovery-key.after-pending-envelope";
        public const string RecoveryKeyBeforePresentation = "recovery-key.before-presentation";
        public const string RecoveryKeyBeforeConfirmCommit = "recovery-key.before-confirm-commit";
        public const string RecoveryKeyAfterConfirmCommit = "recovery-key.after-confirm-commit";
        public const string RecoveryKeyAfterOldRemoved = "recovery-key.after-old-removed";

        // Phase 3A key-generation operations (PHASE-03A-DESIGN §14, §18): one point per durable transition.
        public const string RotationAfterBegin = "rotation.after-begin";
        public const string RotationAfterCopy = "rotation.after-copy";
        public const string RotationBeforeRekey = "rotation.before-rekey";
        public const string RotationAfterRekey = "rotation.after-rekey";
        public const string RotationAfterRekeyVerified = "rotation.after-rekey-verified";
        public const string RotationAfterStagingCommit = "rotation.after-staging-commit";
        public const string RotationAfterOwnerEnvelope = "rotation.after-owner-envelope";
        public const string RotationAfterPendingRecovery = "rotation.after-pending-recovery";
        public const string RotationAfterConfirm = "rotation.after-confirm";
        public const string RotationAfterStagingRename = "rotation.after-staging-rename";
        public const string RotationAfterMarker = "rotation.after-marker";
        public const string RotationAfterWitness = "rotation.after-witness";
        public const string RotationAfterCommitRecorded = "rotation.after-commit-recorded";
        public const string RetireAfterRetiring = "retire.after-retiring";
        public const string RetireDuring = "retire.during";
        public const string RetireAfterComplete = "retire.after-complete";
        public const string BackupOfferAfterArchive = "backup-offer.after-archive";
        public const string BackupOfferAfterDecision = "backup-offer.after-decision";
        public const string RollbackBeforeDelete = "rollback.before-delete";
        public const string RollbackAfterDelete = "rollback.after-delete";
        public const string LicenseAfterPendingFile = "license.after-pending-file";
        public const string LicenseAfterFloorCommit = "license.after-floor-commit";
        public const string LicenseAfterPromote = "license.after-promote";
        // Ambiguous-generation completion (ADR-P3A-05): marker and witness publication.
        public const string AmbiguousAfterAdmission = "ambiguous.after-admission";
        public const string AmbiguousAfterMarker = "ambiguous.after-marker";
        public const string AmbiguousAfterWitness = "ambiguous.after-witness";
    }
}
