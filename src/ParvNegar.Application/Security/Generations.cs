using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using ParvNegar.Licensing;
using ParvNegar.Security;

namespace ParvNegar.Application.Security
{
    /// <summary>
    /// Files of one key generation (PHASE-03A-DESIGN §4.1, §18.1). Generation 1 of an installation created before
    /// its first rotation uses the legacy layout directly under installation\; every later generation lives in
    /// installation\generations\&lt;id&gt;\. The device secret and the marker are shared by all generations.
    /// </summary>
    public sealed class GenerationLayout
    {
        public GenerationLayout(string dir, string id, long number) { Dir = dir; Id = id; Number = number; }
        public string Dir { get; }
        public string Id { get; }
        public long Number { get; }
        public bool IsLegacy => Id == Generations.LegacyId;
        public string AccountsDir => Path.Combine(Dir, "accounts");
        public string RecoveryDir => Path.Combine(Dir, "recovery");
        public string DataDir => Path.Combine(Dir, "data");
        public string Database => Path.Combine(DataDir, "parvnegar.db");
        public string AccountEnvelope(Guid envelopeId) => Path.Combine(AccountsDir, envelopeId.ToString("D") + ".pnke");
        public string RecoveryEnvelope(Guid envelopeId) => Path.Combine(RecoveryDir, envelopeId.ToString("D") + ".pnke");
    }

    public static class Generations
    {
        public const string LegacyId = "legacy";
        public const string StagingSuffix = ".staging";
        private static readonly Regex IdPattern = new Regex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant);

        /// <summary>32 lowercase hex characters. Never "legacy", never a dot, separator or suffix.</summary>
        public static bool IsValidGenerationId(string id) => id != null && IdPattern.IsMatch(id);

        public static string NewId() => Guid.NewGuid().ToString("N");

        public static string GenerationsDir(InstallationPaths paths) => Path.Combine(paths.InstallationDir, "generations");

        public static GenerationLayout Legacy(InstallationPaths paths) => new GenerationLayout(paths.InstallationDir, LegacyId, 1);

        public static GenerationLayout Final(InstallationPaths paths, string id, long number)
        {
            if (!IsValidGenerationId(id)) throw new ArgumentException("Invalid generation id.", nameof(id));
            return new GenerationLayout(Path.Combine(GenerationsDir(paths), id), id, number);
        }

        public static GenerationLayout Staging(InstallationPaths paths, string id, long number)
        {
            if (!IsValidGenerationId(id)) throw new ArgumentException("Invalid generation id.", nameof(id));
            return new GenerationLayout(Path.Combine(GenerationsDir(paths), id + StagingSuffix), id, number);
        }

        /// <summary>The layout a marker selects, or null when the marker's generation cannot be used.</summary>
        public static GenerationLayout ForMarker(InstallationPaths paths, InstallationMarker m)
            => m.IsLegacy ? Legacy(paths) : Final(paths, m.GenerationId, m.GenerationNumber);
    }

    /// <summary>
    /// Path checks for selection and destructive cleanup (PHASE-03A-DESIGN §18.5): every component from the
    /// installation folder down must be a real directory (no reparse point: junction, symbolic link, mount point)
    /// and the canonical path must stay inside the installation folder.
    /// </summary>
    public static class SafePaths
    {
        public static bool IsInside(string root, string path)
        {
            var r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var p = Path.GetFullPath(path);
            return p.StartsWith(r, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>True when <paramref name="dir"/> exists and it and every directory between it and <paramref name="root"/> are real directories.</summary>
        public static bool IsRealDirectoryUnder(string root, string dir)
        {
            root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            dir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
            if (!string.Equals(root, dir, StringComparison.OrdinalIgnoreCase) && !IsInside(root, dir)) return false;
            for (var d = dir; ; d = Path.GetDirectoryName(d))
            {
                if (d == null) return false;
                if (!IsRealDirectory(d)) return false;
                if (string.Equals(d, root, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }

        public static bool IsRealDirectory(string dir)
        {
            try
            {
                var a = File.GetAttributes(dir);
                return (a & FileAttributes.Directory) != 0 && (a & FileAttributes.ReparsePoint) == 0;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException) { return false; }
        }

        public static bool IsRegularFile(string file)
        {
            try
            {
                var a = File.GetAttributes(file);
                return (a & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException) { return false; }
        }
    }

    /// <summary>
    /// Crash-consistent replace of one small file (PHASE-03A-DESIGN §18.2): write-through temp file in the same
    /// folder, FlushFileBuffers, then MoveFileExW(MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH). Identical on
    /// net48 and net10 (kernel32 only, available on Windows 7). Atomic visibility and process-crash consistency are
    /// tested; physical power-loss durability is not claimed.
    /// </summary>
    public static class DurableFile
    {
        private const uint MOVEFILE_REPLACE_EXISTING = 0x1;
        private const uint MOVEFILE_WRITE_THROUGH = 0x8;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileExW(string existing, string replacement, uint flags);

        /// <summary>Test hook: runs after the temp file is durable and before the replace (internal; tests only).</summary>
        [ThreadStatic] internal static Action<string> BeforeReplaceHook;

        /// <summary>
        /// Replaces <paramref name="path"/> with <paramref name="data"/>. Throws <see cref="IOException"/> when the
        /// replace reports failure; the caller must then re-read the target, because the outcome of a failed
        /// replace is not assumed (§18.2). The temp file is removed when the replace did not happen.
        /// </summary>
        public static void Replace(string path, byte[] data)
        {
            var dir = Path.GetDirectoryName(path);
            Directory.CreateDirectory(dir);
            var tmp = Path.Combine(dir, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(data, 0, data.Length);
                fs.Flush(true);
            }
            BeforeReplaceHook?.Invoke(path);
            if (!MoveFileExW(tmp, path, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
            {
                var err = Marshal.GetLastWin32Error();
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw new IOException("Replace failed (" + new Win32Exception(err).NativeErrorCode + ").");
            }
        }

        /// <summary>Removes stale temp files of <paramref name="path"/> left by a killed process.</summary>
        public static void CleanupTemps(string path)
        {
            var dir = Path.GetDirectoryName(path);
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir, "." + Path.GetFileName(path) + ".*.tmp"))
                try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Guard-key HMAC record of the highest committed generation (PHASE-03A-DESIGN §18.1). Contains no secret and
    /// unlocks nothing. Detects a stale marker while it is intact; it is not tamper-proof (a local administrator or
    /// any DPAPI-capable writer can forge or delete it). Missing or unverifiable ⇒ treated as absent.
    /// </summary>
    public sealed class GenerationWitness
    {
        public const string Format = "PARVNEGAR-GENERATION-WITNESS-V1";
        public Guid InstallId { get; set; }
        public string GenerationId { get; set; }
        public long GenerationNumber { get; set; }
        public string OpId { get; set; } = "";

        public static string PathFor(InstallationPaths paths) => Path.Combine(paths.InstallationDir, "generation-witness.json");

        private byte[] Body() => StrictJson.Canonical(JsonValue.Obj(
            ("format", JsonValue.Str(Format)),
            ("generation_id", JsonValue.Str(GenerationId)),
            ("generation_number", JsonValue.Int(GenerationNumber)),
            ("install_id", JsonValue.Str(InstallId.ToString("D"))),
            ("op_id", JsonValue.Str(OpId ?? ""))));

        public void Write(InstallationPaths paths, GuardKey guard)
        {
            var mac = Bytes.ToHex(guard.Mac("generation-witness", Body()));
            DurableFile.Replace(PathFor(paths), StrictJson.Canonical(JsonValue.Obj(
                ("format", JsonValue.Str(Format)),
                ("generation_id", JsonValue.Str(GenerationId)),
                ("generation_number", JsonValue.Int(GenerationNumber)),
                ("install_id", JsonValue.Str(InstallId.ToString("D"))),
                ("mac", JsonValue.Str(mac)),
                ("op_id", JsonValue.Str(OpId ?? "")))));
        }

        public static GenerationWitness Read(InstallationPaths paths, GuardKey guard, Guid installId)
        {
            var path = PathFor(paths);
            if (!File.Exists(path)) return null;
            try
            {
                var v = StrictJson.Parse(File.ReadAllBytes(path));
                v.RequireExactKeys("format", "generation_id", "generation_number", "install_id", "mac", "op_id");
                if (v.Get("format").AsString("format") != Format) return null;
                var w = new GenerationWitness
                {
                    InstallId = Guid.ParseExact(v.Get("install_id").AsString("install_id"), "D"),
                    GenerationId = v.Get("generation_id").AsString("generation_id"),
                    GenerationNumber = v.Get("generation_number").AsInteger("generation_number"),
                    OpId = v.Get("op_id").AsString("op_id"),
                };
                var mac = Bytes.FromHex(v.Get("mac").AsString("mac"));
                bool idOk = w.GenerationNumber == 1 ? w.GenerationId == Generations.LegacyId : Generations.IsValidGenerationId(w.GenerationId);
                if (w.InstallId != installId || w.GenerationNumber < 1 || !idOk || !Bytes.FixedTimeEquals(mac, guard.Mac("generation-witness", w.Body()))) return null;
                return w;
            }
            catch (Exception ex) when (ex is IOException || ex is LicenseFormatException || ex is FormatException || ex is OverflowException) { return null; }
        }
    }

    public enum GenerationProblem { None, MarkerInvalid, GenerationMissing, Stale, Conflict }

    /// <summary>Result of pre-unlock generation selection.</summary>
    public sealed class GenerationResolution
    {
        public InstallationMarker Marker;
        public GenerationLayout Layout;
        public GenerationWitness Witness;
        public GenerationProblem Problem;
        /// <summary>The marker was republished from a newer witness (roll forward).</summary>
        public bool RolledForward;
        public bool Ok => Problem == GenerationProblem.None;
    }

    /// <summary>Pre-unlock selection algorithm of PHASE-03A-DESIGN §18.1. Never deletes anything.</summary>
    public static class GenerationResolver
    {
        public static GenerationResolution Resolve(InstallationPaths paths, GuardKey guard)
        {
            var r = new GenerationResolution();
            try { r.Marker = InstallationMarker.Read(paths.MarkerFile); }
            catch (Exception ex) when (ex is IOException || ex is LicenseFormatException || ex is FormatException || ex is OverflowException || ex is UnauthorizedAccessException)
            { r.Problem = GenerationProblem.MarkerInvalid; return r; }
            r.Witness = GenerationWitness.Read(paths, guard, r.Marker.InstallId);
            var w = r.Witness;
            if (w != null)
            {
                if (w.GenerationNumber > r.Marker.GenerationNumber)
                {
                    // Stale marker: roll forward to the committed generation if it is intact; never fall back.
                    if (w.GenerationNumber < 2 || !Generations.IsValidGenerationId(w.GenerationId)) { r.Problem = GenerationProblem.Stale; return r; }
                    var fwd = Generations.Final(paths, w.GenerationId, w.GenerationNumber);
                    if (!SafePaths.IsRealDirectoryUnder(paths.InstallationDir, fwd.Dir) || !File.Exists(fwd.Database)) { r.Problem = GenerationProblem.Stale; return r; }
                    var m = new InstallationMarker { InstallId = r.Marker.InstallId, CreatedUtc = r.Marker.CreatedUtc, GenerationId = w.GenerationId, GenerationNumber = w.GenerationNumber };
                    try { DurableFile.Replace(paths.MarkerFile, m.Serialize()); }
                    catch (IOException) { r.Problem = GenerationProblem.Stale; return r; }
                    r.Marker = m;
                    r.RolledForward = true;
                }
                else if (w.GenerationNumber == r.Marker.GenerationNumber && w.GenerationId != r.Marker.GenerationId) { r.Problem = GenerationProblem.Conflict; return r; }
            }
            var layout = Generations.ForMarker(paths, r.Marker);
            if (!SafePaths.IsRealDirectoryUnder(paths.InstallationDir, layout.Dir) || !SafePaths.IsRealDirectoryUnder(paths.InstallationDir, layout.DataDir) || !File.Exists(layout.Database))
            { r.Problem = GenerationProblem.GenerationMissing; return r; }
            r.Layout = layout;
            return r;
        }
    }
}
