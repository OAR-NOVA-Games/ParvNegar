using System;
using System.Linq;
using Microsoft.Data.Sqlite;
using ParvNegar.Application.Security;
using ParvNegar.Security;
using ParvNegar.Storage;
using ParvNegar.Tests.Shared;
using Xunit;

namespace ParvNegar.Application.Tests
{
    /// <summary>
    /// Sealed audit segments (PHASE-03A-DESIGN §18.7) with small retention limits, so that many generations, pruning
    /// into historical segments and descriptor folding are exercised quickly. Synthetic events only.
    /// </summary>
    public class AuditGenerationTests
    {
        public AuditGenerationTests() { TestEnvironment.AssertExpectedArchitecture(); }

        private sealed class Db : IDisposable
        {
            public readonly TempDir Dir = new TempDir("audit");
            public readonly SqliteConnection C;
            public readonly Guid Install = Guid.NewGuid();
            public readonly TestClock Clock = new TestClock();
            public byte[] Key = CryptoRandom.Bytes(32);
            public long Generation = 1;
            public string GenerationId = Generations.LegacyId;

            public Db()
            {
                C = EncryptedDatabase.Create(Dir.File("a.db"), CryptoRandom.Bytes(32));
                MigrationRunner.Migrate(C, MigrationRunner.Embedded());
                using (var tx = C.BeginTransaction())
                {
                    AccountStore.Exec(C, tx, "INSERT INTO installation_info(id, install_id, license_id, provisioning_id, created_utc, recovery_envelope_id, recovery_revision, recovery_confirmed, device_generation) VALUES (1,$i,$l,$p,'2026-12-04T08:00:00.000Z',$r,1,1,1);",
                        ("$i", Install.ToString("D")), ("$l", Guid.NewGuid().ToString("D")), ("$p", Guid.NewGuid().ToString("D")), ("$r", Guid.NewGuid().ToString("D")));
                    AuditLog.Initialize(C, tx);
                    tx.Commit();
                }
            }

            public AuditLog Log(int maxEvents, int maxSegments) => new AuditLog(C, Key, Clock, maxEvents, maxSegments);

            public void Events(int n, int maxEvents, int maxSegments)
            {
                for (int i = 0; i < n; i++) { Clock.Advance(TimeSpan.FromSeconds(1)); Log(maxEvents, maxSegments).Append("synthetic.event", null, "s" + i, "ok", "generation " + Generation); }
            }

            /// <summary>What a rotation does to the audit tables inside the target generation.</summary>
            public void Rotate(int maxEvents, int maxSegments)
            {
                Assert.True(Log(maxEvents, maxSegments).Verify().Intact);
                var oldId = GenerationId; var oldNumber = Generation;
                Generation++; GenerationId = Generations.NewId();
                Key = CryptoRandom.Bytes(32);
                using (var tx = C.BeginTransaction())
                {
                    AccountStore.Exec(C, tx, "UPDATE installation_info SET generation_id=$g, generation_number=$n WHERE id=1;", ("$g", GenerationId), ("$n", Generation));
                    AuditLog.SealAndTransition(C, tx, Key, Clock, Install, oldId, oldNumber, Guid.NewGuid(), maxSegments, maxEvents);
                    tx.Commit();
                }
            }

            public long Count() => long.Parse(Scalar("SELECT count(*) FROM audit_event;"));
            public string Scalar(string sql) { using (var cmd = C.CreateCommand()) { cmd.CommandText = sql; return Convert.ToString(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture); } }

            public void Dispose() { C.Dispose(); SqliteConnection.ClearAllPools(); Dir.Dispose(); }
        }

        [Fact]
        public void Twenty_generations_keep_descriptors_bounded_and_the_retained_history_verifies()
        {
            using (var d = new Db())
            {
                const int maxEvents = 40, maxSegments = 4;
                for (int g = 0; g < 20; g++)
                {
                    d.Events(3 + g % 5, maxEvents, maxSegments);
                    d.Rotate(maxEvents, maxSegments);
                    var v = d.Log(maxEvents, maxSegments).Verify();
                    Assert.True(v.Intact, "generation " + d.Generation + ": " + v.Problem);
                    Assert.True(v.Segments <= maxSegments);
                    Assert.Equal(d.Generation - 1, v.Segments + v.DroppedSegments);
                    Assert.True(d.Count() <= maxEvents);
                }
                Assert.Equal(maxSegments.ToString(), d.Scalar("SELECT count(*) FROM audit_segment;"));
            }
        }

        [Fact]
        public void Pruning_into_sealed_segments_moves_their_anchors_and_still_verifies_including_fully_pruned_segments()
        {
            using (var d = new Db())
            {
                const int maxEvents = 25, maxSegments = 16;
                d.Events(10, maxEvents, maxSegments);
                d.Rotate(maxEvents, maxSegments);
                d.Events(10, maxEvents, maxSegments);
                d.Rotate(maxEvents, maxSegments);
                long hist = -1;
                for (int i = 0; i < 40; i++)
                {
                    d.Events(1, maxEvents, maxSegments);
                    var v = d.Log(maxEvents, maxSegments).Verify();
                    Assert.True(v.Intact, v.Problem);
                    Assert.True(hist < 0 || v.HistoricalEvents <= hist);
                    hist = v.HistoricalEvents;
                }
                Assert.Equal(0, hist); // every historical row pruned; descriptors remain and still verify
                Assert.Equal("2", d.Scalar("SELECT count(*) FROM audit_segment;"));
                Assert.Equal("1", d.Scalar("SELECT count(*) FROM audit_segment WHERE anchor_seq = last_seq AND generation = 1;"));
            }
        }

        [Fact]
        public void A_generation_with_no_events_of_its_own_seals_and_verifies()
        {
            using (var d = new Db())
            {
                d.Rotate(AuditLog.MaxEvents, AuditLog.MaxSegments);
                d.Rotate(AuditLog.MaxEvents, AuditLog.MaxSegments);
                d.Rotate(AuditLog.MaxEvents, AuditLog.MaxSegments);
                var v = d.Log(AuditLog.MaxEvents, AuditLog.MaxSegments).Verify();
                Assert.True(v.Intact, v.Problem);
                Assert.Equal(3, v.Segments);
            }
        }

        [Fact]
        public void A_historical_chain_cannot_be_verified_with_a_wrong_current_key()
        {
            using (var d = new Db())
            {
                d.Events(5, AuditLog.MaxEvents, AuditLog.MaxSegments);
                d.Rotate(AuditLog.MaxEvents, AuditLog.MaxSegments);
                Assert.False(new AuditLog(d.C, CryptoRandom.Bytes(32), d.Clock).Verify().Intact);
            }
        }

        [Fact]
        public void Separator_characters_cannot_create_ambiguous_events()
        {
            using (var d = new Db())
            {
                d.Log(AuditLog.MaxEvents, AuditLog.MaxSegments).Append("synthetic.event", null, "a\u001fb", "ok", "x\u0000y");
                Assert.Equal("a�b", d.Scalar("SELECT subject FROM audit_event WHERE seq=1;"));
                Assert.Equal("x�y", d.Scalar("SELECT detail FROM audit_event WHERE seq=1;"));
                d.Rotate(AuditLog.MaxEvents, AuditLog.MaxSegments);
                Assert.True(d.Log(AuditLog.MaxEvents, AuditLog.MaxSegments).Verify().Intact);
            }
        }

        [Fact]
        public void Phase_2_rows_without_a_generation_column_value_verify_as_generation_1()
        {
            using (var d = new Db())
            {
                d.Events(3, AuditLog.MaxEvents, AuditLog.MaxSegments);
                Assert.Equal("3", d.Scalar("SELECT count(*) FROM audit_event WHERE generation = 1;"));
                Assert.True(d.Log(AuditLog.MaxEvents, AuditLog.MaxSegments).Verify().Intact);
            }
        }

        [Fact]
        public void Maximum_retained_events_across_generations_verify_within_the_limit()
        {
            using (var d = new Db())
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                using (var tx = d.C.BeginTransaction())
                {
                    var log = d.Log(AuditLog.MaxEvents, AuditLog.MaxSegments);
                    for (int i = 0; i < 20000; i++) log.Append("synthetic.event", null, "s" + i, "ok", "bulk", tx: tx);
                    tx.Commit();
                }
                d.Rotate(AuditLog.MaxEvents, AuditLog.MaxSegments);
                using (var tx = d.C.BeginTransaction())
                {
                    var log = d.Log(AuditLog.MaxEvents, AuditLog.MaxSegments);
                    for (int i = 0; i < 31000; i++) log.Append("synthetic.event", null, "t" + i, "ok", "bulk", tx: tx);
                    tx.Commit();
                }
                Assert.Equal(AuditLog.MaxEvents.ToString(), d.Scalar("SELECT count(*) FROM audit_event;"));
                var verify = System.Diagnostics.Stopwatch.StartNew();
                var v = d.Log(AuditLog.MaxEvents, AuditLog.MaxSegments).Verify();
                verify.Stop();
                Assert.True(v.Intact, v.Problem);
                Assert.True(v.HistoricalEvents > 0 && v.CheckedEvents > 0);
                Console.WriteLine("AUDIT_VERIFY_MS=" + verify.ElapsedMilliseconds + " EVENTS=" + AuditLog.MaxEvents + " TOTAL_MS=" + sw.ElapsedMilliseconds);
            }
        }
    }
}
