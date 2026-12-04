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
