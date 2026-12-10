# Phase 3B decision register

All earlier decisions stay in force:

- `docs/phase-01/DECISION-REGISTER.md`
- `docs/phase-02/DECISION-REGISTER.md`
- `docs/phase-03a/DECISION-REGISTER.md`

D-3A-11 (dual-key, forward-only completion of the ambiguous state; no backdoor) is preserved unchanged. An Open or Proposed item is never treated as approved.

## Owner approvals (Phase 3B implementation prompt, 2026-12-10)

| ID | Decision | Status |
|---|---|---|
| P3B-SCOPE | Phase 3B: school and student management (prompt §2–§4), synthetic data only | **Approved 2026-12-10** |
| O-07 | Student identity and required fields, national-ID handling, target group, «اولویت ایثارگری» catalog, subjects per year and grade (PHASE-03B-DESIGN §2, §3, §5) | **Approved 2026-12-10** |
| O-08 | Academic-year states and closure, the Owner's scoped correction, promotion and copy rules, soft deletion without purge (PHASE-03B-DESIGN §4, §7, §8) | **Approved 2026-12-10** |
| O-02 / EDU-03 | Owner-configurable assessment periods per year with no fixed count, a source two-period preset and an optional three-season preset, independent seasonal status, versioned replacement, closed years immutable, no truncation in print (PHASE-03B-DESIGN §6). This is the approved EDU-03 policy; the SRS item is closed by it | **Approved 2026-12-10** |
| P3B-MERGE | The agent performs the merges after the applicable qualification gates pass. This is not authority to release, change billing or visibility, weaken security or start unrelated phases | **Approved 2026-12-10** |
| P3B-HOLD | No real student data, production keys or licenses, commercial release or installer distribution. The release gates stay open | **In force** |
| CI-TARGET | Unchanged: target 200, warning 300 Linux-minute equivalents per month (CI-2) | In force |

## Design decisions taken within the approved policy (2026-12-10)

| ID | Decision | Reason |
|---|---|---|
| D-3B-01 | Business migrations run after the rollback decision in `FinishSignIn`. Opening a database only verifies the applied migrations and applies security-schema migrations (≤ 3) | An ambiguous generation must not be migrated before the dual-key completion (D-3A-11); see PHASE-03B-DESIGN §9 |
| D-3B-02 | Target group and priority are annual enrollment values. The legacy `student.is_target_group` column is kept but never copied | The target group is reconfirmed each year; never inferred |
| D-3B-03 | Persistence triggers mirror the service rules: closed years, single active year, retire-only catalogs, immutable referenced labels and journals, soft deletion only | The persistence boundary must hold even if a service check is bypassed |
| D-3B-04 | The scoped correction may change enrollment and guardian rows of the closed year only. Catalogs stay immutable during a correction | "No historical catalog mutation" |
| D-3B-05 | Two-click confirmation (no modal dialogs) for closing a year, removing an enrollment, the recycle bin and committing a promotion | Same pattern as account deletion; no dialog can block the session lock |
| D-3B-06 | Removing an enrollment and moving an identity to the recycle bin are separate operations. An identity with a current enrollment in an open year cannot be deleted | No cascading destruction |
| D-3B-07 | Solar Hijri dates are entered and shown in the UI and stored as ISO Gregorian dates | Same representation as `academic_year` |
