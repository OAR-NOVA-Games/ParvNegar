using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.Data.Sqlite;
using ParvNegar.Security;

namespace ParvNegar.Application.Security
{
    /// <summary>In-memory proof that this session opened a correction of one closed year (never persisted as authority).</summary>
    internal sealed class YearCorrectionGrant
    {
        public Guid Id; public Guid YearId; public long SessionGeneration; public long ExpiresMono;
    }

    public enum YearCorrectionResult { Success, InvalidTicket, Unauthorized, WrongState, YearNotClosed, AlreadyOpen, ReasonRequired, NotFound }

    public sealed partial class SessionManager
    {
        /// <summary>Maximum length of one scoped correction of a closed year (O-08, approved 2026-12-10).</summary>
        public static readonly TimeSpan CorrectionWindow = TimeSpan.FromMinutes(30);

        /// <summary>
        /// Like <see cref="Run{T}"/>, authorized when the account holds any one of <paramref name="permissions"/>. Used for reads
        /// that several roles need (for example the class list for student editors and for year managers).
        /// </summary>
        public T RunAny<T>(SessionToken token, string[] permissions, Func<SqliteConnection, SqliteTransaction, Guid, T> work)
        {
            if (permissions == null || permissions.Length == 0) throw new ArgumentException("At least one permission is required.", nameof(permissions));
            lock (_gate)
            {
                foreach (var p in permissions)
                {
                    try { Demand(token, p); }
                    catch (UnauthorizedOperationException) { continue; }
                    return Run(token, p, work);
                }
                throw new UnauthorizedOperationException(string.Join("|", permissions));
            }
        }

        /// <summary>
        /// Like <see cref="Run{T}"/>, authorized only when the account holds every one of <paramref name="permissions"/>. Used where
        /// an edit permission must not imply the matching view permission (Phase 4 records).
        /// </summary>
        public T RunAll<T>(SessionToken token, string[] permissions, Func<SqliteConnection, SqliteTransaction, Guid, T> work)
        {
            if (permissions == null || permissions.Length == 0) throw new ArgumentException("At least one permission is required.", nameof(permissions));
            lock (_gate)
            {
                for (int i = 1; i < permissions.Length; i++) Demand(token, permissions[i]);
                return Run(token, permissions[0], work);
            }
        }

        /// <summary>
        /// Opens a scoped correction of a closed academic year: Owner only, fresh re-authentication (ticket with intent
        /// <see cref="SecurityIntent.YearCorrection"/>), a reason, at most <see cref="CorrectionWindow"/>. The year stays closed.
        /// The correction ends on <see cref="EndYearCorrection"/>, on expiry, on lock or logout, and at the next sign-in after a restart.
        /// </summary>
        public YearCorrectionResult BeginYearCorrection(SessionToken token, SecurityTicket ticket, Guid yearId, string reason)
        {
            lock (_gate)
            {
                Session s;
                try { s = Demand(token, Permissions.YearCorrection); }
                catch (UnauthorizedOperationException) { return YearCorrectionResult.Unauthorized; }
                var t = s.Ticket;
                s.Ticket = null;
                if (t == null || ticket == null || t.Id != ticket.Id || t.SessionGeneration != _generation || t.AccountId != s.Account.Id || t.InstallId != s.InstallId
                    || t.Intent != SecurityIntent.YearCorrection || _clock.MonotonicMilliseconds - t.IssuedMono > (long)ReauthenticationWindow.TotalMilliseconds)
                { t?.Wipe(); return YearCorrectionResult.InvalidTicket; }
                t.Wipe();
                reason = reason?.Trim();
                if (string.IsNullOrEmpty(reason) || reason.Length < 3 || reason.Length > 500) return YearCorrectionResult.ReasonRequired;
                if (s.Correction != null) return YearCorrectionResult.AlreadyOpen;
                using (var tx = s.Connection.BeginTransaction(deferred: false))
                {
                    var state = Scalar(s.Connection, tx, "SELECT state FROM academic_year WHERE id=$y;", ("$y", yearId.ToString("D")));
                    if (state == null) return YearCorrectionResult.NotFound;
                    if (Convert.ToInt64(state, CultureInfo.InvariantCulture) != 2) return YearCorrectionResult.YearNotClosed;
                    if (Convert.ToInt64(Scalar(s.Connection, tx, "SELECT count(*) FROM year_correction WHERE ended_utc IS NULL;"), CultureInfo.InvariantCulture) != 0)
                        return YearCorrectionResult.AlreadyOpen;
                    var id = Guid.NewGuid();
                    var now = _clock.UtcNow;
                    AccountStore.Exec(s.Connection, tx, "INSERT INTO year_correction(id, academic_year_id, granted_to, reason, started_utc, expires_utc) VALUES ($i,$y,$a,$r,$s,$e);",
                        ("$i", id.ToString("D")), ("$y", yearId.ToString("D")), ("$a", s.Account.Id.ToString("D")), ("$r", reason),
                        ("$s", AccountStore.Ts(now)), ("$e", AccountStore.Ts(now + CorrectionWindow)));
                    s.Audit.Append(AuditKinds.YearCorrection, s.Account.Id.ToString("D"), yearId.ToString("D"), "opened", "correction " + id.ToString("D"), tx: tx);
                    tx.Commit();
                    s.Correction = new YearCorrectionGrant { Id = id, YearId = yearId, SessionGeneration = _generation, ExpiresMono = _clock.MonotonicMilliseconds + (long)CorrectionWindow.TotalMilliseconds };
                }
                Interlocked.Exchange(ref _lastActivity, _clock.MonotonicMilliseconds);
                return YearCorrectionResult.Success;
            }
        }

        /// <summary>Ends this session's open correction (if any). Returns true when one was open.</summary>
        public bool EndYearCorrection(SessionToken token)
        {
            lock (_gate)
            {
                var s = Demand(token, null);
                return CloseCorrection(s, "finished");
            }
        }

        /// <summary>The closed year this session may currently correct, or null. An expired correction is ended here.</summary>
        public Guid? ActiveCorrectionYear(SessionToken token)
        {
            lock (_gate)
            {
                var s = Demand(token, null);
                return CurrentCorrection(s)?.YearId;
            }
        }

        /// <summary>Remaining correction time for the UI (zero when none is open).</summary>
        public TimeSpan CorrectionRemaining(SessionToken token)
        {
            lock (_gate)
            {
                var s = Demand(token, null);
                var g = CurrentCorrection(s);
                return g == null ? TimeSpan.Zero : TimeSpan.FromMilliseconds(Math.Max(0, g.ExpiresMono - _clock.MonotonicMilliseconds));
            }
        }

        /// <summary>
        /// Inside <see cref="Run{T}"/>: true when the current session holds an open, unexpired correction of <paramref name="yearId"/>.
        /// An expired grant is ended (its row closed in a separate transaction after the caller's work fails).
        /// </summary>
        internal bool HasCorrectionFor(Guid yearId)
        {
            var s = _session;
            if (s == null || s.Correction == null) return false;
            if (s.Correction.SessionGeneration != _generation || _clock.MonotonicMilliseconds > s.Correction.ExpiresMono) return false;
            return s.Correction.YearId == yearId;
        }

        /// <summary>Audit helper for services running inside <see cref="Run{T}"/> (same transaction).</summary>
        internal void AuditInRun(SqliteTransaction tx, string kind, Guid actor, string subject, string outcome, string detail)
        {
            var s = _session;
            if (s == null) throw new SessionExpiredException();
            s.Audit.Append(kind, actor.ToString("D"), subject, outcome, detail, tx: tx);
        }

        private YearCorrectionGrant CurrentCorrection(Session s)
        {
            var g = s.Correction;
            if (g == null) return null;
            if (g.SessionGeneration != _generation || _clock.MonotonicMilliseconds > g.ExpiresMono)
            {
                CloseCorrection(s, "expired");
                return null;
            }
            return g;
        }

        /// <summary>Closes the session's open correction row (best effort on lock paths; the next sign-in closes leftovers).</summary>
        private bool CloseCorrection(Session s, string reason)
        {
            var g = s.Correction;
            if (g == null) return false;
            s.Correction = null;
            if (s.Connection == null || s.Frozen) return true;
            try
            {
                using (var tx = s.Connection.BeginTransaction(deferred: false))
                {
                    AccountStore.Exec(s.Connection, tx, "UPDATE year_correction SET ended_utc=$t, end_reason=$r WHERE id=$i AND ended_utc IS NULL;",
                        ("$t", AccountStore.Ts(_clock.UtcNow)), ("$r", reason), ("$i", g.Id.ToString("D")));
                    s.Audit.Append(AuditKinds.YearCorrection, s.Account.Id.ToString("D"), g.YearId.ToString("D"), "closed", reason, tx: tx);
                    tx.Commit();
                }
            }
            catch (Exception ex) when (ex is SqliteException || ex is InvalidOperationException) { }
            return true;
        }

        /// <summary>At sign-in: corrections left open by a crash or a restart end now ("restart"); none survives a session.</summary>
        private void CloseLeftoverCorrections(Session s)
        {
            if (Scalar(s.Connection, null, "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='year_correction';")?.ToString() == "0") return;
            using (var tx = s.Connection.BeginTransaction(deferred: false))
            {
                var open = Convert.ToInt64(Scalar(s.Connection, tx, "SELECT count(*) FROM year_correction WHERE ended_utc IS NULL;"), CultureInfo.InvariantCulture);
                if (open == 0) return;
                AccountStore.Exec(s.Connection, tx, "UPDATE year_correction SET ended_utc=$t, end_reason='restart' WHERE ended_utc IS NULL;", ("$t", AccountStore.Ts(_clock.UtcNow)));
                s.Audit.Append(AuditKinds.YearCorrection, s.Account.Id.ToString("D"), null, "closed", "restart", tx: tx);
                tx.Commit();
            }
        }

        private static object Scalar(SqliteConnection c, SqliteTransaction tx, string sql, params (string, object)[] p)
        {
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                foreach (var kv in p) cmd.Parameters.AddWithValue(kv.Item1, kv.Item2 ?? DBNull.Value);
                var o = cmd.ExecuteScalar();
                return o == null || o is DBNull ? null : o;
            }
        }
    }
}
