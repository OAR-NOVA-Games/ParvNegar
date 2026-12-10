using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using ParvNegar.Security;
using ParvNegar.Storage;
using ParvNegar.Tests.Shared;
using Xunit;

namespace ParvNegar.Storage.Tests
{
    /// <summary>
    /// Phase 3A provider spike (PHASE-03A-DESIGN §6.3, approval prompt §5): demonstrates on the pinned SQLite3MC
    /// profile that copy-then-rekey works as the rotation design assumes. Every claim the design makes about the
    /// provider has a test here; nothing is assumed from documentation alone.
    /// </summary>
    public class ProviderRekeyTests
    {
        private const string Canary = "PARVNEGAR_REKEY_CANARY_SYNTHETIC_41c9";
        private const string PersianCanary = "پرونگار-کلید-نمونه";

        public ProviderRekeyTests() { TestEnvironment.AssertExpectedArchitecture(); }

        private static void Seed(SqliteConnection c, int rows)
        {
            EncryptedDatabase.Exec(c, "CREATE TABLE parent(id INTEGER PRIMARY KEY, name TEXT NOT NULL) STRICT;");
            EncryptedDatabase.Exec(c, "CREATE TABLE child(id INTEGER PRIMARY KEY, parent_id INTEGER NOT NULL REFERENCES parent(id), v TEXT NOT NULL, b BLOB NOT NULL) STRICT;");
            EncryptedDatabase.Exec(c, "CREATE INDEX ix_child_parent ON child(parent_id);");
            using (var tx = c.BeginTransaction())
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                for (int p = 1; p <= 10; p++) { cmd.CommandText = "INSERT INTO parent(id, name) VALUES (" + p + ", 'p" + p + "');"; cmd.ExecuteNonQuery(); }
                cmd.CommandText = "INSERT INTO child(parent_id, v, b) VALUES ($p, $v, randomblob(300));";
                var pp = cmd.Parameters.Add("$p", SqliteType.Integer);
                var pv = cmd.Parameters.Add("$v", SqliteType.Text);
                for (int i = 0; i < rows; i++) { pp.Value = 1 + i % 10; pv.Value = Canary + " " + PersianCanary + " " + i; cmd.ExecuteNonQuery(); }
                tx.Commit();
            }
        }

        /// <summary>SHA-256 over every row of every user table, in primary-key order: logical equality, not just counts.</summary>
        internal static string ContentDigest(SqliteConnection c)
        {
            var tables = new List<string>();
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
                using (var r = cmd.ExecuteReader()) while (r.Read()) tables.Add(r.GetString(0));
            }
            using (var h = System.Security.Cryptography.SHA256.Create())
            {
                foreach (var t in tables)
                    using (var cmd = c.CreateCommand())
                    {
                        cmd.CommandText = "SELECT * FROM \"" + t.Replace("\"", "\"\"") + "\" ORDER BY rowid;";
                        using (var r = cmd.ExecuteReader())
                        {
                            var name = Encoding.UTF8.GetBytes("T:" + t + "\n");
                            h.TransformBlock(name, 0, name.Length, null, 0);
                            while (r.Read())
                                for (int i = 0; i < r.FieldCount; i++)
                                {
                                    var v = r.IsDBNull(i) ? new byte[] { 0 } : r.GetValue(i) is byte[] bb ? bb : Encoding.UTF8.GetBytes("v:" + Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture));
                                    var len = BitConverter.GetBytes(v.Length);
                                    h.TransformBlock(len, 0, 4, null, 0);
                                    h.TransformBlock(v, 0, v.Length, null, 0);
                                }
                        }
                    }
                h.TransformFinalBlock(new byte[0], 0, 0);
                return Bytes.ToHex(h.Hash);
            }
        }

        private static List<string> PlaintextHits(string dir, params byte[][] secrets)
        {
            var patterns = new List<byte[]> { Encoding.UTF8.GetBytes(Canary), Encoding.Unicode.GetBytes(Canary), Encoding.UTF8.GetBytes(PersianCanary), Encoding.ASCII.GetBytes("SQLite format 3") };
            patterns.AddRange(secrets);
            patterns.AddRange(secrets.Select(s => Encoding.ASCII.GetBytes(Bytes.ToHex(s))));
            var hits = new List<string>();
            foreach (var f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                byte[] b;
                using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { b = new byte[fs.Length]; ChunkedAead.ReadFull(fs, b); }
                foreach (var p in patterns) if (IndexOf(b, p) >= 0) hits.Add(Path.GetFileName(f) + ":" + p.Length);
            }
            return hits;
        }

        private static int IndexOf(byte[] h, byte[] n)
        {
            for (int i = 0; i <= h.Length - n.Length; i++) { int j = 0; while (j < n.Length && h[i + j] == n[j]) j++; if (j == n.Length) return i; }
            return -1;
        }

        [Fact]
        public void Copy_then_rekey_rejects_old_key_preserves_content_profile_and_integrity()
        {
            using (var src = new TempDir("rk-src"))
            using (var stage = new TempDir("rk-stage"))
            {
                var k1 = CryptoRandom.Bytes(32); var k2 = CryptoRandom.Bytes(32);
                string before;
                using (var c = EncryptedDatabase.Create(src.File("g1.db"), k1))
                {
                    Seed(c, 2000);
                    before = ContentDigest(c);
                    EncryptedDatabase.Checkpoint(c);
                    Assert.Equal("0", EncryptedDatabase.Scalar(c, "PRAGMA wal_checkpoint(TRUNCATE);").Substring(0, 1)); // busy = 0
                }
                SqliteConnection.ClearAllPools();
                // Only the main file is copied: the snapshot can never pair with the source's -wal/-shm.
                File.Copy(src.File("g1.db"), stage.File("g2.db.rekeying"));
                using (var c = EncryptedDatabase.Open(stage.File("g2.db.rekeying"), k1))
                {
                    EncryptedDatabase.Rekey(c, k2);
                    EncryptedDatabase.Checkpoint(c);
                }
                File.Move(stage.File("g2.db.rekeying"), stage.File("g2.db"));
                Assert.False(File.Exists(stage.File("g2.db.rekeying-journal")), "rekey left a rollback journal");

                Assert.Throws<DatabaseKeyException>(() => EncryptedDatabase.Open(stage.File("g2.db"), k1));
                using (var c = EncryptedDatabase.Open(stage.File("g2.db"), k2))
                {
                    Assert.Equal("ok", EncryptedDatabase.Scalar(c, "PRAGMA integrity_check;"));
                    Assert.Equal("", EncryptedDatabase.Scalar(c, "PRAGMA foreign_key_check;"));
                    Assert.Equal(before, ContentDigest(c));
                }
                // The source generation is untouched and still opens with its own key only.
                using (var c = EncryptedDatabase.Open(src.File("g1.db"), k1)) Assert.Equal(before, ContentDigest(c));
                Assert.Throws<DatabaseKeyException>(() => EncryptedDatabase.Open(src.File("g1.db"), k2));
                Assert.Empty(PlaintextHits(stage.Path, k1, k2));
                Assert.Empty(PlaintextHits(src.Path, k1, k2));
            }
        }

        [Fact]
        public void Rekeyed_copy_keeps_the_fixed_cipher_profile()
        {
            using (var d = new TempDir("rk-prof"))
            {
                var k1 = CryptoRandom.Bytes(32); var k2 = CryptoRandom.Bytes(32);
                using (var c = EncryptedDatabase.Create(d.File("a.db"), k1)) Seed(c, 10);
                using (var c = EncryptedDatabase.Open(d.File("a.db"), k1)) EncryptedDatabase.Rekey(c, k2);
                // A raw connection that sets a different cipher must fail with the new key: the file is chacha20 (sqleet).
                EncryptedDatabase.InitializeProvider();
                using (var raw = new SqliteConnection(EncryptedDatabase.ConnectionStringFor(d.File("a.db"), SqliteOpenMode.ReadOnly)))
                {
                    raw.Open();
                    EncryptedDatabase.Exec(raw, "PRAGMA cipher='aes256cbc';");
                    EncryptedDatabase.Exec(raw, "PRAGMA hexkey='" + Bytes.ToHex(k2) + "';");
                    Assert.ThrowsAny<SqliteException>(() => EncryptedDatabase.Scalar(raw, "SELECT count(*) FROM sqlite_master;"));
                }
                using (var c = EncryptedDatabase.Open(d.File("a.db"), k2))
                {
                    Assert.Equal(CipherProfile.Cipher, EncryptedDatabase.Scalar(c, "PRAGMA cipher;"));
                    Assert.Equal("10", EncryptedDatabase.Scalar(c, "SELECT count(*) FROM child;"));
                }
            }
        }

        [Fact]
        public void Rollback_journal_of_an_open_transaction_is_encrypted()
        {
            // DELETE journal mode is what Rekey uses. Force page spills so the hot journal holds original pages
            // (which contain the canaries) while the transaction is still open, then scan it.
            using (var d = new TempDir("rk-jrnl"))
            {
                var k = CryptoRandom.Bytes(32);
                using (var c = EncryptedDatabase.Create(d.File("a.db"), k)) Seed(c, 3000);
                using (var c = EncryptedDatabase.Open(d.File("a.db"), k))
                {
                    EncryptedDatabase.Checkpoint(c);
                    EncryptedDatabase.Exec(c, "PRAGMA journal_mode=DELETE;");
                    EncryptedDatabase.Exec(c, "PRAGMA cache_size=8;");
                    using (var tx = c.BeginTransaction())
                    {
                        EncryptedDatabase.Exec(c, "UPDATE child SET v = 'x' || id, b = randomblob(300);", tx);
                        var journal = d.File("a.db-journal");
                        Assert.True(File.Exists(journal), "expected a hot rollback journal");
                        Assert.True(new FileInfo(journal).Length > 64 * 1024, "journal too small to contain spilled pages");
                        Assert.Empty(PlaintextHits(d.Path, k));
                        tx.Rollback();
                    }
                    Assert.Equal("3000", EncryptedDatabase.Scalar(c, "SELECT count(*) FROM child WHERE v LIKE '" + Canary + "%';"));
                }
            }
        }

        [Fact]
        public void Wrong_old_key_cannot_rekey_and_leaves_the_copy_unchanged()
        {
            using (var d = new TempDir("rk-wrong"))
            {
                var k1 = CryptoRandom.Bytes(32);
                using (var c = EncryptedDatabase.Create(d.File("a.db"), k1)) Seed(c, 5);
                var bytes = File.ReadAllBytes(d.File("a.db"));
                Assert.Throws<DatabaseKeyException>(() => EncryptedDatabase.Open(d.File("a.db"), CryptoRandom.Bytes(32)));
                Assert.Equal(Bytes.ToHex(Bytes.Sha256(bytes)), Bytes.ToHex(Bytes.Sha256(File.ReadAllBytes(d.File("a.db")))));
            }
        }
    }
}
