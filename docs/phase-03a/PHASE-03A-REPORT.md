# Phase 3A report: cryptographic lifecycle, LMK rotation and ownership transfer

- **Status:** **merged and closed for development** on 2026-12-10 (PR #4, merge commit `502586b`). Commercial release stays blocked by the platform and release gates in §10.
- **Baseline:** `9cc5a1c`.
- **Approved and merged head:** `f35d7d7754de2384cb07e17e464d43462927a47a`. The December 10 recovery-gap amendment is included (D-3A-11, §8).
- **Decisive hosted qualification:** [48538275298](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/48538275298) on the merge ref `a5485f2` (`f35d7d7` into `9cc5a1c`): locked build of all four targets, 1,778 unfiltered test executions, zero failed, zero skipped (§11).
- **Merge:** see §11 for the merge commit, its parents, tree equality and the post-merge run.
- **History:** December 4 qualified source `3cc4783fe8ba9862d9e83471869028ed0b4e1435`; December 4 hosted run [47414779035](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/47414779035) on the earlier PR head `687d7fa`. It was superseded by the recovery-gap amendment.

## 1. Executive summary

- **Key generations:** every rotation creates a fresh 256-bit LMK and rekeys a copy of the database in a new generation directory. The new recovery key is confirmed before the commit, and the commit is one atomic marker replace. A guard-key witness rolls a stale marker forward. Delegates are re-enrolled through the existing reset flow. The previous generation is deleted only after the verified commit, a fresh sign-in, and a persisted backup decision.
- **Ownership transfer** uses the same coordinator.
- **Audit history:** sealed with keyless SHA-256 segments under an authenticated catalog.
- **License floor:** durable and authoritative in the encrypted database, with Owner-only restricted repair.
- **December 4 local results:**
  - 1,682 test executions (0 failed, 0 skipped);
  - 30 child-process crash scenarios on each of 4 combinations;
  - cross-edition 237/237;
  - real Phase 2 binaries refuse every Phase 3A state;
  - UI evidence PASS on Modern x64 and Legacy x86.
- **December 10 final results:** 1,778 hosted test executions (446, 446, 443 and 443 per target), zero failed, zero skipped; cross-edition 297/297; Phase 2 downgrade 16/16; four locked builds; UI smoke on Modern x64 and Legacy x86 in Light and Dark (§8a).
- **Remaining:** the platform and release gates (§10) and the Phase 3B entry decisions (§12).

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
| 4.2 S3′ after a Windows reinstall | **Defect fixed:** recovery threw an exception instead of failing closed (`87a47d8`, regression test). **Recovery workflow closed** by the dual-key forward completion (D-3A-11, ADR-P3A-05): §8 and §8a |
| 4.2 Reinstall on stable and maintenance generations | Recovery and re-binding work (2 new tests) |
| 4.2 Backup offer and retirement by the authorized Owner only | Only after a fresh G′ sign-in by G′'s Owner. A failure is not counted as acceptance. Retirement is non-destructive on unknown entries (tests) |
| 4.3 License floor and pending exception | Revision-1 rule only for the state-0 migration. Compare-and-set without `<=`. Tested: foreign pending discarded; a wrong-device pending reissue at sign-in and at recovery; Owner-only repair; no protected access (service and UI) |
| 4.4 Audit, Owner, ticket and lock invariants | Confirmed (tests listed in TEST-EVIDENCE §3.2). Lock ordering is simulated in process; real OS events are NOT RUN |
| 4.5 Evidence precision | Corrected: 30 scenarios × 4 combinations; the native kill is timed; the cross-edition pair coverage is stated per operation; the license repair UI is now end to end |

## 8. Recovery gap: S3′ without a verifiable witness (closed)

**Situation:**
1. A rotation or transfer is interrupted after the staging directory was renamed to its final name (P6) and before the marker replace (P7).
2. Then the witness becomes unverifiable: Windows is reinstalled (the DPAPI machine key changes and the guard key is re-created), or the witness file is removed.

Without the witness, local evidence cannot tell "never committed" from "committed, then the marker was reverted".

**Behaviour before the closure:** sign-in and recovery returned `GenerationInvalid`; nothing was deleted; no supported way forward existed.

**Owner decision (2026-12-10, D-3A-11):** a narrow amendment to D-3A-02. Only explicit forward completion is allowed in this exact state. The application never selects a generation by itself, and RK_G alone never rolls back. Details: `adr/ADR-P3A-05-ambiguous-generation-completion.md`.

**Trust analysis (ADR-P3A-05, "Trust analysis"):** every fact inside G′ is protected only by LMK_G′, which RK′ opens. Anyone who can write the folder can build a G′ that looks valid under a key they chose. No independent lineage evidence exists after a reinstall. The single-key (RK′) path was therefore rejected and the conservative dual-key fallback implemented.

**Behaviour now:**
- Sign-in and recovery return `GenerationAmbiguous` (instead of `GenerationInvalid`) only in the exact state: the marker selects G, no witness verifies, and exactly one final-name candidate G′ exists. Every other unresolved case still returns `GenerationInvalid`.
- Nothing is written or deleted by a failed sign-in or recovery attempt in this state (test: protected-file hashes unchanged).
- A dedicated coordinator offers "complete the interrupted security operation":
  1. **Validate (no writes):** throttled; both recovery keys (RK_G and RK′) must open their envelopes; RK_G proves only who started the operation. Mutual lineage is proved between the source row in G and the target row in G′ (ids, numbers, kind, initiator, sealed audit head sequence and MAC). Both databases pass integrity, foreign-key, schema, single-Owner and audit checks. The business-data digest must be equal. The license id must match, the floor must not decrease, and the entitlement must be installed or pending. The successor username must be G′'s Owner.
  2. **Confirm:** a non-sensitive summary (operation kind, generation numbers, successor) and an explicit acknowledgement; the successor sets a new password.
  3. **Commit:** admission re-checks the same candidate, marker and target; the marker is replaced with the P7 protocol; the witness is written (P7a).
  4. **Standard recovery** for the successor (device re-binding, new password, replacement recovery key; RK′ stays valid until the replacement is confirmed).
  5. **Maintenance** after a fresh successor session: P8 roll forward, backup offer, retirement of G. G is not deleted before the backup decision.
- Each step is restartable. A crash after the marker commit leaves a committed G′ that standard recovery with RK′ completes (`CommittedRecoveryPending`). A commit that could not finish P8 returns `CommittedPendingMaintenance`, which is distinct from `Success`.
- The old LMK is never stored, exported or kept under the new one. The source key is used only in memory to authenticate and is wiped.

**Residual risks (ADR-P3A-05, "Consequences and limits"):** a holder of both an old RK and write access inside the retirement window; a local administrator; a full-folder rollback. Availability trade-off: if either recovery key is lost in this state, the installation stays closed and both generations are kept.

## 8a. Recovery-gap closure: evidence

| Gate | Result |
|---|---|
| Unit and crash tests (Application, net10 x64) | 203 / 203 passed, including 24 new test cases in `AmbiguousGenerationTests` and 2 updated `GenerationCrashTests` |
| All four combinations, hosted (decisive) | Run 48538275298 on the merge ref `a5485f2` of the merged head `f35d7d7`: 1,778 unfiltered executions passed, zero failed, zero skipped. 446 per Modern target and 443 per Legacy target, x86 included (TEST-EVIDENCE §3.7) |
| All four combinations, local (`test.ps1 -NoBuild`) | 1,778 passed on `42731f9` inputs (TEST-EVIDENCE §3.5). After the storage-test correction the local figure was **reconciled**, not rerun in full: a memory-interrupted rerun was replaced by four fresh Storage suites plus the earlier results of 20 unchanged project runs (TEST-EVIDENCE §3.6). The two local runs that stopped under memory pressure are INCOMPLETE and are not counted as passes |
| Cross-edition (`Run-CrossEdition.ps1`) | 297 / 297 PASS: the earlier 237 rows unchanged, plus 60 rows for a real kill right after P6 by one build, detection by a second build, dual-key completion by a third and verification by all four. Run once for a rotation and once for a transfer per producer (CROSS-EDITION-EVIDENCE §5) |
| Real Phase 2 downgrade | 16 / 16 PASS, four cases on each of four combinations. Includes the stale V1 marker with the witness missing. Protected files stayed byte-identical (TEST-EVIDENCE §3.5). |
| UI smoke, Persian RTL, Light and Dark | Modern x64 and Legacy x86: PASS (steps 01–31 and 33–41, real DevTool kill after P6, witness removed). Legacy passed with a short synthetic output path after an I/O failure on the first attempt. See UI-UX-REPORT §8. |
| No format change | Marker, witness, envelope and database formats unchanged; no version bump needed |

The other local gates passed, including compatibility kit and smoke, dependency audit, native imports, privacy and issuer isolation, CI self-tests, and the expected rejection of the development build by the production release-profile check. See BUILD-EVIDENCE §4 for terminal exit codes, hashes and log names.

The first hosted run on the amendment ([48527015666](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/48527015666), head `edebe48`) failed one Modern x86 storage test. Its FILE-mode positive control depended on a temp-directory watcher. The revised test uses SQLite's own spill-byte counter for both modes and retains the positive control. See TEST-EVIDENCE §3.6. That failure is kept as history; the complete run 48538275298 on the corrected head superseded it.

## 9. CI and budget

**CI-2 unchanged.** All four build targets stay in the full gate. Planning target 200 and warning 300 Linux-minute equivalents per month (CI-TARGET) are unchanged.

One full gate per final head was planned. The amendment needed two full hosted runs on December 10, because the first failed (§8a). The quick and result-only runs, including cancelled superseded runs, ran on Linux.

| December 10 runs (`feat/phase-03a` and the post-merge push) | Windows minutes | Linux minutes |
|---|---:|---:|
| 48527015666, full gate on `edebe48` (failed) | 42 | 2 |
| 48538275298, full gate on `f35d7d7` (passed) | 25 | 2 |
| Four quick, cancelled or result-only runs (48497911760, 48526988933, 48536392383, 48538261068) and the post-merge run 48563250649 | 0 | 10 |
| **Total** | **67** | **14** |

Minutes are job durations rounded up per job, as GitHub rounds them. Under the existing planning convention (Windows counted at 2×), this is **148 Linux-minute equivalents**. That is a planning figure, not verified billing usage.

**Cost:** the repository is public. GitHub's billing documentation states that standard GitHub-hosted runners are free in public repositories and do not reduce the included usage (checked 2026-12-10: "GitHub Actions billing" and "Actions runner pricing" on docs.github.com). The actual charge for these runs is therefore expected to be $0. For reference only, the same minutes at the published private-repository rates ($0.010 per Windows 2-core minute, $0.006 per Linux 2-core minute) would be about $0.75. The earlier "$0.13–$0.19 per full run" figure from Phase 2 is not reused, because it does not match these rates. The run timing API reported zero billable milliseconds. That figure is not used to infer included-allowance usage. Billing settings were not changed.

## 10. Residual risks and platform gates (NOT RUN unless stated)

Evidence so far comes from Windows 11 only. Process-kill crash tests do not prove durability on a real power loss. These release gates stay **NOT RUN**:

- Windows 7 SP1, 8.1 and 10, and a genuine 32-bit Windows (WOW64 on Windows 11 does not qualify it).
- A 2 GB / dual-core PC.
- Physical DPI and a screen reader.
- Real use with several Windows accounts, and real Windows lock and suspend during a rotation.
- Long synthetic data paths. The first Legacy x86 UI smoke failed on a long output path and passed on a shorter one (UI-UX-REPORT §8). Long-path robustness belongs to platform qualification.
- A VM hard reset or physical power loss during a rotation, including directory-rename durability.
- Kills inside native calls other than the timed rekey kill.

Accepted limitations (THREAT-MODEL T-05, T-29, T-32, T-35, T-36, T-38; ADR-P3A-05; D-3A-03):
- A full-folder rollback; a hostile writer reverting both the marker and the witness before retirement; a local administrator; a holder of an old recovery key with write access inside the retirement window.
- A license floor lost before migration.
- No separate old audit MAC key is kept for re-signing historical records.
- **D-3A-11 availability limit:** if either required recovery key (RK_G or RK′) is lost in the ambiguous S3′ state, the installation stays closed and both generations are kept. There is no support backdoor and no manual database editing procedure.

Cosmetic backlog: in the Dark theme the Security page scroll bar keeps the light system style (UI-UX-REPORT).

## 11. Repository and PR status

- **PR #4** ([link](https://github.com/OAR-NOVA-Games/ParvNegar/pull/4)): merged 2026-12-10 14:03:25 UTC with a normal merge commit, after an owner-authorized exact-state preflight. `Test-MergeReadiness.ps1 -Pr 4` reported `MERGE_READY` for head `f35d7d7` and base `9cc5a1c`, citing run 48538275298.
- **Merge commit:** `502586b29e5538c60dc6e4fd1513fda23d2fa1fa`. First parent `9cc5a1ce10c21fbab876718ed4f49c9fb0f53330` (reviewed `main`); second parent `f35d7d7754de2384cb07e17e464d43462927a47a` (approved head).
- **Tree equality:** the merge commit's tree `85cc3cb936a097f7b7b32ecc19783dbeab7d9442` equals the approved head's tree and the tree of the qualified merge ref `a5485f2c4ef72ab052f24d10fd59b91cbd30e1d6`.
- **Post-merge CI:** push run [48563250649](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/48563250649) on `502586b`: `quick` passed, `full-gate` skipped, `ci-result` passed with `QUALIFICATION_STATE=FULL_VALIDATION_SATISFIED_BY_EVIDENCE`, reusing the verified evidence of run 48538275298.
- **History:** P3A-MERGE-HOLD kept the earlier December 4 head `687d7fa` from merging. The hold was released for `f35d7d7` only.
- No Phase 3B work, no production keys or licenses, no releases, no visibility or billing change.

## 12. Outstanding owner decisions

1. Phase 3B entry decisions O-07 and O-08 (pending; no student-management work started).
2. The platform and release gates of §10 before any commercial release or real student data.

## 13. Phase 3B readiness

Phase 3A is merged. Phase 3B can start after the decisions in §12 and a separate implementation prompt. Real student data stays prohibited until the release gates in §10 pass (PHASE-03B-PLAN).
