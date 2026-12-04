using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ParvNegar.Application.Security;
using ParvNegar.Application.Tests;
using ParvNegar.Security;
using ParvNegar.Tests.Shared;
using Xunit;

namespace ParvNegar.Qualification.Tests
{
    /// <summary>
    /// Phase 3A performance measurements (PERFORMANCE-REPORT.md): synthetic databases of about 1, 50 and 500 MB,
    /// rotation per step, peak process memory, temporary storage, sign-in and recovery with the production Argon2id
    /// profile. Measurement only on the machine that runs it; it does not qualify the 2 GB / dual-core target.
    /// Results: artifacts\perf\perf-&lt;tfm&gt;-&lt;arch&gt;.tsv. Run with tools\Run-Performance.ps1.
    /// </summary>
    public class RotationPerformanceTests
    {
        private sealed class StepClock : IProgress<RotationStage>
        {
            private readonly Stopwatch _sw = Stopwatch.StartNew();
            public readonly List<(RotationStage stage, long ms)> Marks = new List<(RotationStage, long)>();
            public void Report(RotationStage value) => Marks.Add((value, _sw.ElapsedMilliseconds));
            public long Now => _sw.ElapsedMilliseconds;
        }

        private static long DirBytes(string dir) => Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0;

        private static void Seed(Harness h, long targetBytes)
        {
            var filler = new string('ث', 900); // about 1.8 KB of UTF-8 per row, synthetic
            long rows = Math.Max(100, targetBytes / 2100);
            const int batch = 20000;
            for (long done = 0; done < rows; done += batch)
                h.Sm.Run(h.Sm.Token, Permissions.StudentCreate, (c, tx, a) =>
                {
                    using (var cmd = c.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = "INSERT INTO student(id, full_name, full_name_key, father_name, national_id, is_target_group, is_archived, created_utc, updated_utc) VALUES ($i,$n,$k,NULL,NULL,0,0,'2026-12-04T08:00:00.000Z','2026-12-04T08:00:00.000Z');";
                        var pi = cmd.Parameters.Add("$i", Microsoft.Data.Sqlite.SqliteType.Text);
                        var pn = cmd.Parameters.Add("$n", Microsoft.Data.Sqlite.SqliteType.Text);
                        var pk = cmd.Parameters.Add("$k", Microsoft.Data.Sqlite.SqliteType.Text);
                        for (long r = done; r < Math.Min(rows, done + batch); r++)
                        {
                            pi.Value = Guid.NewGuid().ToString("D"); pn.Value = "دانش‌آموز نمونه " + r + " " + filler; pk.Value = "synthetic-" + r;
                            cmd.ExecuteNonQuery();
                        }
                    }
                    return 0;
                });
        }

        [Theory]
        [InlineData(1)]
        [InlineData(50)]
        [InlineData(500)]
        public void Measure_rotation_sign_in_and_recovery(int megabytes)
        {
            var lines = new List<string>();
            void Out(string k, object v) => lines.Add(megabytes + "MB\t" + k + "\t" + Convert.ToString(v, CultureInfo.InvariantCulture));
            using (var h = new Harness())
            {
                h.Kdf = Argon2idParameters.Default; // production envelope profile for sign-in and recovery timing
                h.Restart();
                h.Setup();
                var seedSw = Stopwatch.StartNew();
                Seed(h, megabytes * 1024L * 1024L);
                Out("seed_ms", seedSw.ElapsedMilliseconds);
                var db = h.Paths.Installed.Database;
                Out("database_bytes", new FileInfo(db).Length + (File.Exists(db + "-wal") ? new FileInfo(db + "-wal").Length : 0));
                var installDir = h.Paths.InstallationDir;
                long before = DirBytes(installDir);

                var sw = Stopwatch.StartNew();
                Assert.True(h.Sm.Reauthenticate(h.Sm.Token, Harness.OwnerPassword, SecurityIntent.Rotation, out var t).Ok);
                Out("reauthenticate_ms", sw.ElapsedMilliseconds);
                var clock = new StepClock();
                var b = h.Sm.BeginRotation(h.Sm.Token, t, clock);
                var prepared = clock.Now;
                Assert.True(b.Ok, b.Result.ToString());
                long peakStorage = DirBytes(installDir);
                long prev = 0;
                foreach (var (stage, ms) in clock.Marks) { Out("stage_start_ms_" + stage, ms); prev = ms; }
                Out("prepare_total_ms", prepared);
                sw.Restart();
                Assert.True(h.Sm.ConfirmOperationRecoveryKey(b.RecoveryKeyCode.Split('-').Last()).Ok);
                Out("commit_ms", sw.ElapsedMilliseconds);
                Out("temporary_storage_bytes", peakStorage - before);

                sw.Restart();
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Out("sign_in_maintenance_ms", sw.ElapsedMilliseconds);
                sw.Restart();
                Assert.True(h.Sm.DeclineFreshBackup(h.Sm.Token));
                Out("retire_previous_generation_ms", sw.ElapsedMilliseconds);
                sw.Restart();
                var v = h.Sm.VerifyAudit(h.Sm.Token);
                Assert.True(v.Intact);
                Out("audit_verify_ms", sw.ElapsedMilliseconds);
                h.Sm.Lock(LockReason.Logout);

                sw.Restart();
                Assert.True(h.Sm.Login(Harness.Owner, Harness.OwnerPassword).Ok);
                Out("sign_in_ms", sw.ElapsedMilliseconds);
                h.Sm.Lock(LockReason.Logout);
                sw.Restart();
                var rec = h.Sm.RecoverOwner(Harness.Owner, b.RecoveryKeyCode, "performance recovery password 1405 ok");
                Assert.True(rec.Ok, rec.Result.ToString());
                Out("recovery_ms", sw.ElapsedMilliseconds);
                using (var p = Process.GetCurrentProcess())
                {
                    p.Refresh();
                    Out("peak_working_set_bytes", p.PeakWorkingSet64);
                    Out("peak_pagefile_bytes", p.PeakPagedMemorySize64);
                }
                Out("process", (Environment.Is64BitProcess ? "x64 " : "x86 ") + System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
            }
            var dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "..", "artifacts", "perf");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "perf-" + (System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription.StartsWith(".NET Framework", StringComparison.Ordinal) ? "net48" : "net10") + "-" + (Environment.Is64BitProcess ? "x64" : "x86") + ".tsv");
            File.AppendAllLines(file, lines, new UTF8Encoding(false));
            foreach (var l in lines) Console.WriteLine("PERF\t" + l);
        }
    }
}
