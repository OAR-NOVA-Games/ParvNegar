using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using ParvNegar.Security;
using ParvNegar.Storage;

namespace ParvNegar.Application.Security
{
    public static class AuditKinds
    {
        public const string LicenseImport = "license.import";
        public const string LicenseCheck = "license.check";
        public const string Setup = "installation.setup";
        public const string LoginSuccess = "auth.login";
        public const string LoginFailure = "auth.login_failed";
        public const string LoginThrottled = "auth.throttled";
        public const string Logout = "session.logout";
        public const string SessionLock = "session.lock";
        public const string PasswordChange = "account.password_change";
        public const string PasswordReset = "account.password_reset";
        public const string AccountCreate = "account.create";
        public const string AccountDisable = "account.disable";
        public const string AccountEnable = "account.enable";
        public const string AccountDelete = "account.delete";
        public const string PermissionChange = "account.permissions";
        public const string Recovery = "recovery.owner";
        public const string RecoveryFailure = "recovery.failed";
        public const string RecoveryKeyRotate = "recovery.key_rotated";
        public const string RecoveryKeyConfirmed = "recovery.key_confirmed";
        public const string DeviceRebind = "installation.device_rebind";
        public const string SecurityFailure = "security.failure";
        public const string AuditVerify = "audit.verify";
        public const string BootstrapFailure = "provisioning.bootstrap_failed";
        public const string RotationBegin = "lmk.rotation.begin";
        public const string RotationComplete = "lmk.rotation.complete";
        public const string RotationFailed = "lmk.rotation.failed";
        public const string RotationRecovered = "lmk.rotation.recovered";
        public const string GenerationTransition = "audit.generation_transition";
        public const string OwnershipTransfer = "ownership.transfer";
        public const string LicenseFloor = "license.floor";
        public const string BackupCreate = "backup.create";
        public const string GenerationRetired = "generation.retired";
        // Phase 3B business events. Subject is an entity id; detail is an action keyword. Never names, national IDs or notes.
        public const string SchoolYear = "school.year";
        public const string SchoolCatalog = "school.catalog";
        public const string StudentCreate = "student.create";
        public const string StudentUpdate = "student.update";
        public const string StudentDelete = "student.delete";
        public const string StudentRestore = "student.restore";
        public const string EnrollmentChange = "enrollment.change";
        public const string PromotionCommit = "promotion.commit";
        public const string YearCorrection = "year.correction";
        public const string RecordChange = "record.change";
        public const string TalentCatalog = "talent.catalog";
    }

    public class AuditEvent
    {
        public long Seq; public DateTime Utc; public string Kind; public string ActorId; public string Subject; public string Outcome; public string Detail; public string Source;
    }

    public sealed class AuditVerification
    {
        public bool Intact; public long CheckedEvents; public long FirstBadSeq; public string Problem;
        /// <summary>Historical events re-hashed against their sealed segment commitments (attested, not re-MACed).</summary>
        public long HistoricalEvents;
        /// <summary>Retained sealed segments, and segments whose descriptors were dropped under the retention limit.</summary>
        public int Segments; public long DroppedSegments;
    }

    /// <summary>
    /// Security audit log (AUDIT-LOG-FORMAT.md, PHASE-03A-DESIGN §18.7).
    /// Current generation: ordered HMAC chain mac_n = HMAC-SHA256(auditKey, mac_{n-1} ‖ canonical(event_n)) over
    /// events with seq &gt; audit_state.anchor_seq. Earlier generations: keyless sealed segments (SHA-256 chain over
    /// the PNAS1 encoding) whose descriptors and pruning anchors are authenticated by audit_catalog.state_mac under
    /// the current audit key. Sequence numbers are global. At most <see cref="MaxEvents"/> events and
    /// <see cref="MaxSegments"/> segment descriptors are retained. Never stores passwords, recovery keys, raw
    /// hardware identifiers, national IDs, phone numbers, document contents or student records.
    /// Holders of the current LMK can rewrite everything consistently; a full rollback is not detected.
    /// </summary>
    public sealed class AuditLog
    {
        public const int MaxEvents = 50000;
        public const int MaxSegments = 16;
        public const int MaxField = 200;
        private readonly SqliteConnection _c;
        private readonly byte[] _key;
        private readonly IClock _clock;
        private readonly int _maxEvents;
        private readonly int _maxSegments;

        public AuditLog(SqliteConnection c, byte[] auditKey, IClock clock, int maxEvents = MaxEvents, int maxSegments = MaxSegments)
        { _c = c; _key = auditKey; _clock = clock; _maxEvents = maxEvents; _maxSegments = maxSegments; }

        public static void Initialize(SqliteConnection c, SqliteTransaction tx)
        {
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO audit_state(id, head_seq, head_mac, anchor_seq, anchor_mac) VALUES (1, 0, zeroblob(32), 0, zeroblob(32));";
                cmd.ExecuteNonQuery();
            }
        }

        public void Append(string kind, string actorId, string subject, string outcome, string detail = null, string source = "session", DateTime? utc = null, SqliteTransaction tx = null)
        {
            bool own = tx == null;
            var t = tx ?? _c.BeginTransaction(deferred: false);
            try
            {
                long headSeq; byte[] headMac;
                ReadState(t, out headSeq, out headMac, out _, out _);
                var ctx = Context(t);
                var e = new AuditEvent
                {
                    Seq = headSeq + 1, Utc = utc ?? _clock.UtcNow, Kind = Clean(kind), ActorId = Clean(actorId), Subject = Clean(subject),
                    Outcome = Clean(outcome), Detail = Clean(detail), Source = source,
                };
                var mac = Mac(headMac, e);
                using (var cmd = _c.CreateCommand())
                {
                    cmd.Transaction = t;
                    cmd.CommandText = "INSERT INTO audit_event(seq, utc, kind, actor_id, subject, outcome, detail, source, mac, generation) VALUES ($s,$u,$k,$a,$j,$o,$d,$src,$m,$g);" +
                                      "UPDATE audit_state SET head_seq=$s, head_mac=$m WHERE id=1;";
                    cmd.Parameters.AddWithValue("$s", e.Seq);
                    cmd.Parameters.AddWithValue("$u", Ts(e.Utc));
                    cmd.Parameters.AddWithValue("$k", e.Kind);
                    cmd.Parameters.AddWithValue("$a", (object)e.ActorId ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$j", (object)e.Subject ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$o", e.Outcome);
                    cmd.Parameters.AddWithValue("$d", (object)e.Detail ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$src", e.Source);
                    cmd.Parameters.AddWithValue("$m", mac);
                    cmd.Parameters.AddWithValue("$g", ctx.GenerationNumber);
                    cmd.ExecuteNonQuery();
                }
                Prune(t, ctx);
                if (own) t.Commit();
            }
            catch { if (own) t.Rollback(); throw; }
            finally { if (own) t.Dispose(); }
        }

        // ------------------------------------------------------------------ verification

        public AuditVerification Verify()
        {
            ReadState(null, out long headSeq, out byte[] headMac, out long anchorSeq, out byte[] prev);
            var ctx = Context(null);
            var result = new AuditVerification();
            long expected = anchorSeq + 1, count = 0;
            foreach (var e in ReadRows(null, anchorSeq, long.MaxValue))
            {
                if (e.Seq != expected) return Bad(result, count, e.Seq, "sequence gap or reordering");
                if (e.Generation != ctx.GenerationNumber) return Bad(result, count, e.Seq, "event of another generation inside the current chain");
                var mac = Mac(prev, e);
                if (!Bytes.FixedTimeEquals(mac, e.Mac)) return Bad(result, count, e.Seq, "event modified");
                prev = mac; expected++; count++;
            }
            if (expected - 1 != headSeq || !Bytes.FixedTimeEquals(prev, headMac)) return Bad(result, count, expected, "head does not match (events removed at the end)");
            result.CheckedEvents = count;

            var segments = Segments(null);
            var catalog = ReadCatalog(null);
            if (ctx.GenerationNumber == 1 && segments.Count == 0 && catalog == null) { result.Intact = true; return result; }
            if (catalog == null) return Bad(result, count, 0, "sealed history catalog missing");
            if (!Bytes.FixedTimeEquals(catalog.StateMac, CatalogMac(null, ctx, catalog))) return Bad(result, count, 0, "sealed history catalog does not verify");
            // Retained descriptors are the most recent generations, contiguous up to the current one.
            if (segments.Count + catalog.DroppedCount != ctx.GenerationNumber - 1) return Bad(result, count, 0, "missing sealed segment");
            for (int i = 0; i < segments.Count; i++)
                if (segments[i].Generation != catalog.DroppedCount + 1 + i) return Bad(result, count, 0, "sealed segment out of order");
            long hist = 0;
            foreach (var seg in segments)
            {
                var h = seg.AnchorHash;
                long exp = seg.AnchorSeq + 1;
                foreach (var e in ReadRows(null, seg.AnchorSeq, seg.LastSeq))
                {
                    if (e.Seq != exp || e.Generation != seg.Generation) return Bad(result, count, e.Seq, "historical segment gap, reorder or foreign event");
                    h = ChainHash(h, e);
                    exp++; hist++;
                }
                if (exp - 1 != seg.LastSeq || !Bytes.FixedTimeEquals(h, seg.FinalHash)) return Bad(result, count, exp, "historical segment does not match its seal");
            }
            if (segments.Count > 0)
            {
                var last = segments[segments.Count - 1];
                if (anchorSeq < last.LastSeq) return Bad(result, count, anchorSeq, "current chain anchor behind the last seal");
                if (anchorSeq == last.LastSeq && !Bytes.FixedTimeEquals(TransitionAnchor(ctx.InstallId, last), AnchorMac(null)))
                    return Bad(result, count, anchorSeq, "generation transition anchor does not match");
                var first = ReadRows(null, last.LastSeq, last.LastSeq + 1);
                if (first.Count == 1 && first[0].Generation == ctx.GenerationNumber
                    && (first[0].Kind != AuditKinds.GenerationTransition || first[0].Detail == null || first[0].Detail.IndexOf(Bytes.ToHex(last.FinalHash), StringComparison.Ordinal) < 0))
                    return Bad(result, count, first[0].Seq, "generation transition event does not commit to the sealed segment");
            }
            result.HistoricalEvents = hist;
            result.Segments = segments.Count;
            result.DroppedSegments = catalog.DroppedCount;
            result.Intact = true;
            return result;
        }

        /// <summary>Current chain head (sequence number and HMAC). Compared with a sealed head during ambiguous-generation completion (ADR-P3A-05).</summary>
        public void Head(out long headSeq, out byte[] headMac) => ReadState(null, out headSeq, out headMac, out _, out _);

        public IReadOnlyList<AuditEvent> Read(int? limit)
        {
            var list = new List<AuditEvent>();
            using (var cmd = _c.CreateCommand())
            {
                cmd.CommandText = "SELECT seq, utc, kind, actor_id, subject, outcome, detail, source FROM audit_event ORDER BY seq" + (limit.HasValue ? " DESC LIMIT " + limit.Value.ToString(CultureInfo.InvariantCulture) : "") + ";";
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                        list.Add(new AuditEvent
                        {
                            Seq = r.GetInt64(0), Utc = ParseTs(r.GetString(1)),
                            Kind = r.GetString(2), ActorId = r.IsDBNull(3) ? null : r.GetString(3), Subject = r.IsDBNull(4) ? null : r.GetString(4),
                            Outcome = r.GetString(5), Detail = r.IsDBNull(6) ? null : r.GetString(6), Source = r.GetString(7),
                        });
            }
            return list;
        }

        // ------------------------------------------------------------------ sealing (rotation, inside the target generation)

        /// <summary>Result of sealing the current chain into a historical segment.</summary>
        public sealed class SealResult { public long FirstSeq, LastSeq; public byte[] FinalHash, HeadMac; }

        /// <summary>
        /// Seals the current generation's chain of this database copy into a keyless segment and starts the next
        /// generation's chain under <paramref name="newAuditKey"/> (§18.7). The caller has already verified the chain
        /// under the old key, and has already switched installation_info to the new generation inside
        /// <paramref name="tx"/>. Retains at most <see cref="MaxSegments"/> descriptors (the oldest is folded into the
        /// catalog base hash together with its remaining events).
        /// </summary>
        public static SealResult SealAndTransition(SqliteConnection c, SqliteTransaction tx, byte[] newAuditKey, IClock clock,
            Guid installId, string oldGenerationId, long oldGenerationNumber, Guid opId, int maxSegments = MaxSegments, int maxEvents = MaxEvents)
        {
            var log = new AuditLog(c, newAuditKey, clock, maxEvents, maxSegments);
            log.ReadState(tx, out long headSeq, out byte[] headMac, out long anchorSeq, out byte[] anchorMac);
            var rows = log.ReadRows(tx, anchorSeq, long.MaxValue);
            long exp = anchorSeq + 1;
            foreach (var e in rows)
            {
                if (e.Seq != exp || e.Generation != oldGenerationNumber) throw new InvalidOperationException("Current audit chain is not contiguous for the sealed generation.");
                exp++;
            }
            if (exp - 1 != headSeq) throw new InvalidOperationException("Audit head does not match the rows.");
            var seg = new Segment
            {
                Generation = oldGenerationNumber, GenerationId = oldGenerationId, OpId = opId.ToString("D"),
                FirstSeq = anchorSeq + 1, LastSeq = headSeq, SealedHeadMac = headMac, AnchorSeq = anchorSeq,
            };
            seg.AnchorHash = H0(installId, oldGenerationId, oldGenerationNumber, seg.OpId, seg.FirstSeq, anchorMac);
            var h = seg.AnchorHash;
            foreach (var e in rows) h = ChainHash(h, e);
            seg.FinalHash = h;

            var catalog = log.ReadCatalog(tx) ?? new Catalog { BaseHash = new byte[32], DroppedCount = 0, StateMac = new byte[32] };
            if (log.ReadCatalog(tx) == null)
                AccountStore.Exec(c, tx, "INSERT INTO audit_catalog(id, base_hash, dropped_count, state_mac) VALUES (1, zeroblob(32), 0, zeroblob(32));");
            var existing = log.Segments(tx);
            while (existing.Count >= maxSegments)
            {
                var oldest = existing[0];
                AccountStore.Exec(c, tx, "DELETE FROM audit_event WHERE seq <= $s;", ("$s", oldest.LastSeq));
                AccountStore.Exec(c, tx, "DELETE FROM audit_segment WHERE generation=$g;", ("$g", oldest.Generation));
                catalog.BaseHash = Sha(Concat(Encoding.ASCII.GetBytes("ParvNegar/v1/audit-catalog-drop"), catalog.BaseHash, Descriptor(installId, oldest), oldest.AnchorHash));
                catalog.DroppedCount++;
                existing.RemoveAt(0);
            }
            AccountStore.Exec(c, tx, "INSERT INTO audit_segment(generation, generation_id, op_id, first_seq, last_seq, final_hash, sealed_head_mac, anchor_seq, anchor_hash) VALUES ($g,$gi,$op,$f,$l,$fh,$hm,$as,$ah);",
                ("$g", seg.Generation), ("$gi", seg.GenerationId), ("$op", seg.OpId), ("$f", seg.FirstSeq), ("$l", seg.LastSeq), ("$fh", seg.FinalHash), ("$hm", seg.SealedHeadMac),
                ("$as", seg.AnchorSeq), ("$ah", seg.AnchorHash));
            var transition = TransitionAnchor(installId, seg);
            AccountStore.Exec(c, tx, "UPDATE audit_state SET anchor_seq=$s, anchor_mac=$m, head_mac=$m WHERE id=1;", ("$s", seg.LastSeq), ("$m", transition));
            AccountStore.Exec(c, tx, "UPDATE audit_catalog SET base_hash=$b, dropped_count=$d WHERE id=1;", ("$b", catalog.BaseHash), ("$d", catalog.DroppedCount));
            log.Append(AuditKinds.GenerationTransition, null, null, "sealed",
                "generation " + oldGenerationNumber + " final " + Bytes.ToHex(seg.FinalHash) + " op " + opId.ToString("N"), tx: tx);
            log.UpdateCatalogMac(tx, log.Context(tx));
            return new SealResult { FirstSeq = seg.FirstSeq, LastSeq = seg.LastSeq, FinalHash = seg.FinalHash, HeadMac = headMac };
        }

        // ------------------------------------------------------------------ pruning

        private void Prune(SqliteTransaction t, AuditContext ctx)
        {
            ReadState(t, out long headSeq, out _, out long anchorSeq, out _);
            long minSeq = MinSeq(t);
            if (minSeq == 0 || headSeq - minSeq + 1 <= _maxEvents) return;
            long cut = headSeq - _maxEvents; // delete every event with seq <= cut
            bool touchedHistory = false;
            foreach (var seg in Segments(t))
            {
                if (seg.AnchorSeq >= cut || seg.AnchorSeq >= seg.LastSeq) continue;
                long upTo = Math.Min(cut, seg.LastSeq);
                var h = seg.AnchorHash;
                foreach (var e in ReadRows(t, seg.AnchorSeq, upTo)) h = ChainHash(h, e);
                AccountStore.Exec(_c, t, "UPDATE audit_segment SET anchor_seq=$a, anchor_hash=$h WHERE generation=$g;", ("$a", upTo), ("$h", h), ("$g", seg.Generation));
                AccountStore.Exec(_c, t, "DELETE FROM audit_event WHERE seq > $lo AND seq <= $hi;", ("$lo", seg.AnchorSeq), ("$hi", upTo));
                touchedHistory = true;
            }
            if (cut > anchorSeq)
            {
                using (var cmd = _c.CreateCommand())
                {
                    cmd.Transaction = t;
                    cmd.CommandText = "UPDATE audit_state SET anchor_seq=$a, anchor_mac=(SELECT mac FROM audit_event WHERE seq=$a) WHERE id=1; DELETE FROM audit_event WHERE seq <= $a;";
                    cmd.Parameters.AddWithValue("$a", cut);
                    cmd.ExecuteNonQuery();
                }
            }
            if (touchedHistory || cut > anchorSeq) { if (ReadCatalog(t) != null) UpdateCatalogMac(t, ctx); }
        }

        // ------------------------------------------------------------------ catalog

        private sealed class Catalog { public byte[] BaseHash; public long DroppedCount; public byte[] StateMac; }

        private sealed class Segment
        {
            public long Generation; public string GenerationId; public string OpId; public long FirstSeq, LastSeq;
            public byte[] FinalHash, SealedHeadMac; public long AnchorSeq; public byte[] AnchorHash;
        }

        private Catalog ReadCatalog(SqliteTransaction t)
        {
            using (var cmd = _c.CreateCommand())
            {
                cmd.Transaction = t;
                cmd.CommandText = "SELECT base_hash, dropped_count, state_mac FROM audit_catalog WHERE id=1;";
                using (var r = cmd.ExecuteReader()) return r.Read() ? new Catalog { BaseHash = (byte[])r[0], DroppedCount = r.GetInt64(1), StateMac = (byte[])r[2] } : null;
            }
        }

        private List<Segment> Segments(SqliteTransaction t)
        {
            var list = new List<Segment>();
            using (var cmd = _c.CreateCommand())
            {
                cmd.Transaction = t;
                cmd.CommandText = "SELECT generation, generation_id, op_id, first_seq, last_seq, final_hash, sealed_head_mac, anchor_seq, anchor_hash FROM audit_segment ORDER BY generation;";
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                        list.Add(new Segment
                        {
                            Generation = r.GetInt64(0), GenerationId = r.GetString(1), OpId = r.GetString(2), FirstSeq = r.GetInt64(3), LastSeq = r.GetInt64(4),
                            FinalHash = (byte[])r[5], SealedHeadMac = (byte[])r[6], AnchorSeq = r.GetInt64(7), AnchorHash = (byte[])r[8],
                        });
            }
            return list;
        }

        private void UpdateCatalogMac(SqliteTransaction t, AuditContext ctx)
        {
            var cat = ReadCatalog(t);
            AccountStore.Exec(_c, t, "UPDATE audit_catalog SET state_mac=$m WHERE id=1;", ("$m", CatalogMac(t, ctx, cat)));
        }

        private byte[] CatalogMac(SqliteTransaction t, AuditContext ctx, Catalog cat)
        {
            ReadState(t, out _, out _, out long anchorSeq, out byte[] anchorMac);
            var parts = new List<byte[]>
            {
                Encoding.ASCII.GetBytes("ParvNegar/v1/audit-catalog"), Str(ctx.InstallId.ToString("D")), Str(ctx.GenerationId), U64(ctx.GenerationNumber),
                U64(anchorSeq), anchorMac, cat.BaseHash, U64(cat.DroppedCount),
            };
            var segs = Segments(t);
            parts.Add(U32((uint)segs.Count));
            foreach (var s in segs) { parts.Add(Descriptor(ctx.InstallId, s)); parts.Add(U64(s.AnchorSeq)); parts.Add(s.AnchorHash); }
            using (var h = new System.Security.Cryptography.HMACSHA256(_key)) return h.ComputeHash(Concat(parts.ToArray()));
        }

        private byte[] AnchorMac(SqliteTransaction t) { ReadState(t, out _, out _, out _, out byte[] m); return m; }

        // ------------------------------------------------------------------ encodings (PNAS1, big-endian, length-prefixed)

        private static byte[] H0(Guid installId, string generationId, long generationNumber, string opId, long firstSeq, byte[] anchorMac)
            => Sha(Concat(Encoding.ASCII.GetBytes("ParvNegar/v1/audit-segment/h0"), Str(installId.ToString("D")), Str(generationId), U64(generationNumber), Str(opId), U64(firstSeq), anchorMac));

        private static byte[] Descriptor(Guid installId, Segment s)
            => Concat(Encoding.ASCII.GetBytes("PNSD1"), Str(installId.ToString("D")), U64(s.Generation), Str(s.GenerationId), Str(s.OpId), U64(s.FirstSeq), U64(s.LastSeq), s.FinalHash, s.SealedHeadMac);

        private static byte[] TransitionAnchor(Guid installId, Segment s)
            => Sha(Concat(Encoding.ASCII.GetBytes("ParvNegar/v1/audit-transition"), Descriptor(installId, s)));

        /// <summary>h_i = SHA-256(h_{i-1} ‖ PNAS1(row_i)); every field length-prefixed, null distinct from empty.</summary>
        internal static byte[] ChainHash(byte[] prev, Row e)
            => Sha(Concat(prev, Encoding.ASCII.GetBytes("PNAS1"), U64(e.Seq), U64(e.Generation), Str(Ts(e.Utc)), Str(e.Kind), Str(e.ActorId), Str(e.Subject),
                Str(e.Outcome), Str(e.Detail), Str(e.Source), U32((uint)e.Mac.Length), e.Mac));

        private static byte[] Str(string s)
        {
            if (s == null) return new byte[] { 0xFF, 0xFF, 0xFF, 0xFF };
            var b = Encoding.UTF8.GetBytes(s);
            return Concat(U32((uint)b.Length), b);
        }

        private static byte[] U32(uint v) { var b = new byte[4]; Bytes.WriteUInt32BE(b, 0, v); return b; }
        private static byte[] U64(long v) { var b = new byte[8]; Bytes.WriteUInt64BE(b, 0, (ulong)v); return b; }
        private static byte[] Sha(byte[] b) => Bytes.Sha256(b);

        private static byte[] Concat(params byte[][] parts)
        {
            int n = 0; foreach (var p in parts) n += p.Length;
            var r = new byte[n]; int o = 0;
            foreach (var p in parts) { Buffer.BlockCopy(p, 0, r, o, p.Length); o += p.Length; }
            return r;
        }

        // ------------------------------------------------------------------ rows and state

        internal sealed class Row : AuditEvent { public long Generation; public byte[] Mac; }

        private List<Row> ReadRows(SqliteTransaction t, long afterSeq, long upToSeq)
        {
            var list = new List<Row>();
            using (var cmd = _c.CreateCommand())
            {
                cmd.Transaction = t;
                cmd.CommandText = "SELECT seq, utc, kind, actor_id, subject, outcome, detail, source, mac, generation FROM audit_event WHERE seq > $a AND seq <= $b ORDER BY seq;";
                cmd.Parameters.AddWithValue("$a", afterSeq);
                cmd.Parameters.AddWithValue("$b", upToSeq);
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                        list.Add(new Row
                        {
                            Seq = r.GetInt64(0), Utc = ParseTs(r.GetString(1)), Kind = r.GetString(2), ActorId = r.IsDBNull(3) ? null : r.GetString(3),
                            Subject = r.IsDBNull(4) ? null : r.GetString(4), Outcome = r.GetString(5), Detail = r.IsDBNull(6) ? null : r.GetString(6),
                            Source = r.GetString(7), Mac = (byte[])r[8], Generation = r.GetInt64(9),
                        });
            }
            return list;
        }

        private long MinSeq(SqliteTransaction t)
        {
            using (var cmd = _c.CreateCommand())
            {
                cmd.Transaction = t;
                cmd.CommandText = "SELECT COALESCE(MIN(seq), 0) FROM audit_event;";
                return Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
        }

        private void ReadState(SqliteTransaction t, out long headSeq, out byte[] headMac, out long anchorSeq, out byte[] anchorMac)
        {
            using (var cmd = _c.CreateCommand())
            {
                cmd.Transaction = t;
                cmd.CommandText = "SELECT head_seq, head_mac, anchor_seq, anchor_mac FROM audit_state WHERE id=1;";
                using (var r = cmd.ExecuteReader())
                {
                    if (!r.Read()) throw new InvalidOperationException("audit state missing");
                    headSeq = r.GetInt64(0); headMac = (byte[])r[1]; anchorSeq = r.GetInt64(2); anchorMac = (byte[])r[3];
                }
            }
        }

        private sealed class AuditContext { public Guid InstallId; public string GenerationId; public long GenerationNumber; }

        /// <summary>The generation the database currently belongs to (installation_info), read inside the caller's transaction.</summary>
        private AuditContext Context(SqliteTransaction t)
        {
            using (var cmd = _c.CreateCommand())
            {
                cmd.Transaction = t;
                cmd.CommandText = "SELECT install_id, generation_id, generation_number FROM installation_info WHERE id=1;";
                using (var r = cmd.ExecuteReader())
                    return r.Read()
                        ? new AuditContext { InstallId = Guid.ParseExact(r.GetString(0), "D"), GenerationId = r.GetString(1), GenerationNumber = r.GetInt64(2) }
                        : new AuditContext { InstallId = Guid.Empty, GenerationId = Generations.LegacyId, GenerationNumber = 1 };
            }
        }

        private byte[] Mac(byte[] prev, AuditEvent e)
        {
            var body = Encoding.UTF8.GetBytes(string.Join("\u001f", new[]
            {
                e.Seq.ToString(CultureInfo.InvariantCulture), Ts(e.Utc), e.Kind, e.ActorId ?? "\u0000", e.Subject ?? "\u0000", e.Outcome, e.Detail ?? "\u0000", e.Source,
            }));
            var m = new byte[prev.Length + body.Length];
            Buffer.BlockCopy(prev, 0, m, 0, prev.Length);
            Buffer.BlockCopy(body, 0, m, prev.Length, body.Length);
            using (var h = new System.Security.Cryptography.HMACSHA256(_key)) return h.ComputeHash(m);
        }

        private static string Ts(DateTime t) => t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        private static DateTime ParseTs(string s) => DateTime.ParseExact(s, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

        /// <summary>Truncates to <see cref="MaxField"/> and replaces U+0000 and U+001F (the separators of the historical HMAC encoding) with U+FFFD.</summary>
        private static string Clean(string s)
        {
            if (s == null) return null;
            if (s.Length > MaxField) s = s.Substring(0, MaxField);
            return s.IndexOf('\u0000') < 0 && s.IndexOf('\u001f') < 0 ? s : s.Replace('\u0000', '�').Replace('\u001f', '�');
        }

        private static AuditVerification Bad(AuditVerification r, long n, long seq, string p) { r.Intact = false; r.CheckedEvents = n; r.FirstBadSeq = seq; r.Problem = p; return r; }
    }
}
