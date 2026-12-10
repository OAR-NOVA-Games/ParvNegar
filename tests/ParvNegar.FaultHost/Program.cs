using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using ParvNegar.Application.Security;
using ParvNegar.Licensing;
using ParvNegar.Security;

namespace ParvNegar.FaultHost
{
    /// <summary>
    /// Child process for crash-safety tests. Usage: ParvNegar.FaultHost &lt;fixture-file&gt;. The fixture (written by
    /// the test, synthetic values only) names the data root, the test trust anchor, the simulated DPAPI machine
    /// key, the scenario and the fault point. At the fault point the process kills itself: no finally block,
    /// no Dispose and no flush runs, which is what a power cut or a killed process looks like on disk.
    /// Exit codes: 0 scenario finished without reaching the fault point; 2 scenario failed; 3 data root busy;
    /// 9 holding the data-root guard as requested ("hold" scenario).
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            var f = File.ReadAllLines(args[0]).Where(l => l.Contains('=')).ToDictionary(l => l.Substring(0, l.IndexOf('=')), l => l.Substring(l.IndexOf('=') + 1));
            string Get(string k) => f.TryGetValue(k, out var v) ? v : null;
            var log = Get("log");
            void Log(string line) => File.AppendAllText(log, line + Environment.NewLine);

            Log("arch " + (Environment.Is64BitProcess ? "x64" : "x86"));
            var fault = Get("fault");
            FaultPoints.Hook = p =>
            {
                Log("point " + p);
                // "signal:<point>" lets the parent kill this process itself while the next (native) step runs.
                if (fault != null && fault == "signal:" + p) { File.WriteAllText(Get("signal"), p); return; }
                if (p != fault) return;
                Log("kill " + p);
                Process.GetCurrentProcess().Kill();
                Thread.Sleep(Timeout.Infinite);
            };

            var trust = new TrustStore(TrustEnvironment.Test, new[] { new TrustedKey(Get("kid"), Bytes.FromHex(Get("spki")), TrustEnvironment.Test, TrustStatus.Active) });
            var paths = new InstallationPaths(Get("root"));
            var signals = new Signals(Get("smbios"), Get("disk"), Get("guid"));
            var dpapi = new SimulatedDpapi(Bytes.FromHex(Get("dpapi")));
            var kdf = new Argon2idParameters(Argon2idParameters.MinMemoryKiB, 2, 1);
            SessionManager sm;
            try { sm = new SessionManager(paths, trust, signals, dpapi, new HostClock(long.Parse(Get("utc_ticks")), long.Parse(Get("mono_ms"))), new SessionOptions { Edition = "legacy", Architecture = Environment.Is64BitProcess ? "x64" : "x86", Kdf = kdf }); }
            catch (DataRootInUseException) { Log("busy"); return 3; }

            try
            {
                switch (Get("scenario"))
                {
                    case "hold":
                        // Real wall-clock ticks: the test checks that no two processes ever held the root at the same time.
                        Log("holding " + DateTime.UtcNow.Ticks);
                        File.WriteAllText(Get("ready"), "ready");
                        Thread.Sleep(int.Parse(Get("hold_ms")));
                        sm.Dispose();
                        Log("released " + DateTime.UtcNow.Ticks);
                        return 9;
                    case "setup":
                        Require(sm.LoadProvisioning(File.ReadAllBytes(Get("provisioning"))).Ok, "provisioning");
                        Report(Get, sm.CompleteSetup(Get("bootstrap"), Get("new_password")));
                        break;
                    case "recover":
                        Report(Get, sm.RecoverOwner(Get("owner"), Get("recovery_code"), Get("new_password")));
                        break;
                    case "rotate":
                        Require(sm.Login(Get("owner"), Get("password")).Ok, "login");
                        var r = sm.RotateRecoveryKey(sm.Token);
                        Report(Get, r);
                        Require(sm.ConfirmRecoveryKeySaved(r.RecoveryKeyCode.Split('-').Last()), "confirm");
                        break;
                    case "recover-and-confirm":
                        var rc = sm.RecoverOwner(Get("owner"), Get("recovery_code"), Get("new_password"));
                        Report(Get, rc);
                        Require(sm.ConfirmRecoveryKeySaved(rc.RecoveryKeyCode.Split('-').Last()), "confirm");
                        break;
                    case "change-password":
                        Require(sm.Login(Get("owner"), Get("password")).Ok, "login");
                        Require(sm.ChangePassword(Get("password"), Get("new_password")).Ok, "change");
                        break;
                    case "reset-delegate":
                        Require(sm.Login(Get("owner"), Get("password")).Ok, "login");
                        Require(sm.ResetDelegatePassword(sm.Token, Guid.Parse(Get("delegate_id")), Get("new_password")).Ok, "reset");
                        break;
                    case "lmk-rotate":
                    case "lmk-transfer":
                    {
                        Require(sm.Login(Get("owner"), Get("password")).Ok, "login");
                        var intent = Get("scenario") == "lmk-transfer" ? SecurityIntent.Transfer : SecurityIntent.Rotation;
                        Require(sm.Reauthenticate(sm.Token, Get("password"), intent, out var ticket).Ok, "reauthenticate");
                        RotationOutcome b = intent == SecurityIntent.Rotation
                            ? sm.BeginRotation(sm.Token, ticket)
                            : sm.BeginTransfer(sm.Token, ticket, new TransferRecipient
                            {
                                ExistingAccountId = string.IsNullOrEmpty(Get("recipient_id")) ? (Guid?)null : Guid.Parse(Get("recipient_id")),
                                NewUsername = Get("recipient_username"), CurrentPassword = Get("recipient_password"), NewPassword = Get("recipient_new_password"),
                            });
                        Require(b.Ok, "begin " + b.Result);
                        File.WriteAllText(Get("shown_code"), b.RecoveryKeyCode);
                        var c = sm.ConfirmOperationRecoveryKey(b.RecoveryKeyCode.Split('-').Last());
                        Require(c.Ok, "commit " + c.Result);
                        break;
                    }
                    case "ambiguous-complete":
                    {
                        // ADR-P3A-05: dual-key validation, explicit confirmation, then the standard successor recovery.
                        var v = sm.ValidateInterruptedGeneration(Get("source_code"), Get("successor"), Get("target_code"));
                        Require(v.Ok, "validate " + v.Result);
                        var done = sm.CompleteInterruptedGeneration(Get("new_password"));
                        Require(done.Ok, "complete " + done.Result + " " + done.RecoveryResult);
                        File.WriteAllText(Get("shown_code"), done.RecoveryKeyCode);
                        if (Get("confirm") == "1") Require(sm.ConfirmRecoveryKeySaved(done.RecoveryKeyCode.Split('-').Last()), "confirm");
                        break;
                    }
                    case "owner-login":
                        Log("login " + sm.Login(Get("owner"), Get("password")).Result);
                        break;
                    case "maintenance-decline":
                        Require(sm.Login(Get("owner"), Get("password")).Ok, "login");
                        Require(sm.DeclineFreshBackup(sm.Token), "decline");
                        break;
                    case "maintenance-backup":
                        Require(sm.Login(Get("owner"), Get("password")).Ok, "login");
                        Log("backup " + sm.CreateFreshBackup(sm.Token, Get("archive"), Get("passphrase")));
                        break;
                    case "license-import":
                        Require(sm.Login(Get("owner"), Get("password")).Ok, "login");
                        Log("import " + sm.ImportLicense(File.ReadAllBytes(Get("license"))).Status);
                        break;
                    default:
                        Log("unknown scenario");
                        return 2;
                }
                Log("completed");
                return 0;
            }
            catch (Exception ex)
            {
                Log("failed " + ex.GetType().Name + " " + ex.Message);
                return 2;
            }
            finally { sm.Dispose(); }
        }

        /// <summary>The shown code goes to a synthetic test file so the test can check which key works after the crash.</summary>
        private static void Report(Func<string, string> get, AuthOutcome r)
        {
            Require(r.Ok, "operation " + r.Result);
            if (r.RecoveryKeyCode != null) File.WriteAllText(get("shown_code"), r.RecoveryKeyCode);
        }

        private static void Require(bool ok, string what) { if (!ok) throw new InvalidOperationException(what + " failed"); }
    }

    /// <summary>Continues the test's simulated clock, so throttle state written by the test stays consistent.</summary>
    internal sealed class HostClock : IClock
    {
        private readonly Stopwatch _sw = Stopwatch.StartNew();
        private readonly long _utcTicks, _mono;
        public HostClock(long utcTicks, long mono) { _utcTicks = utcTicks; _mono = mono; }
        public DateTime UtcNow => new DateTime(_utcTicks + _sw.Elapsed.Ticks, DateTimeKind.Utc);
        public long MonotonicMilliseconds => _mono + _sw.ElapsedMilliseconds;
    }

    /// <summary>Same construction as the tests' FakeDpapi: AES-GCM under a per-"machine" key.</summary>
    internal sealed class SimulatedDpapi : IDeviceSecretProtector
    {
        private readonly byte[] _key;
        public SimulatedDpapi(byte[] key) { _key = key; }
        public byte[] Protect(byte[] secret, byte[] entropy)
        {
            var nonce = CryptoRandom.Bytes(12);
            return nonce.Concat(AesGcm256.Encrypt(_key, nonce, entropy ?? new byte[0], secret)).ToArray();
        }
        public byte[] Unprotect(byte[] blob, byte[] entropy)
            => AesGcm256.Decrypt(_key, blob.Take(12).ToArray(), entropy ?? new byte[0], blob.Skip(12).ToArray());
    }

    internal sealed class Signals : IDeviceSignalSource
    {
        private readonly string _s, _d, _g;
        public Signals(string s, string d, string g) { _s = s; _d = d; _g = g; }
        public IReadOnlyList<SignalReading> Read() => new[] { new SignalReading(DeviceSignal.Smbios, _s), new SignalReading(DeviceSignal.Disk, _d), new SignalReading(DeviceSignal.MachineGuid, _g) };
    }
}
