# Phase 3A build and qualification evidence

## 1. History (kept as recorded)

- **2026-12-04, first final attempt on `35a211e`:**
  - The clean locked build passed (4/4).
  - The chained test, cross-edition and downgrade run was **stopped by Claude Code under system memory pressure**. The test log was empty, the cross-edition run had no terminal exit line, and the downgrade check never started.
  - That attempt is **INCOMPLETE**. It is not evidence of a product failure, and it is not used as qualification.
- **Earlier runs on intermediate commits** (`43e3577` … `35a211e`) are development evidence only. They are reported in the sections that cite them, with their source.

## 2. Final local qualification

- **Source:** `3cc4783fe8ba9862d9e83471869028ed0b4e1435`, tree `aa29a82ea0e6a9abb9428399802e0543c26b4f73`.
- **Machine:** Windows 11 Home 10.0.26300 x64, .NET SDK 10.0.401.
- **Execution:** each gate ran alone, in the foreground, one after the other. Each has its own log and terminal exit code in `artifacts/logs/final/` (local, ignored).
- **Resources before the run:** 16 GB RAM, 3.4 GB free; commit 24.7 of 32 GB used; page file 16 GB (1.6 GB used); 28 GB free disk. No other build or test process of this session was running.

| # | Gate | Command | Result | Exit |
|---|---|---|---|---|
| 1 | Clean locked build ×4 | all `bin`/`obj` deleted under `src`, `tests`, `tools`; `build.ps1 -LockedRestore` | `BUILD_OK`; net10 x64 13 s, net10 x86 13 s, net48 x64 11 s, net48 x86 11 s | 0 |
| 2 | Full test suite | `test.ps1` parameters, one combination per call (same six projects, `--no-restore --no-build`, trx, `PARVNEGAR_EXPECTED_ARCH`) | 24/24 runs pass, **1,682 executions**, 0 failed, 0 skipped (TEST-EVIDENCE §3) | 0 ×4 |
| 3 | Downgrade to real Phase 2 binaries | `tools/Run-DowngradeCheck.ps1` (Phase 2 `0c63d8f`) | 3 cases × 4 combinations pass, `DOWNGRADE_FAILED_RUNS=0` | 0 |
| 4 | Cross-edition | `tools/Run-CrossEdition.ps1` | 237/237 rows PASS (185 earlier + 52 generation rows), `FAILED_CHECKS=0` | 0 |
| 5 | UI evidence | `tools/Run-UiSmoke.ps1` (net10 x64) and `-Tfm net48 -Rid win-x86` | `result PASS` on both (31 steps, Light and Dark); peak private bytes 407 MB and 237 MB | 0 / 0 |
| 6 | Compatibility kit | `tools/Build-CompatKit.ps1` | `ParvNegar-Phase1-CompatKit.zip` 40,740,002 bytes, sha256 `3ef6877b3a2292174ab87e7529e1fe1270c30ac5c0fec3c773414a5614236fbf` | 0 |
| 6b | Kit smoke on this Windows 11 | `ParvNegar.DevTool compat` (net10 x64, net48 x86) | 6/6 PASS each | 0 / 0 |
| 7 | Commercial release gate on the development build (negative) | `tools/check-release-profile.ps1 -OutputDir …\net48\win-x86` | Refused for the 4 expected reasons: profile not Production, anchors not the production set, no approved production anchor, development/test anchor embedded | 1 (expected) |
| 8 | Native imports | `python tools/check-native-imports.py` (4 output folders) | `WINDOWS7_BLOCKERS=0`; `sqlite3mc.dll` imports KERNEL32 only | 0 |
| 9 | Dependency audit | `dotnet list ParvNegar.sln package --vulnerable --include-transitive` | 15 projects, no vulnerable packages | 0 |
| 10 | CI policy self-test | `tools/ci/Test-CiMapping.ps1` | `CI_MAPPING_OK cases=85` | 0 |
| 11 | Gate self-tests | `tools/ci/Test-HygieneGates.ps1` | `HYGIENE_GATE_TESTS_OK cases=28` | 0 |
| 12 | Hygiene and issuer isolation | `tools/check-repo-hygiene.ps1`, `tools/check-issuer-isolation.ps1` | OK (also before every commit) | 0 |

## 3. Fingerprints

| Item | SHA-256 (first 16 hex) |
|---|---|
| `Directory.Packages.props` | `3af16c8620e74684` |
| `global.json` | `6a8e9044030d136b` |
| 16 `packages.lock.json` (concatenated, sorted by path) | `b08d0d0d0e96e86c` |
| ParvNegar.exe net10 x64 / net10 x86 / net48 x64 / net48 x86 | `195300e7bc689f9b` / `ca9aea37ad60cbd9` / `6836a6e7d256ff07` / `5c238c3769fa9a62` |
| ParvNegar.Application.dll x64 / x86 (netstandard2.0, shared by both runtimes) | `4c162267f52523c9` / `99daff7314057112` |
| ParvNegar.Storage.dll x64 / x86 | `2ffb36004c3ed3fc` / `099a89fe9ca83b89` |

After gate 12, only documentation and screenshots changed. Under CI-2 they are not build-affecting (TEST-EVIDENCE §3.4).
