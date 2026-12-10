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

## 4. December 10 recovery-gap qualification

The locally qualified product and test changes are in `42731f974664fff011daa4290cc97aa240f7dc3b`. Qualification ran from the working tree before that commit. The input manifest was checked again after the gates with zero mismatches.

- The clean locked build completed with `BUILD_OK` for all four targets and zero warnings. Times were 15 s (Modern x64), 18 s (Modern x86), 19 s (Legacy x64), and 15 s (Legacy x86). Local log: `artifacts/logs/build-locked.log`.
- Cross-edition completed with 297 passing rows and `FAILED_CHECKS=0`. The later additions to the Phase 2 downgrade gate touch only its qualification project and runner comments. See CROSS-EDITION-EVIDENCE §5 for recovery-chain coverage.
- The first four-combination test attempt stopped under memory pressure and produced an empty log. It yielded no pass or fail result.

The local SHA-256 manifest `artifacts/logs/phase-03a-closure-inputs.sha256` records tracked and new non-documentation inputs for the closure qualification. Its SHA-256 is `1d4dda901ac329b27b085050df44cb099a5ba7670e54d1c0cd60362f73243d84`.

| Smoke/test build | ParvNegar.exe SHA-256 |
|---|---|
| Modern x64 | `b7e58ec358e462b2ec7b12904383e479874d714cb8c837bbdbfcb6e7ef1c76eb` |
| Modern x86 | `6e58da1c1d5e9bba323ccb0c83b51280a45f25a807ccbdd93aee1d7d6867de0a` |
| Legacy x64 | `7c5c19c51038c895824b0d06ca14e4e8e09d14a4da92bdf37717227a5289f06b` |
| Legacy x86 | `7aa00a5cc14462d6420112bf7c328d5879aff50025eb9b1e46bc31329e292166` |

| Local closure gate | Result | Exit |
|---|---|---:|
| Complete test matrix | All 24 project runs passed, 1,778 tests passed with zero failures and zero skips | 0 |
| Phase 2 downgrade | 16/16, including missing-witness refusal | 0 |
| UI smoke | Modern x64 and Legacy x86 passed both flows in Light and Dark | 0 per target |
| Compatibility kit | 40,801,915 bytes, SHA-256 `56f4ec07463e46ff94a08916a77782bbb91dc633f339983242f1aede0c7a4058` | 0 |
| Compatibility kit smoke | 6/6 each on Modern x64 and Legacy x86 on Windows 11 | 0 per target |
| Development release-profile rejection | All four expected development-profile and trust-anchor reasons | 1 (expected) |
| Native import scan | `WINDOWS7_BLOCKERS=0` | 0 |
| Dependency audit | No vulnerable dependencies reported across 15 projects | 0 |
| CI mapping and hygiene gate self-tests | 85 and 28 cases passed, respectively | 0 per script |
| Repository hygiene and issuer isolation | `HYGIENE_OK`, `ISOLATION_OK` | 0 per script |

Local logs are under `artifacts/logs/phase-03a-closure-*.log`. The unfiltered test run took about 19 minutes on Windows 11 Home x64 (10.0.26300) with .NET SDK 10.0.401. The kit and native import scan provide development evidence for these runs. Actual runtime qualification of older Windows versions and a genuine x86 OS remains a separate release gate.

The storage-test correction in TEST-EVIDENCE §3.6 rebuilt all four targets with locked restore and zero warnings. The earlier product qualification is tied to the product inputs, which are identical according to the input manifest. The rebuild embeds the newer Git revision. The rebuilt app and storage-test binary hashes are listed in `artifacts/logs/phase-03a-storage-spill-binaries.sha256`, manifest SHA-256 `0b5fbb05794866fbd72bd76e7d98cf5846a79299fc923b5ed4bda64a8c144a7f`.

The "Complete test matrix" row above applies to the `42731f9` inputs. After the storage-test correction, the local four-target figure was reconciled from four fresh Storage suites and 20 unchanged project runs; the memory-interrupted rerun is INCOMPLETE (TEST-EVIDENCE §3.6).

## 5. Final hosted qualification and merge (2026-12-10)

| Item | Value |
|---|---|
| Approved head | `f35d7d7754de2384cb07e17e464d43462927a47a` |
| Reviewed base | `9cc5a1ce10c21fbab876718ed4f49c9fb0f53330` |
| Qualified merge ref | `a5485f2c4ef72ab052f24d10fd59b91cbd30e1d6`, tree `85cc3cb936a097f7b7b32ecc19783dbeab7d9442` |
| Hosted full gate | [48538275298](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/48538275298): locked four-target build `BUILD_OK`; 1,778 unfiltered executions (446/446/443/443), zero failed, zero skipped (TEST-EVIDENCE §3.7) |
| Merge readiness | `Test-MergeReadiness.ps1 -Pr 4`: `MERGE_READY` for this head and base, exit 0 |
| Merge commit | `502586b29e5538c60dc6e4fd1513fda23d2fa1fa`, normal merge, 2026-12-10 14:03:25 UTC; parents `9cc5a1c` (first) and `f35d7d7` (second) |
| Tree equality | Merge commit tree = approved head tree = qualified merge ref tree (`85cc3cb9…`) |
| Post-merge run | [48563250649](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/48563250649): `quick` passed, `full-gate` skipped, `ci-result` passed, `FULL_VALIDATION_SATISFIED_BY_EVIDENCE` from run 48538275298 |

This hosted run is the decisive qualification of the merged source. The local results in §4 are supporting evidence. Windows 11 is the only operating system with runtime evidence; the release gates in PHASE-03A-REPORT §10 stay NOT RUN.
