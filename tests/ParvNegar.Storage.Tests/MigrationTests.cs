using System.Collections.Generic;
using System.Linq;
using Microsoft.Data.Sqlite;
using ParvNegar.Security;
using ParvNegar.Storage;
using ParvNegar.Tests.Shared;
using Xunit;

namespace ParvNegar.Storage.Tests
{
    public class MigrationTests
    {
        public MigrationTests() { TestEnvironment.AssertExpectedArchitecture(); }

        [Fact]
        public void Embedded_migrations_apply_once_and_are_idempotent()
        {
            using (var d = new TempDir("mig"))
            using (var c = EncryptedDatabase.Create(d.File("a.db"), CryptoRandom.Bytes(32)))
            {
                var all = MigrationRunner.Embedded();
                Assert.True(all.Count >= 1);
                Assert.Equal(all.Count, MigrationRunner.Migrate(c, all));
                Assert.Equal(0, MigrationRunner.Migrate(c, all));
                Assert.Equal(all.Count, MigrationRunner.CurrentVersion(c));
                Assert.Equal(all.Count.ToString(), EncryptedDatabase.Scalar(c, "PRAGMA user_version;"));
                foreach (var t in new[] { "school_profile", "academic_year", "classroom", "student", "enrollment" })
                    Assert.Equal("1", EncryptedDatabase.Scalar(c, "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='" + t + "';"));
            }
        }

        [Fact]
        public void Existing_schema_1_database_with_data_upgrades_to_schema_2_and_keeps_its_data()
        {
            var key = CryptoRandom.Bytes(32);
            using (var d = new TempDir("mig12"))
            {
                var all = MigrationRunner.Embedded();
                Assert.True(all.Count >= 2);
                Fixtures.Ids ids;
                string before;
                using (var c = EncryptedDatabase.Create(d.File("a.db"), key))
                {
                    Assert.Equal(1, MigrationRunner.Migrate(c, all.Take(1).ToList())); // a Phase 1 installation
                    Fixtures.SeedMinimal(c, out ids);
                    before = EncryptedDatabase.Scalar(c, "SELECT group_concat(id || full_name || national_id) FROM student;");
                    Assert.Equal("0", EncryptedDatabase.Scalar(c, "SELECT count(*) FROM sqlite_master WHERE name='account';"));
                    EncryptedDatabase.Checkpoint(c);
                }
                SqliteConnection.ClearAllPools();
                using (var c = EncryptedDatabase.Open(d.File("a.db"), key)) // opened by Phase 2 code
                {
                    Assert.Equal(all.Count - 1, MigrationRunner.Migrate(c, all));
                    Assert.Equal(all.Count, MigrationRunner.CurrentVersion(c));
                    Assert.Equal(before, EncryptedDatabase.Scalar(c, "SELECT group_concat(id || full_name || national_id) FROM student;"));
                    foreach (var t in new[] { "installation_info", "account", "account_permission", "audit_event", "audit_state" })
                        Assert.Equal("1", EncryptedDatabase.Scalar(c, "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='" + t + "';"));
                    Assert.Equal("ok", EncryptedDatabase.Scalar(c, "PRAGMA integrity_check;"));
                    Assert.Equal("0", EncryptedDatabase.Scalar(c, "SELECT count(*) FROM pragma_foreign_key_check;"));
                }
                SqliteConnection.ClearAllPools();
            }
        }

        [Fact]
        public void Failed_migration_rolls_back_completely()
        {
            using (var d = new TempDir("mig"))
            using (var c = EncryptedDatabase.Create(d.File("a.db"), CryptoRandom.Bytes(32)))
            {
                var list = MigrationRunner.Embedded().ToList();
                MigrationRunner.Migrate(c, list);
                int v = list.Count;
                list.Add(new Migration(v + 1, "broken", "CREATE TABLE partial_one(a INTEGER); INSERT INTO no_such_table VALUES (1);"));
                var ex = Assert.Throws<MigrationException>(() => MigrationRunner.Migrate(c, list));
                Assert.Contains("rolled back", ex.Message);
                Assert.Equal(v, MigrationRunner.CurrentVersion(c));
                Assert.Equal(v.ToString(), EncryptedDatabase.Scalar(c, "PRAGMA user_version;"));
                Assert.Equal("0", EncryptedDatabase.Scalar(c, "SELECT count(*) FROM sqlite_master WHERE name='partial_one';"));
            }
        }

        [Fact]
        public void Phase_3A_schema_3_database_with_data_upgrades_to_schema_4_and_keeps_its_data()
        {
            var key = CryptoRandom.Bytes(32);
            using (var d = new TempDir("mig34"))
            {
                var all = MigrationRunner.Embedded();
                Assert.Equal(5, all.Count);
                Fixtures.Ids ids;
                string before;
                using (var c = EncryptedDatabase.Create(d.File("a.db"), key))
                {
                    Assert.Equal(3, MigrationRunner.Migrate(c, all.Take(3).ToList())); // a Phase 3A installation
                    Fixtures.SeedMinimal(c, out ids);
                    before = EncryptedDatabase.Scalar(c, "SELECT group_concat(id || full_name || national_id || is_target_group) FROM student;");
                    Assert.Equal(3, MigrationRunner.VerifyApplied(c, all));
                    EncryptedDatabase.Checkpoint(c);
                }
                SqliteConnection.ClearAllPools();
                using (var c = EncryptedDatabase.Open(d.File("a.db"), key))
                {
                    Assert.Equal(2, MigrationRunner.Migrate(c, all)); // schema 4 and schema 5
                    Assert.Equal(5, MigrationRunner.CurrentVersion(c));
                    Assert.Equal(5, MigrationRunner.VerifyApplied(c, all));
                    Assert.Equal(before, EncryptedDatabase.Scalar(c, "SELECT group_concat(id || full_name || national_id || is_target_group) FROM student;"));
                    Assert.Equal("دانش‌آموز نمونه یک", EncryptedDatabase.Scalar(c, "SELECT first_name FROM student;"));
                    Assert.Equal(ids.School.ToString(), EncryptedDatabase.Scalar(c, "SELECT school_id FROM student;"));
                    Assert.Equal("2", EncryptedDatabase.Scalar(c, "SELECT target_group FROM enrollment;")); // never inferred from the legacy flag
                    Assert.Equal("0", EncryptedDatabase.Scalar(c, "SELECT defaults_pending FROM enrollment;"));
                    foreach (var t in new[] { "teacher", "priority_option", "subject", "subject_offering", "assessment_period", "enrollment_guardian", "promotion_operation", "promotion_item", "year_correction" })
                        Assert.Equal("1", EncryptedDatabase.Scalar(c, "SELECT count(*) FROM sqlite_master WHERE type='table' AND name='" + t + "';"));
                    Assert.Equal("ok", EncryptedDatabase.Scalar(c, "PRAGMA integrity_check;"));
                    Assert.Equal("0", EncryptedDatabase.Scalar(c, "SELECT count(*) FROM pragma_foreign_key_check;"));
                }
                SqliteConnection.ClearAllPools();
            }
        }

        [Fact]
        public void Failed_schema_4_migration_leaves_the_schema_3_database_unchanged()
        {
            using (var d = new TempDir("mig4f"))
            using (var c = EncryptedDatabase.Create(d.File("a.db"), CryptoRandom.Bytes(32)))
            {
                var all = MigrationRunner.Embedded().ToList();
                MigrationRunner.Migrate(c, all.Take(3).ToList());
                Fixtures.SeedMinimal(c, out _);
                var schema = EncryptedDatabase.Scalar(c, "SELECT group_concat(name || sql) FROM (SELECT name, sql FROM sqlite_master ORDER BY name);");
                var broken = new List<Migration>(all.Take(3)) { new Migration(4, all[3].Name, all[3].Sql + "\nINSERT INTO no_such_table VALUES (1);\n") };
                var ex = Assert.Throws<MigrationException>(() => MigrationRunner.Migrate(c, broken));
                Assert.Contains("rolled back", ex.Message);
                Assert.Equal(3, MigrationRunner.CurrentVersion(c));
                Assert.Equal(schema, EncryptedDatabase.Scalar(c, "SELECT group_concat(name || sql) FROM (SELECT name, sql FROM sqlite_master ORDER BY name);"));
                Assert.Equal("0", EncryptedDatabase.Scalar(c, "SELECT count(*) FROM pragma_table_info('student') WHERE name='first_name';"));
                // The real migrations still apply afterwards.
                Assert.Equal(2, MigrationRunner.Migrate(c, all));
            }
        }

        [Fact]
        public void Phase_3B_schema_4_database_with_school_data_upgrades_to_schema_5_and_keeps_every_row()
        {
            var key = CryptoRandom.Bytes(32);
            using (var d = new TempDir("mig45"))
            {
                var all = MigrationRunner.Embedded();
                string before;
                using (var c = EncryptedDatabase.Create(d.File("a.db"), key))
                {
                    Assert.Equal(4, MigrationRunner.Migrate(c, all.Take(4).ToList())); // a Phase 3B installation
                    Fixtures.SeedMinimal(c, out var ids);
                    EncryptedDatabase.Exec(c, "INSERT INTO teacher(id, school_id, name, created_utc, updated_utc) VALUES ('t1','" + ids.School + "','آموزگار','2026-01-01','2026-01-01');");
                    EncryptedDatabase.Exec(c, "INSERT INTO enrollment_guardian(enrollment_id, relation, name) SELECT id, 2, 'مادر' FROM enrollment;");
                    before = Dump(c);
                    EncryptedDatabase.Checkpoint(c);
                }
                SqliteConnection.ClearAllPools();
                using (var c = EncryptedDatabase.Open(d.File("a.db"), key))
                {
                    Assert.Equal(1, MigrationRunner.Migrate(c, all));
                    Assert.Equal(5, MigrationRunner.CurrentVersion(c));
                    Assert.Equal(before, Dump(c));
                    foreach (var t in new[] { "talent_category", "talent_option", "record_section", "assessment_entry", "assessment_remark", "assessment_summary", "season_status", "visit_record", "talent_form", "talent_selection" })
                        Assert.Equal("0", EncryptedDatabase.Scalar(c, "SELECT count(*) FROM " + t + ";")); // nothing is seeded, nothing inferred
                    Assert.Equal("ok", EncryptedDatabase.Scalar(c, "PRAGMA integrity_check;"));
                    Assert.Equal("0", EncryptedDatabase.Scalar(c, "SELECT count(*) FROM pragma_foreign_key_check;"));
                }
                SqliteConnection.ClearAllPools();
            }
        }

        /// <summary>Every row of every schema 4 table (schema_migrations excluded).</summary>
        private static string Dump(SqliteConnection c)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var t in new[] { "school_profile", "academic_year", "classroom", "teacher", "student", "enrollment", "enrollment_guardian", "priority_option", "subject",
                                      "subject_offering", "assessment_period", "promotion_operation", "promotion_item", "year_correction", "account", "audit_event" })
            {
                sb.Append(t).Append(':');
                using (var cmd = new SqliteCommand("SELECT * FROM " + t + " ORDER BY rowid;", c))
                using (var r = cmd.ExecuteReader())
                    while (r.Read())
                        for (int i = 0; i < r.FieldCount; i++) sb.Append(r.IsDBNull(i) ? "∅" : System.Convert.ToString(r.GetValue(i), System.Globalization.CultureInfo.InvariantCulture)).Append('|');
                sb.Append('\n');
            }
            return sb.ToString();
        }

        [Fact]
        public void Failed_schema_5_migration_leaves_the_schema_4_database_unchanged()
        {
            using (var d = new TempDir("mig5f"))
            using (var c = EncryptedDatabase.Create(d.File("a.db"), CryptoRandom.Bytes(32)))
            {
                var all = MigrationRunner.Embedded().ToList();
                MigrationRunner.Migrate(c, all.Take(4).ToList());
                Fixtures.SeedMinimal(c, out _);
                var schema = EncryptedDatabase.Scalar(c, "SELECT group_concat(name || sql) FROM (SELECT name, sql FROM sqlite_master ORDER BY name);");
                var broken = new List<Migration>(all.Take(4)) { new Migration(5, all[4].Name, all[4].Sql + "\nINSERT INTO no_such_table VALUES (1);\n") };
                Assert.Contains("rolled back", Assert.Throws<MigrationException>(() => MigrationRunner.Migrate(c, broken)).Message);
                Assert.Equal(4, MigrationRunner.CurrentVersion(c));
                Assert.Equal(schema, EncryptedDatabase.Scalar(c, "SELECT group_concat(name || sql) FROM (SELECT name, sql FROM sqlite_master ORDER BY name);"));
                Assert.Equal("0", EncryptedDatabase.Scalar(c, "SELECT count(*) FROM sqlite_master WHERE name='record_section';"));
                Assert.Equal(1, MigrationRunner.Migrate(c, all));
            }
        }

        [Fact]
        public void Verify_applied_writes_nothing_and_refuses_newer_or_changed_schemas()
        {
            using (var d = new TempDir("migv"))
            using (var c = EncryptedDatabase.Create(d.File("a.db"), CryptoRandom.Bytes(32)))
            {
                var all = MigrationRunner.Embedded().ToList();
                var master = EncryptedDatabase.Scalar(c, "SELECT group_concat(name) FROM sqlite_master;");
                Assert.Equal(0, MigrationRunner.VerifyApplied(c, all));
                Assert.Equal(master, EncryptedDatabase.Scalar(c, "SELECT group_concat(name) FROM sqlite_master;"));
                MigrationRunner.Migrate(c, all.Take(3).ToList());
                Assert.Equal(3, MigrationRunner.VerifyApplied(c, all));
                Assert.Equal(3, MigrationRunner.CurrentVersion(c));
                MigrationRunner.Migrate(c, all);
                // Phase 3A (three migrations) and Phase 3B (four) binaries refuse the schema 5 database before writing.
                Assert.Contains("newer", Assert.Throws<MigrationException>(() => MigrationRunner.VerifyApplied(c, all.Take(3).ToList())).Message);
                Assert.Contains("newer", Assert.Throws<MigrationException>(() => MigrationRunner.Migrate(c, all.Take(3).ToList())).Message);
                Assert.Contains("newer", Assert.Throws<MigrationException>(() => MigrationRunner.VerifyApplied(c, all.Take(4).ToList())).Message);
                Assert.Contains("newer", Assert.Throws<MigrationException>(() => MigrationRunner.Migrate(c, all.Take(4).ToList())).Message);
                var changed = all.ToList();
                changed[3] = new Migration(4, all[3].Name, all[3].Sql + "\n-- edited\n");
                Assert.Contains("Checksum mismatch", Assert.Throws<MigrationException>(() => MigrationRunner.VerifyApplied(c, changed)).Message);
            }
        }

        [Fact]
        public void Changed_applied_migration_is_detected()
        {
            using (var d = new TempDir("mig"))
            using (var c = EncryptedDatabase.Create(d.File("a.db"), CryptoRandom.Bytes(32)))
            {
                var list = MigrationRunner.Embedded().ToList();
                MigrationRunner.Migrate(c, list);
                list[0] = new Migration(1, list[0].Name, list[0].Sql + "\n-- edited after release\n");
                var ex = Assert.Throws<MigrationException>(() => MigrationRunner.Migrate(c, list));
                Assert.Contains("Checksum mismatch", ex.Message);
            }
        }

        [Fact]
        public void Database_newer_than_application_is_refused()
        {
            using (var d = new TempDir("mig"))
            using (var c = EncryptedDatabase.Create(d.File("a.db"), CryptoRandom.Bytes(32)))
            {
                var list = MigrationRunner.Embedded().ToList();
                var plus = list.Concat(new[] { new Migration(list.Count + 1, "future", "CREATE TABLE future_x(a INTEGER);") }).ToList();
                MigrationRunner.Migrate(c, plus);
                var ex = Assert.Throws<MigrationException>(() => MigrationRunner.Migrate(c, list));
                Assert.Contains("newer", ex.Message);
            }
        }

        [Fact]
        public void Checksum_ignores_crlf_vs_lf()
        {
            Assert.Equal(new Migration(1, "x", "A\r\nB\r\n").Sha256, new Migration(1, "x", "A\nB\n").Sha256);
        }

        [Fact]
        public void Gaps_in_numbering_are_rejected()
        {
            Assert.Throws<MigrationException>(() => MigrationRunner.Validate(new[] { new Migration(1, "a", "SELECT 1;"), new Migration(3, "c", "SELECT 1;") }));
        }

        [Fact]
        public void Schema_constraints_hold_foreign_keys_and_unique_enrollment()
        {
            using (var d = new TempDir("mig"))
            using (var c = EncryptedDatabase.Create(d.File("a.db"), CryptoRandom.Bytes(32)))
            {
                MigrationRunner.Migrate(c, MigrationRunner.Embedded());
                Fixtures.SeedMinimal(c, out var ids);
                // Second enrollment for the same student/school/year must fail.
                var dup = Assert.Throws<SqliteException>(() => Fixtures.InsertEnrollment(c, ids, System.Guid.NewGuid()));
                Assert.Equal(19, dup.SqliteErrorCode); // SQLITE_CONSTRAINT
                // Orphan reference must fail (foreign_keys=ON).
                var fk = Assert.Throws<SqliteException>(() => EncryptedDatabase.Exec(c,
                    "INSERT INTO classroom(id, academic_year_id, grade, code, name) VALUES ('" + System.Guid.NewGuid() + "', '" + System.Guid.NewGuid() + "', 1, 'X', 'x');"));
                Assert.Equal(19, fk.SqliteErrorCode);
                // National ID: digits only, exactly 10.
                Assert.Throws<SqliteException>(() => EncryptedDatabase.Exec(c,
                    "INSERT INTO student(id, full_name, full_name_key, national_id, is_target_group, created_utc, updated_utc) VALUES ('" + System.Guid.NewGuid() + "', 'n', 'n', '12345', 0, 't', 't');"));
            }
        }
    }
}
