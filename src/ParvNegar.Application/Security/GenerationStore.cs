using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace ParvNegar.Application.Security
{
    public enum SessionMode { Normal, Maintenance, LicenseRepair }

    /// <summary>Generation identity and license floor columns of installation_info (schema 3).</summary>
    public sealed class GenerationInfo
    {
        public string GenerationId; public long GenerationNumber;
        public long LicenseMaxRevision; public byte[] LicensePayloadSha256; public int LicenseFloorState;
    }

    /// <summary>One authenticated rotation_operation row (PHASE-03A-DESIGN §18.3).</summary>
    public sealed class RotationRow
    {
        public Guid OpId; public string Kind; public string Role; public Guid InstallId;
        public string SourceGenerationId; public long SourceGenerationNumber;
        public string TargetGenerationId; public long TargetGenerationNumber;
        public Guid InitiatorId; public Guid? RecipientId; public string State; public string BackupOffer;
        public long? SealedHeadSeq; public byte[] SealedHeadMac; public byte[] SealedFinalHash;

        /// <summary>Every identity column equal (source and target rows of one operation must agree before publication).</summary>
        public bool SameIdentity(RotationRow o) =>
            o != null && OpId == o.OpId && Kind == o.Kind && InstallId == o.InstallId
            && SourceGenerationId == o.SourceGenerationId && SourceGenerationNumber == o.SourceGenerationNumber
            && TargetGenerationId == o.TargetGenerationId && TargetGenerationNumber == o.TargetGenerationNumber
            && InitiatorId == o.InitiatorId && RecipientId == o.RecipientId;
    }

    internal static class GenerationStore
    {
        public static GenerationInfo Read(SqliteConnection c, SqliteTransaction tx = null)
        {
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT generation_id, generation_number, license_max_revision, license_payload_sha256, license_floor_state FROM installation_info WHERE id=1;";
                using (var r = cmd.ExecuteReader())
                {
                    if (!r.Read()) return null;
                    return new GenerationInfo
                    {
                        GenerationId = r.GetString(0), GenerationNumber = r.GetInt64(1), LicenseMaxRevision = r.GetInt64(2),
                        LicensePayloadSha256 = r.IsDBNull(3) ? null : (byte[])r[3], LicenseFloorState = r.GetInt32(4),
                    };
                }
            }
        }

        private const string Cols = "op_id, kind, role, install_id, source_generation_id, source_generation_number, target_generation_id, target_generation_number, initiator_id, recipient_id, state, backup_offer, sealed_head_seq, sealed_head_mac, sealed_final_hash";

        public static List<RotationRow> All(SqliteConnection c, SqliteTransaction tx = null)
        {
            var list = new List<RotationRow>();
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT " + Cols + " FROM rotation_operation ORDER BY created_utc, op_id;";
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                        list.Add(new RotationRow
                        {
                            OpId = Guid.ParseExact(r.GetString(0), "D"), Kind = r.GetString(1), Role = r.GetString(2), InstallId = Guid.ParseExact(r.GetString(3), "D"),
                            SourceGenerationId = r.GetString(4), SourceGenerationNumber = r.GetInt64(5), TargetGenerationId = r.GetString(6), TargetGenerationNumber = r.GetInt64(7),
                            InitiatorId = Guid.ParseExact(r.GetString(8), "D"), RecipientId = r.IsDBNull(9) ? (Guid?)null : Guid.ParseExact(r.GetString(9), "D"),
                            State = r.GetString(10), BackupOffer = r.IsDBNull(11) ? null : r.GetString(11),
                            SealedHeadSeq = r.IsDBNull(12) ? (long?)null : r.GetInt64(12), SealedHeadMac = r.IsDBNull(13) ? null : (byte[])r[13], SealedFinalHash = r.IsDBNull(14) ? null : (byte[])r[14],
                        });
            }
            return list;
        }

        public static void Insert(SqliteConnection c, SqliteTransaction tx, RotationRow row, DateTime now)
        {
            AccountStore.Exec(c, tx, "INSERT INTO rotation_operation(" + Cols + ", created_utc, updated_utc) VALUES ($op,$k,$role,$i,$sg,$sn,$tg,$tn,$init,$rec,$st,$bo,$hs,$hm,$fh,$t,$t);",
                ("$op", row.OpId.ToString("D")), ("$k", row.Kind), ("$role", row.Role), ("$i", row.InstallId.ToString("D")),
                ("$sg", row.SourceGenerationId), ("$sn", row.SourceGenerationNumber), ("$tg", row.TargetGenerationId), ("$tn", row.TargetGenerationNumber),
                ("$init", row.InitiatorId.ToString("D")), ("$rec", (object)row.RecipientId?.ToString("D") ?? DBNull.Value), ("$st", row.State),
                ("$bo", (object)row.BackupOffer ?? DBNull.Value), ("$hs", (object)row.SealedHeadSeq ?? DBNull.Value), ("$hm", (object)row.SealedHeadMac ?? DBNull.Value),
                ("$fh", (object)row.SealedFinalHash ?? DBNull.Value), ("$t", AccountStore.Ts(now)));
        }

        /// <summary>Compare-and-set of the target state; false when the row is not in the expected state.</summary>
        public static bool SetTargetState(SqliteConnection c, SqliteTransaction tx, Guid opId, string expected, string next, string backupOffer, DateTime now)
            => AccountStore.Exec(c, tx, "UPDATE rotation_operation SET state=$n, backup_offer=COALESCE($bo, backup_offer), updated_utc=$t WHERE op_id=$op AND role='target' AND state=$e;",
                ("$n", next), ("$bo", (object)backupOffer ?? DBNull.Value), ("$t", AccountStore.Ts(now)), ("$op", opId.ToString("D")), ("$e", expected)) == 1;

        public static bool SetBackupOffer(SqliteConnection c, SqliteTransaction tx, Guid opId, string expectedOffer, string offer, DateTime now)
            => AccountStore.Exec(c, tx, "UPDATE rotation_operation SET backup_offer=$bo, updated_utc=$t WHERE op_id=$op AND role='target' AND state='committed' AND backup_offer=$e;",
                ("$bo", offer), ("$t", AccountStore.Ts(now)), ("$op", opId.ToString("D")), ("$e", expectedOffer)) == 1;

        public static bool DeleteSource(SqliteConnection c, SqliteTransaction tx, Guid opId)
            => AccountStore.Exec(c, tx, "DELETE FROM rotation_operation WHERE op_id=$op AND role='source' AND state='preparing';", ("$op", opId.ToString("D"))) == 1;

        /// <summary>
        /// Compare-and-set of the durable license floor (§18.8): accepted when the revision is higher, or equal with
        /// an established identical payload. Returns "accepted", "unchanged" or "conflict"/"lower".
        /// </summary>
        public static string AdvanceLicenseFloor(SqliteConnection c, SqliteTransaction tx, long revision, byte[] payloadSha256)
        {
            var g = Read(c, tx);
            if (revision > g.LicenseMaxRevision)
            {
                int n = AccountStore.Exec(c, tx, "UPDATE installation_info SET license_max_revision=$r, license_payload_sha256=$h, license_floor_state=1 WHERE id=1 AND license_max_revision < $r;",
                    ("$r", revision), ("$h", payloadSha256));
                return n == 1 ? "accepted" : "conflict";
            }
            if (revision == g.LicenseMaxRevision)
            {
                if (g.LicenseFloorState == 1 && g.LicensePayloadSha256 != null && ParvNegar.Security.Bytes.FixedTimeEquals(g.LicensePayloadSha256, payloadSha256)) return "unchanged";
                return "conflict";
            }
            return "lower";
        }

        public static void InitializeLicenseFloor(SqliteConnection c, SqliteTransaction tx, long floor, byte[] payloadSha256OrNull)
        {
            AccountStore.Exec(c, tx, "UPDATE installation_info SET license_max_revision=$r, license_payload_sha256=$h, license_floor_state=$s WHERE id=1 AND license_floor_state=0;",
                ("$r", floor), ("$h", (object)payloadSha256OrNull ?? DBNull.Value), ("$s", payloadSha256OrNull != null ? 1 : 2));
        }
    }
}
