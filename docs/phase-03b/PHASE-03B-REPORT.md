# Phase 3B report: school and student management

- **Status:** **merged and closed for development** on 2026-12-10 (PR #6, merge commit `3a4c287`). Commercial release stays blocked by the release gates in §5.
- **Merged head:** `9d933c8cbd978f9af8a66cf520418f08bcf507bc` (product and tests qualified locally on `b9d9965`; later commit docs only).
- **Decisive hosted qualification:** [48613348581](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/48613348581) on `9d933c8`: locked build of all four targets, 1,970 unfiltered test executions, zero failed, zero skipped.
- **Baseline:** `main` at `a6a12bb` (merge of PR #5).
- **Authority:** the owner's Phase 3B implementation prompt (2026-12-10):
  - approves O-07, O-08 and the O-02 / EDU-03 assessment-period policy;
  - authorizes the agent to merge after the qualification gates pass.
- **Release hold:** in force. No real student data, production keys or licenses, release or installer distribution.

## 1. Summary

- **Identity and enrollment.** A student is a stable UUID that does not depend on the year. Annual enrollment carries snapshots of the student name, class, teacher and the exact school title.
- **Required fields.** First name, family name and a class of the year. The father's name is stored once. Guardians (father, mother, other) are annual and optional.
- **National ID.**
  - It is optional, with an explicit unknown state.
  - It is kept as 10 digits with leading zeros.
  - An invalid check digit needs an explicit acknowledgement.
  - A duplicate is refused, even against a deleted record, and is never merged.
  - It is masked by default.
- **Sensitive values.** The target group and «اولویت ایثارگری» are annual. Each is controlled by its own view and edit permission, never inferred, and absent from default lists. The priority catalog is the Owner's, starts empty, and retires values instead of deleting them.
- **Years.** States are draft, active and closed, with at most one active year. Closed years are read-only in the services and in database triggers.
- **Correction.** The Owner may open a correction of a closed year. It needs a fresh re-authentication and a reason, is audited, and lasts at most 30 minutes. It ends on lock, logout, restart or expiry.
- **Catalogs.** Subjects are set per year and grade, with "not applicable" and versioned edits.
- **Assessment periods (approved EDU-03 policy).** The Owner configures them per year with any count. Presets offer the source two periods or three seasons. There are no overlaps, edits are versioned, and closed years are immutable.
- **Promotion.** The user previews, then commits. The commit is atomic, idempotent and reports conflicts. Grade 6 completes, and grade 7 is never created. Defaults are copied as pending; notes and sensitive status are not carried over.
- **Deletion.** Soft deletion with a recycle bin and restore. Removing an enrollment is separate from deleting the identity. There is no purge.
- **UI.** Four Persian RTL pages in Light and Dark, with keyboard access, accessible names and two-click confirmations.

Design: `PHASE-03B-DESIGN.md`. Decisions: `DECISION-REGISTER.md`. Storage: `STORAGE-FORMAT.md` (schema 4).

## 2. Invariants preserved

- **Generations.** Rotation, transfer, recovery, D-3A-11 dual-key completion, the license floor, audit generations, backup layout V2 and single-owner rules are unchanged.
- **Migration order (D-3B-01).** Schema 4 is applied only after the rollback decision at sign-in. An ambiguous S3′ pair is never migrated before completion. A Phase 3A S3′ state completes under Phase 3B (§5).
- **Digests.** Every school table is inside the rotation digest, the backup digest, the business digest of the ambiguity check and the cross-edition chain digest.
- **Permissions.** Existing delegates gain no new permission. Restricted states (maintenance, license repair, rotation, frozen, password change) still block every school operation.
- **Privacy.** No new native dependency, cryptographic primitive or package (package locks unchanged). No plaintext personal data in audit, logs, fixtures or screenshots.

## 3. Deviations and decisions within policy

D-3B-01 to D-3B-07 (DECISION-REGISTER):

- migration order;
- annual sensitive values;
- persistence triggers;
- correction scope limited to enrollments and guardians;
- two-click confirmations;
- separate enrollment removal and identity deletion;
- Solar Hijri UI dates over ISO storage.

No material product or security decision was left open.

## 4. Evidence

All local gates pass on `b9d9965` (TEST-EVIDENCE):

| Gate | Result |
|---|---|
| Locked builds | 4/4 |
| Tests | 1,970 executions, 0 failed, 0 skipped |
| Cross-edition | 297/297 |
| Phase 3A upgrade and downgrade | 15/15 on net10 x64 and on net48 x86 |
| Phase 2 downgrade | 16/16 |
| UI smoke | Modern x64 and Legacy x86, Light and Dark |
| Native imports | `WINDOWS7_BLOCKERS=0` |
| Dependency audit | No vulnerable packages |
| Compatibility kit and its smoke | Pass |
| CI policy self-tests | Pass |
| Hygiene and isolation | Pass |

## 5. Residual risks and release gates (NOT RUN unless stated)

The Phase 3A release gates stay open. Real student data stays prohibited until they pass:

- Windows 7 SP1, 8.1 and 10, and a genuine 32-bit Windows;
- a 2 GB / dual-core PC;
- physical DPI and a screen reader;
- several real Windows accounts, and real lock and suspend during a rotation;
- power loss during a rotation;
- long data paths.

Phase 3B added the following observations.

- **Long path.** On a 116-character Legacy x86 output path, every school step passes. The Phase 3A rotation steps fail at the known point; the short path passes (TEST-EVIDENCE §5).
- **Exact-ID search.** A user without `student.identifier.view` can still search by a full national ID. The result stays masked. This is accepted because it helps duplicate review at enrollment. It can be restricted later if the owner prefers.
- **Correction rows.** A correction left open by a crash is closed at the next sign-in, before any business work. Until then, the trigger would allow that year's enrollment rows to be written by a direct database write. That requires the database key, which is outside the threat model's scope for this control.
- **Cosmetic.** In Dark, ComboBox drop-downs keep the light system style.

## 6. Deferred (by design)

- **Phase 4:** assessments and seasonal status.
- **Phase 5:** photos, in the vault.
- **Phase 6:** exports of identifiers and sensitive values (reserved permissions), the two-column print option and reports.
- **After v1:** purge.

## 7. Repository, CI and merge

- **PR #6** ([link](https://github.com/OAR-NOVA-Games/ParvNegar/pull/6)): marked ready after the local gates, merged 2026-12-10 with a normal merge commit under the owner's Phase 3B merge authorization (P3B-MERGE). `Test-MergeReadiness.ps1 -Pr 6` reported `MERGE_READY` for head `9d933c8` and base `a6a12bb`, citing run 48613348581. Merged with `gh pr merge 6 --merge --match-head-commit 9d933c8…`.
- **Hosted full gate:** run 48613348581: `quick`, `full-gate` and `ci-result` passed. Per combination 494, 494, 491 and 491 executions (same as local), `FAILED_RUNS=0`.
- **Merge commit:** `3a4c2873334af584e94f931cd7a62bb6af2bee0a`. First parent `a6a12bb12fc92c3990a5f1d23716f7a4a9f64b03` (`main`); second parent `9d933c8cbd978f9af8a66cf520418f08bcf507bc` (qualified head).
- **Tree equality:** the merge tree `23903a1c00661394a52635e50de26a4e1c01e14b` equals the head's tree.
- **Post-merge CI:** push run [48619973919](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/48619973919) on `3a4c287`: `quick` passed, `full-gate` skipped, `ci-result` passed with `QUALIFICATION_STATE=FULL_VALIDATION_SATISFIED_BY_EVIDENCE`.
- **CI budget (CI-2 unchanged):** one full gate for the final head. Run 48613310561 was cancelled by concurrency after 11 seconds when the ready event superseded it. Totals: 30 Windows minutes (full gate) and about 6 Linux minutes (quick, result-only and cancelled jobs, rounded up per job), or about **66 Linux-minute equivalents** under the 2× planning convention. The repository is public, so standard hosted runners are expected to cost $0; this is a planning figure, not billing data. No billing, visibility or branch-protection change.
- No production keys or licenses, no releases, no installer distribution, no real student data.

## 8. Phase 4 entry readiness

Phase 3B is merged. Phase 4 (SRS §14: native profile, educational assessment and talent forms, validation and source-fidelity tests) can build on:

- the per-year assessment-period catalog with stable IDs and versioned replacement (EDU-03 policy);
- subject offerings per year and grade with a "not applicable" state;
- annual enrollment as the anchor for per-student records, and closed-year enforcement with the scoped Owner correction.

Before Phase 4 starts, the owner needs to:

1. Approve the Phase 4 scope in a separate implementation prompt.
2. Settle the remaining part of O-02: the print layout of the assessment forms and the exact source field semantics, including the seasonal linkage. The period policy itself is approved (EDU-03). Also decide the delegate permissions for entering assessments and talents (no delegate gains them automatically).
3. Keep the release gates of §5 in force: real student data stays prohibited until they pass.

Hygiene note: GitHub reports that `actions/checkout@v4`, `setup-dotnet@v4` and `upload-artifact@v4` target the deprecated Node.js 20 runtime. They currently run on Node.js 24 and pass. Updating them is a CI change for the owner to approve.
