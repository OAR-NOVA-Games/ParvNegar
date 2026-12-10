# Phase 3B report: school and student management

- **Status:** locally qualified on `b9d9965`; draft PR pending the hosted full gate (§7).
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

To be completed at merge: draft PR, hosted full gate, `Test-MergeReadiness`, merge commit, parents, tree equality and post-merge CI. CI-2 applies, with one full gate per final head; targets 200 / warning 300 Linux-minute equivalents.

## 8. Phase 4 entry readiness

To be completed at closure.
