# Cross-edition evidence (Phase 3A)

## 1. Matrix (`tools/Run-CrossEdition.ps1`)

Four builds: Modern net10 x64 and x86, Legacy net48 x64 and x86.
- **Phase 1 and 2 checks (unchanged):** 16 storage and backup producer→consumer pairs, licensing signals and claims, and license verify for 4 × 4 pairs. 185 rows.
- **Phase 3A (new, 52 rows):** for each producer P, with a real DPAPI LocalMachine installation and a test anchor created for the run:
  1. P: request, setup and 50 synthetic students; a delegate.
  2. P+1: rotation (generation 2).
  3. P+2: prepare a rotation, then the process ends without confirmation.
  4. P+3: Owner sign-in rolls it back (`InterruptedOperationRolledBack`).
  5. P: rotation (generation 3).
  6. P+1: the previous recovery key is refused.
  7. P+2: ownership transfer to a new account (generation 4); the outgoing Owner is refused; the heir completes maintenance.
  8. P+3: delegate re-enrolment (temporary password, mandatory change, permissions kept).
  9. **All four builds:** sign-in as the heir, generation 4, audit intact with 3 sealed segments, exactly one Owner, record digest equal to P's setup.

Result: see §4 (final run on the qualified source).

## 2. Interrupted operation on another build

Covered by steps 3 and 4 above: a different build prepares, and a third build resolves.

## 3. Downgrade to real Phase 2 binaries (`tools/Run-DowngradeCheck.ps1`)

- **Old build:** `tests/ParvNegar.FaultHost` from Phase 2 merge `0c63d8f` (git worktree under `artifacts/phase2-src`), built for each combination.
- **Test:** `tests/ParvNegar.Qualification.Tests/Phase2DowngradeTests.cs`, 3 cases × 4 combinations.

| Phase 3A state | Phase 2 result | Protected files |
|---|---|---|
| Schema 3, legacy layout (V1 marker) | Sign-in fails (migration: schema newer than the app); recovery fails | byte-identical |
| Rotated, marker V2 | `LicenseFormatException: unknown field generation_id` (marker refused) for sign-in and recovery | byte-identical |
| Rotated, old V1 marker substituted before retirement | Sign-in fails (the retained legacy database is schema 3) | byte-identical; the Phase 3A build then rolls the marker forward from the witness |

Protected files are every file except the pre-unlock throttle and journal, the lock file and SQLite `-wal`/`-shm` sidecars.

## 4. Results on the qualified source (`3cc4783`)

- **Matrix:** `Run-CrossEdition.ps1` exit 0, `FAILED_CHECKS=0`, 237/237 rows PASS (185 earlier + 52 new).
- **Downgrade:** `Run-DowngradeCheck.ps1` exit 0, 12/12.

**Actual producer→consumer coverage of the new rows** (it is not a full 16-pair matrix for every operation):

| Operation | Rows | Distinct pairs | Shape |
|---|---|---|---|
| Setup and request | 8 | 4 | Each build on its own installation |
| Rotation | 8 | 8 | P+1 rotates P's installation (4 cross-build), then P rotates it again (4 same-build) |
| Interrupt (prepare, then the process ends) | 4 | 4 | P+2 on P's installation |
| Resume (rollback) | 4 | 4 | P+3 resolves P+2's interruption |
| Old recovery key refused | 4 | 4 | P+1 |
| Ownership transfer | 4 | 4 | P+2 |
| Delegate re-enrolment | 4 | 4 | P+3 |
| Final verification | 16 | **16** | All four builds on all four installations |

**Every build performs every operation** on an installation made by another build, and every final installation is verified by all four builds. Direct rotation or transfer was not run for every one of the 16 ordered pairs. Formats are identical across builds, and the Phase 1/2 matrix proves that every build reads every other build's files.

Earlier development runs of the same script (237/237 on `78a205a`) are superseded by this result.
