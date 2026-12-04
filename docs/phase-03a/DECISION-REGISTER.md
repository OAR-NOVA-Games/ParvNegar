# Phase 3A decision register

All earlier decisions stay in force: `docs/phase-01/DECISION-REGISTER.md` and `docs/phase-02/DECISION-REGISTER.md`. An Open or Proposed item is never treated as approved.

## Approved

| ID | Decision | Status | Source |
|---|---|---|---|
| P3A-SCOPE | Phase 3A scope: deterministic backup concurrency test, LMK rotation architecture, database rekeying, crash-safe generation switching, recovery-key lifecycle, account-envelope replacement and re-enrolment, revoked accounts, audit history across generations, durable license revision floor, dedicated ownership transfer, Persian security UI, cross-edition and crash-safety qualification | **Approved 2026-12-04** | Owner Phase 3A prompt §5 |
| P3A-GATE | No irreversible rotation or ownership-transfer operation is implemented before the owner approves the detailed design (PHASE-03A-DESIGN) | **Approved 2026-12-04** | Prompt §7 |
| P3A-BASE | Phase 3A baseline: `main` at `9cc5a1ce10c21fbab876718ed4f49c9fb0f53330` (merge of PR #3, parents `0c63d8f` and `ea2d931`) | **Recorded 2026-12-04** | Prompt §2 |
| P3A-BKTEST | Backup concurrency race is fixed with deterministic synchronization only; no sleeps, retries, exclusions, weaker assertions or KDF changes | **Approved 2026-12-04**; implemented (PHASE-03A-DESIGN §13) | Prompt §6 |
| CI-TARGET | Unchanged: target 200, warning 300 Linux-minute equivalents per month | Approved 2026-12-04 (Phase 2) | Prompt §21 |

## Proposed at the design gate (owner decision required)

| ID | Question | Recommendation | Status |
|---|---|---|---|
| D-3A-01 | Coordinated commit mechanism | Generation directories plus one atomic marker replace (PHASE-03A-DESIGN §2, option C) | **Proposed** |
| D-3A-02 | Restart rule for "recovery key confirmed, marker not yet replaced" | Roll back (§4.7) | **Proposed** |
| D-3A-03 | Audit history across generations | Keyless sealed segments; no old audit keys retained (§8, H2) | **Proposed** |
| D-3A-04 | Delegates after rotation or transfer | Re-enrolment through the existing delegate reset path (§7) | **Proposed** |
| D-3A-05 | Same-revision license with different signed content | Fail closed into license repair (§9) | **Proposed** |
| D-3A-06 | Ownership-transfer policies listed in prompt §5 | Approve as listed (§10.1) | **Proposed** (prompt §5 proposes them for approval through the design gate) |
| D-3A-07 | An existing-delegate recipient also proves their current password | Yes (§10.2) | **Proposed** |
| D-3A-08 | Re-authentication freshness for rotation and transfer | 2 minutes | **Proposed** |
| D-3A-09 | Fresh-backup offer after rotation | Minimal owner-only dialog using the existing `BackupArchive`; the full UI stays Phase 6 | **Proposed** |
| D-3A-10 | Retirement of the previous generation | Delete right after success and the backup offer; no extended retention | **Proposed** |
