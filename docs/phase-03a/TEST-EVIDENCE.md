# Phase 3A test evidence

## 1. Deterministic backup concurrency test (prompt §6)

- **Date:** 2026-12-04
- **Branch:** `feat/phase-03a`
- **Baseline:** `9cc5a1c`
- **Machine:** Windows 11 Home 10.0.26300, the developer's workstation. Synthetic data only.

### 1.1 Original failure mechanism

`Sources_cannot_be_opened_for_writing_while_the_backup_is_written` (Phase 2) worked like this:
- it started `BackupArchive.Create` with `Task.Run`, using the maximum Argon2id cost to keep it busy;
- at the same time, it looped on `new FileStream(source, Open, Write, ReadWrite)` until it got an `IOException`.

Nothing ordered the two threads. When the writer's open ran first, it held a write handle at the moment Create opened its sources with `FileShare.Read`. Create then failed with a sharing violation, which is correct fail-closed production behaviour, and `create.Wait()` threw.

Observed once on net10 x86 during Phase 2 closure (`docs/phase-02/TEST-EVIDENCE.md` §8). It passed 3 of 3 reruns, and the test was not changed then.

### 1.2 Fix

**Production code** (`src/ParvNegar.Storage/BackupArchive.cs`):
- New internal overload `Create(..., Action<BackupCreateStage> stageReached)`. The public `Create` delegates to it with `null`.
- `internal enum BackupCreateStage { SourcesOpened, PartialWritten }`. The callback runs synchronously on the Create thread:
  - `SourcesOpened`: after every source is open, before hashing;
  - `PartialWritten`: after the partial archive is flushed and closed, before the rename, while the sources are still open.
- An exception from the callback aborts Create through the existing `finally` block, which closes the sources and deletes the partial file.
- Reachable only through `InternalsVisibleTo("ParvNegar.Storage.Tests")`. No configuration, environment variable or command-line option sets it. The wire format and public behaviour are unchanged.

**Tests** (`tests/ParvNegar.Storage.Tests/BackupArchiveTests.cs`):
- `Sources_cannot_be_opened_for_writing_while_the_backup_is_written` (rewritten):
  - opens a writer (`FileAccess.Write`, `FileShare.ReadWrite`) on every source inside the callback, at both stages;
  - asserts an `IOException` with `HResult & 0xFFFF == 32` (`ERROR_SHARING_VIOLATION`);
  - asserts both stages ran in order, and 2 × 4 refusals;
  - after Create, every source opens for exclusive write (handles released);
  - the archive restores, and each restored file and each manifest hash equals the SHA-256 taken before the backup.
  - The KDF is the fast test profile; the maximum-cost KDF is no longer used.
- `Abort_at_each_stage_leaves_no_archive_or_partial_and_releases_sources` (new theory, 4 cases): an `IOException` (failure) or an `OperationCanceledException` (cancellation) at each stage gives:
  - the same exception is propagated;
  - the work folder is empty (no archive, no `.partial`);
  - every source opens for exclusive write;
  - a retry succeeds and restores.
  - Create has no `CancellationToken`; a caller-side cancellation surfaces as an exception, which is what this test simulates.
- `Source_held_open_for_writing_is_refused_and_leaves_nothing`: unchanged.

### 1.3 Stress repetitions

- **Command:** for each combination, one build-and-run, then 50 runs with `--no-build`, each a separate process (Git Bash script):
  `dotnet test tests/ParvNegar.Storage.Tests/ParvNegar.Storage.Tests.csproj -c Release -f <tfm> -r <rid> --no-restore --no-build --filter "<the 3 tests: 6 cases>"`, with `PARVNEGAR_EXPECTED_ARCH` set.
- **Pass criterion:** the summary line reports `Failed: 0, Passed: 6`.

| Combination | Runs | Passed | Failed |
|---|---|---|---|
| net10.0-windows win-x64 | 50 | 50 | 0 |
| net10.0-windows win-x86 | 50 | 50 | 0 |
| net48 win-x64 | 50 | 50 | 0 |
| net48 win-x86 | 50 | 50 | 0 |

That is 200 runs and 1,200 test-case executions, with 0 failures.

### 1.4 Full suites

See §2.

## 2. Local qualification of the backup-test commit

Source: the working tree of the backup-test commit on `feat/phase-03a`, based on `9cc5a1c`.

| Gate | Command | Result |
|---|---|---|
| Build | `powershell -NoProfile -File build.ps1` | `BUILD_OK`, 4/4 combinations, exit 0 |
| Tests | `powershell -NoProfile -File test.ps1 -NoBuild` | 24/24 runs exit 0, `FAILED_RUNS=0` |
| Cross-edition | `powershell -NoProfile -File tools/Run-CrossEdition.ps1` | 16 producer→consumer pairs exit 0, 185 matrix rows, `FAILED_CHECKS=0`. Run as a precaution: `BackupArchive` code changed, but the PNBK wire format did not |
| Hygiene | `tools/check-repo-hygiene.ps1` | `HYGIENE_OK files_checked=317` |
| Issuer isolation | `tools/check-issuer-isolation.ps1` | `ISOLATION_OK` |

**Test executions: 1,310** (Phase 2 closure: 1,294). Each combination gains the 4 new cases of the abort theory.

| Project | net10 x64 | net10 x86 | net48 x64 | net48 x86 |
|---|---|---|---|---|
| Domain | 27 | 27 | 27 | 27 |
| Security | 78 | 78 | 78 | 78 |
| Storage | 57 | 57 | 57 | 57 |
| Licensing | 51 | 51 | 48 | 48 |
| Application | 90 | 90 | 90 | 90 |
| App | 26 | 26 | 26 | 26 |
| **Total** | **329** | **329** | **326** | **326** |

Failed: 0. Skipped: 0. No reruns. The real process architecture is asserted in every run (`PARVNEGAR_EXPECTED_ARCH`).

> §2 above is the evidence of the backup-test commit (`eeb6ee3`) only. The final qualification is §3.

## 3. Final local qualification (source `3cc4783`)

### 3.1 Per project and combination (`artifacts/logs/final/2-tests.txt`)

| Project | net10 x64 | net10 x86 | net48 x64 | net48 x86 |
|---|---|---|---|---|
| Domain | 27 | 27 | 27 | 27 |
| Security | 78 | 78 | 78 | 78 |
| Storage | 61 | 61 | 61 | 61 |
| Licensing | 51 | 51 | 48 | 48 |
| Application | 179 | 179 | 179 | 179 |
| App | 26 | 26 | 26 | 26 |
| **Total** | **422** | **422** | **419** | **419** |

- **Totals:** 1,682 executions; 0 failed; 0 skipped; every run exited 0.
- **Licensing difference:** net48 runs 3 fewer Licensing cases than net10. That difference predates Phase 3A.
- **Sharding:** the run was split by combination to stay within memory and the tool time limit. The six projects, their order, and the trx, no-restore, no-build and architecture-assertion parameters are exactly those of `test.ps1`. The union equals the unfiltered inventory of `test.ps1`.

### 3.2 Phase 3A test inventory (new cases per combination)

| Class (file) | Cases | Covers |
|---|---|---|
| `ProviderRekeyTests` (Storage) | 4 | Provider spike: copy-then-rekey, profile, encrypted rollback journal, wrong key |
| `BackupArchiveTests` (Storage, from §1) | +4 | Deterministic stage synchronization; abort at each stage |
| `RotationTests` (Application, `GenerationTests.cs`) | 33 | Commit and old-key rejection; old envelope; 3 rotations with sealed history; delegates refused in maintenance, re-enrolled, permissions kept; disabled accounts get no envelope; ticket single use, intent, 2-minute expiry, owner only; unconfirmed recovery key blocks; corrupt audit blocks; cancel; wrong group; lock before and after admission (null-reference regression); witness roll-forward of a stale marker; no witness after retirement fails closed; marker, witness and dotted-id tamper; unknown directories kept; retirement blocked and retried; verified fresh backup (allow-list, generation binding, wrong passphrase, failure not counted); 10 audit tamper kinds; Phase 2 exact V1 reader refuses V2; **Windows reinstall on a rotated generation and during maintenance** |
| `TransferTests` | 4 | Existing delegate; new account; invalid recipients and wrong recipient password; cancel |
| `LicenseFloorTests` | 15 | Migration matrix (4), higher anchor without a better license, untrusted anchor, advance, lower and conflict, Owner-only repair from a lost anchor with an older license, pre-unlock staging, staged conflict discarded, wrong device with a pending reissue (sign-in), **foreign pending license never replaces the working one**, **recovery with a pending reissue**, floor across rotation and transfer, interrupted import |
| `AuditGenerationTests` | 7 | 20 generations with 4 descriptors retained, pruning into segments, empty generations, wrong key, separators, Phase 2 rows, 50,000 events |
| `GenerationCrashTests` | 30 | CRASH-SAFETY-EVIDENCE (child-process kills, timed native kill, **S3′ plus reinstall**) |
| `AmbiguousGenerationTests` (added 2026-12-10, D-3A-11) | 24 | Rotation and transfer completion after a reinstall or a removed witness; committed with a reverted marker; stable states unchanged; wrong, swapped and throttled keys; staging leftovers, several candidates, junctions; forged, transplanted and tampered candidates (student insert, forged audit, initiator change, state, floor, corrupt page); license missing, foreign or pending; lock, expiry, cancel, password policy and admission refusal; 8 real child-process kill points; retirement kill; a signed-in session cannot use the coordinator |

**Phase 3A additions per combination:** 4 + 89 + 4 = 97 new cases (89 = 33 + 4 + 15 + 7 + 30).

### 3.3 Qualification outside `test.ps1`

These need an old build or long runtimes, so they have their own scripts:
- `tests/ParvNegar.Qualification.Tests`: `Phase2DowngradeTests`, 3 cases × 4 combinations, all pass (`Run-DowngradeCheck.ps1`).
- `RotationPerformanceTests`: PERFORMANCE-REPORT.

### 3.4 Changes after qualification

Only `docs/**` (reports and screenshots) changed after the gates. CI-2 classifies `docs/**` as documentation, not build-affecting. The hosted gate qualifies the final PR head.

### 3.5 Recovery-gap closure (2026-12-10)

- `AmbiguousGenerationTests`: 24 new cases per combination. Two `GenerationCrashTests` cases now expect `GenerationAmbiguous` and assert that nothing is written.
- The complete unfiltered `test.ps1 -NoBuild` run passed all 24 project runs, with 1,778 tests passed, zero failed, and zero skipped. Exit 0. The suite asserts the real process architecture. Local evidence: `artifacts/logs/phase-03a-closure-tests.log` and `artifacts/test-results/`.

| Combination | Total passed | Application passed | Original generation-crash cases | New ambiguous-generation cases |
|---|---:|---:|---:|---:|
| Modern x64 | 446 | 203 | 30 | 24 |
| Modern x86 | 446 | 203 | 30 | 24 |
| Legacy x64 | 443 | 203 | 30 | 24 |
| Legacy x86 | 443 | 203 | 30 | 24 |

Each combination ran the eight-case interrupted-completion crash theory and the separate interrupted-retirement case. The three-test difference between Modern and Legacy comes from the existing licensing test inventory.

- The real Phase 2 binaries at `0c63d8f812d7d2439275e6481c15d12173dae544` passed four downgrade cases per combination, 16 total. The new missing-witness case exercises password change and recovery through Phase 2 and checks that Phase 3A still reports the ambiguous state without opening a session. The marker, database, envelopes, and other protected files stayed byte-identical across the old binary's calls. The snapshot excludes the lock file, pre-unlock throttle and journal, and SQLite WAL/SHM sidecars.
- The first downgrade attempt failed at restore when NuGet vulnerability data was unreachable. The retry used a process-local direct route to nuget.org, kept vulnerability auditing enabled, used locked restore, and completed with `DOWNGRADE_FAILED_RUNS=0` and exit 0. Local log: `artifacts/logs/phase-03a-closure-downgrade-retry.log`.

### 3.6 Hosted Modern x86 storage control

[Run 48527015666](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/48527015666) on `edebe4821a54550957d69a2ff4e80c1ff8c17c78` passed the locked build and reported 1,777 passed, one failed, and zero skipped. The Modern x86 storage suite's `temp_store=FILE` control did not observe a spill through its asynchronous `FileSystemWatcher`. The control had to pass before the test could establish the comparison. The Windows job and aggregate check exited 1.

The revised test measures bytes written by the sort through SQLite's per-connection `SQLITE_DBSTATUS_TEMPBUF_SPILL` counter. It runs the same query and checks the full row count with the production default `MEMORY` setting and with `FILE` as a positive control. It requires zero spill bytes in `MEMORY` mode and more than zero in `FILE` mode. The test no longer depends on filesystem notification timing or the runner's temp directory.

The locked rebuild passed all four combinations. Locally, Windows signalled low memory during the subsequent full rerun, after both Modern storage suites had passed. The interrupted process was stopped, its original exit recorded separately, and the two unfiltered Legacy storage suites ran sequentially after Windows cleared the low-memory signal. All four revised storage suites passed 61/61 each (244 total), with their architecture assertions intact. The four-target inventory reconciles to 1,778 passed, zero failed, and zero skipped using the earlier results for the 20 unaffected project runs. The input manifest showed that the storage test file was the only non-documentation change. The local summary is `artifacts/logs/phase-03a-storage-spill-reconciled.txt`. This local figure is **reconciled evidence**, not a complete local run on the final head. The interrupted rerun is INCOMPLETE and is not counted as a pass. The full unfiltered hosted run in §3.7 is the decisive qualification of the final head.

### 3.7 Decisive hosted qualification of the merged head

[Run 48538275298](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/48538275298) ran on PR head `f35d7d7754de2384cb07e17e464d43462927a47a`. It checked out the merge ref `a5485f2c4ef72ab052f24d10fd59b91cbd30e1d6` ("Merge f35d7d7 into 9cc5a1c"), whose tree `85cc3cb936a097f7b7b32ecc19783dbeab7d9442` is the tree of the merge commit `502586b`. `quick`, `full-gate` and `ci-result` passed. The full gate printed `BUILD_OK` for the locked four-target build and ran every test project unfiltered.

| Target | Domain | Security | Storage | Licensing | Application | App | Total |
|---|---:|---:|---:|---:|---:|---:|---:|
| net10.0-windows win-x64 | 27 | 78 | 61 | 51 | 203 | 26 | 446 |
| net10.0-windows win-x86 | 27 | 78 | 61 | 51 | 203 | 26 | 446 |
| net48 win-x64 | 27 | 78 | 61 | 48 | 203 | 26 | 443 |
| net48 win-x86 | 27 | 78 | 61 | 48 | 203 | 26 | 443 |

Total: **1,778 executions passed, zero failed, zero skipped**, in 24 project runs with exit 0. The suites assert the real process architecture.

The post-merge push run [48563250649](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/48563250649) on `502586b` reused this evidence (`mode=evidence`, `QUALIFICATION_STATE=FULL_VALIDATION_SATISFIED_BY_EVIDENCE`). Its full gate was skipped because the merged tree equals the qualified tree.

### 3.8 Run history of the amendment (kept as recorded)

| Run | Head | Outcome |
|---|---|---|
| 48527015666 | `edebe48` | Full gate failed: one Modern x86 storage control (§3.6) |
| 48526988933, 48538261068 | `edebe48`, `f35d7d7` | Cancelled by a newer event on the same head; no result |
| 48536392383 | `edebe48` | `ci-result` failed because the required full gate was skipped on that event; no test result |
| 48538275298 | `f35d7d7` | **Passed**: decisive full qualification (§3.7) |
| 48563250649 | `502586b` (push to `main`) | Passed by verified evidence reuse |
| Local `test.ps1` attempts | working tree | Two runs stopped under memory pressure: INCOMPLETE, no result |
