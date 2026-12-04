# Phase 3A report: cryptographic lifecycle, LMK rotation and ownership transfer

- **Status:** implemented and locally qualified. **Waiting for owner merge review** (PR #4). Not merged.
- **Baseline:** `9cc5a1c`.
- **Qualified source:** `3cc4783fe8ba9862d9e83471869028ed0b4e1435`.
- **Final hosted run:** recorded in the PR and in §11.

## 1. Executive summary

- **Key generations:** every rotation creates a fresh 256-bit LMK and rekeys a copy of the database in a new generation directory. The new recovery key is confirmed before the commit, and the commit is one atomic marker replace. A guard-key witness rolls a stale marker forward. Delegates are re-enrolled through the existing reset flow. The previous generation is deleted only after the verified commit, a fresh sign-in, and a persisted backup decision.
- **Ownership transfer** uses the same coordinator.
- **Audit history:** sealed with keyless SHA-256 segments under an authenticated catalog.
- **License floor:** durable and authoritative in the encrypted database, with Owner-only restricted repair.
- **Local results on the final source:**
  - 1,682 test executions (0 failed, 0 skipped);
  - 30 child-process crash scenarios on each of 4 combinations;
  - cross-edition 237/237;
  - real Phase 2 binaries refuse every Phase 3A state;
  - UI evidence PASS on Modern x64 and Legacy x86.
- **Remaining:** one recovery blocker (§8) and the platform release gates (§10).

## 2. PR #3 and baseline

PR #3 was merged at the approved head `ea2d931` as `9cc5a1c` (parents `0c63d8f`, `ea2d931`; tree identical). Its post-merge CI passed without a Windows run (47309482591).

## 3. Design, decisions and ADRs

- **Design:** PHASE-03A-DESIGN with the §18 amendment.
- **Decisions:** D-3A-01 to D-3A-10, approved 2026-12-04 (DECISION-REGISTER).
- **ADRs:** ADR-P3A-01 to ADR-P3A-04.
- **Deviations** (ARCHITECTURE §3):
  1. No directory flush after P6. The empty method was removed in `90b56f1`.
  2. An anchor with revision 1 is no ordering evidence, during schema-2 migration only.

  Also recorded there:
  - setup records the license floor;
  - a commit whose P8 database update fails is reported as committed and finished at the next sign-in.

## 4. Backup-test correction

Done in `eeb6ee3` (TEST-EVIDENCE §1). 200/200 stress runs; the deterministic stage hook is internal only.

## 5. Generation architecture, state transitions and restart rules

See LMK-ROTATION-ARCHITECTURE, ROTATION-STATE-MACHINE and DURABLE-RECOVERY-MATRIX.
- Before the marker commit, a restart rolls back, using the authenticated source row.
- After it, the process rolls forward, using the authenticated target row.
- Commit admission under the gate is the linearization point.
- Cleanup deletes only exact, authenticated paths, never through reparse points, and only expected files.

## 6. Evidence in brief

| Topic | Evidence |
|---|---|
| Recovery-key safety | RK_G stays valid until the commit, and RK′ only after it (crash matrix). The shown key is never valid without confirmation |
| Rekey and storage | Provider spike on 4/4 combinations; logical digest equality; old key refused; journals and staging scanned for plaintext; timed native kill with a hot journal, no plaintext |
| Transfer | OWNERSHIP-TRANSFER |
| Re-enrolment and revocation | `RotationTests`, cross-edition `GEN_REENROL` |
| Audit | AUDIT-GENERATIONS |
| License floor and migration | LICENSE-REVISION-FLOOR, MIGRATION-REPORT |
| Builds and tests | BUILD-EVIDENCE §2, TEST-EVIDENCE §3 |
| Crash safety | CRASH-SAFETY-EVIDENCE |
| Cross-edition and downgrade | CROSS-EDITION-EVIDENCE |
| Performance | PERFORMANCE-REPORT: single workstation; 500 MB prepares in 30 s (Legacy x86) or 50 s (Modern x64); commit 135–250 ms |
| UI | UI-UX-REPORT, `screenshots/`: Light and Dark, including an end-to-end license repair |

## 7. Review of the final-qualification prompt §4

| Item | Disposition |
|---|---|
| 4.1 Directory flush | Not implemented; documented and the dead code removed. Process-crash safety rests on the ordering in ARCHITECTURE §3; power loss is a release gate |
| 4.2 Staging never authoritative; old credentials refused after the commit | Confirmed by tests (crash matrix, `Old_generation_files_copied…`) |
| 4.2 Stale marker and witness | Roll-forward only from a verified witness. Tamper and dotted ids fail closed; unknown directories are kept. The P7→P7a window is covered by the `after-marker` crash case. The hostile "revert marker and witness" case stays a documented residual threat (THREAT-MODEL T-29) |
| 4.2 S3′ after a Windows reinstall | **Defect fixed:** recovery threw an exception instead of failing closed (`87a47d8`, regression test). **The recovery workflow is unresolved:** §8 |
| 4.2 Reinstall on stable and maintenance generations | Recovery and re-binding work (2 new tests) |
| 4.2 Backup offer and retirement by the authorized Owner only | Only after a fresh G′ sign-in by G′'s Owner. A failure is not counted as acceptance. Retirement is non-destructive on unknown entries (tests) |
| 4.3 License floor and pending exception | Revision-1 rule only for the state-0 migration. Compare-and-set without `<=`. Tested: foreign pending discarded; a wrong-device pending reissue at sign-in and at recovery; Owner-only repair; no protected access (service and UI) |
| 4.4 Audit, Owner, ticket and lock invariants | Confirmed (tests listed in TEST-EVIDENCE §3.2). Lock ordering is simulated in process; real OS events are NOT RUN |
| 4.5 Evidence precision | Corrected: 30 scenarios × 4 combinations; the native kill is timed; the cross-edition pair coverage is stated per operation; the license repair UI is now end to end |

## 8. Recovery blocker: S3′ combined with a Windows reinstall

**Situation:**
1. A rotation is interrupted after the staging directory was renamed to its final name (P6) and before the marker replace (P7).
2. Later, Windows is reinstalled, or the DPAPI machine key otherwise changes.

The guard key is then re-created, so the witness cannot be verified. Without it, the application cannot tell "never committed" from "committed, then the marker was reverted".

**Current behaviour (tested):**
- Sign-in and recovery return `GenerationInvalid`.
- Nothing is deleted. The marker still selects G, and both generations are kept.

**Usable credentials in this state:**
- RK_G opens G's recovery envelope.
- RK′ was confirmed in the staging database, but it opens only the unselected G′.
- The Owner's G′ password envelope is bound to the old device secret, so it is unusable after a reinstall.

**Proposed Owner-controlled procedure (not implemented; needs an owner decision):**
- The Owner presents RK′ to an explicit "complete the interrupted rotation" action, which:
  1. opens G′ with RK′;
  2. checks that the target row in G′ is `confirmed` and names G as the source;
  3. republishes the marker to G′ (roll forward to the generation that this Owner confirmed);
  4. re-binds the device.
- Presenting RK_G alone would **not** roll back automatically, because that is the attacker's direction.
- Nothing is selected or deleted without the Owner's key for the target.

**Why I stopped short:** this adds a recovery path and a policy, an exception to D-3A-02 in the ambiguous case. **Escalated for decision before merge.**

**Probability and impact:**
- It needs a crash inside a window of a few milliseconds, followed by a Windows reinstall before the next sign-in.
- Data is not lost: both generations are kept on disk.

## 9. CI and budget

**CI-2 unchanged.** One ready-for-review full gate on the final head. Measured durations and the estimated private-repository cost are in the PR description (approximately $0.13–$0.19 per full run, as measured in Phase 2; one run planned for this phase).

## 10. Residual risks and platform gates (NOT RUN unless stated)

- Windows 7 SP1, 8.1 and 10, and a genuine 32-bit Windows.
- A 2 GB / dual-core PC.
- Physical DPI and screen reader.
- Real multi-account use, and real Windows lock and suspend during a rotation.
- Physical power loss (a VM hard reset is a release gate).
- Kills inside native calls other than the timed rekey kill.
- Full-folder rollback; a hostile writer reverting both the marker and the witness before retirement.
- A license floor lost before migration.

## 11. Repository and PR status

- **Branch:** `feat/phase-03a`, pushed. PR #4 was marked ready for the one hosted full gate. The final head, base and run are recorded in the PR.
- **No merge,** no Phase 3B, no production keys or licenses, no releases, no visibility or billing change.

## 12. Outstanding owner decisions

1. The S3′ plus reinstall recovery procedure (§8).
2. Merge of PR #4.
3. Phase 3B entry decisions O-07 and O-08 (still pending; no student-management work started).

## 13. Phase 3B readiness

Phase 3B can start after the merge and the decisions in §12. Real student data stays prohibited until the release gates in §10 pass (PHASE-03B-PLAN).
