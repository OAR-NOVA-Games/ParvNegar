# Phase 3B design: school and student management

Status: **implemented** under the owner's Phase 3B implementation prompt (2026-12-10). That prompt approves O-07 and O-08 and sets the assessment-period policy (O-02 / EDU-03). The decisions are recorded in `DECISION-REGISTER.md`. The SRS (`docs/requirements/ParvNegar-SRS-v1.0.md`) and the earlier registers stay in force.

Scope:

- school, academic year, teacher, class, subject and assessment-period catalogs;
- student identity, annual enrollment, guardians and sensitive annual values;
- the recycle bin;
- promotion;
- the Owner's scoped correction of a closed year.

Out of scope:

- assessments and Phase 4 forms;
- photos and attachments (Phase 5 vault);
- reports and exports (Phase 6);
- deployment and real data.

## 1. Architecture

| Layer | Component | Notes |
|---|---|---|
| Storage | `0004_school_management.sql` (schema 4) | One transactional, checksummed migration. Phase 3A builds refuse schema 4 |
| Domain | `NationalId` (check digit, masked form), `PersianText.NormalizeLetters`, `AssessmentPeriodRules` (validation, presets), `PromotionPlanner` (+ `TransferOut`) | Pure rules, no I/O |
| Application | `SchoolService` (partial: catalogs/years, students/promotion), `SessionManager.School` (scoped correction) | Every operation runs through `SessionManager.Run` with a service-level permission check |
| UI | `SchoolYearsViewModel`, `CatalogsViewModel`, `StudentsViewModel`, `PromotionViewModel` and four RTL views | WPF/MVVM, Vazirmatn, Light/Dark, labelled controls with AutomationIds, two-click confirmations, Persian messages only |

The SQL uses parameters only. Every new table is `STRICT`, with foreign keys, CHECK constraints and indexes. Lists are paged; one page holds at most 100 rows (`SchoolService.MaxPageSize`).

## 2. Identity, names and national ID (O-07)

- **Identity.** A student is a random UUID that does not depend on the year. Annual facts live in `enrollment`. An enrollment is unique per student, school and year, and keeps snapshots of the student name, class, teacher and school title. The school title is copied byte for byte from configuration.
- **Required fields.** First name, family name (1–75 characters each), and a class of the chosen year. The class fixes the grade (1–6). The father's name is optional and is stored once on the identity; print layouts render it where needed. Guardians, the national ID and the sensitive values are optional. Persian Yeh/Kaf normalization applies to names, catalog labels and guardian text (`NormalizeLetters`, ZWNJ kept).
- **National ID.**
  - It is optional, with an explicit unknown state (`NULL`).
  - It is stored as a 10-character string, so leading zeros survive. Persian, Arabic-Indic and Latin digits are accepted and normalized.
  - When supplied, it must be exactly 10 digits.
  - An invalid check digit is refused unless the authorized user explicitly acknowledges it. The acknowledging account is stored in `national_id_ack_by`.
  - A changed invalid ID needs a new acknowledgement.
- **Duplicates.** A known ID is unique within the school, deleted records included. A duplicate is refused. The existing record is opened for review: a duplicate in the recycle bin is shown only to users who may restore. Records are never merged automatically, and identity is never inferred from names.
- **Masking.** The national ID is masked by default (`********` plus the last two digits). The full value is shown only with `student.identifier.view`. Exact-ID search works with or without that permission, and the result stays masked without it. An editor without the permission can change names while keeping the stored ID (`KeepNationalId`); the full ID is never sent back to the client.

## 3. Sensitive values and permissions

The target group (yes / no / unspecified, default unspecified) and «اولویت ایثارگری» are **annual** enrollment values:

- Neither is ever inferred.
- `student.sensitive.view` and `student.sensitive.edit` control them independently.
- Default lists never contain them. A search includes them only when asked for and permitted.

The priority catalog is configured by the Owner. It starts empty, with no invented categories, and has an "unspecified" choice. A referenced label cannot change, and values are retired, never deleted (trigger `priority_referenced`, delete forbidden).

| Permission | Kind | Purpose |
|---|---|---|
| `student.identifier.view` | Grantable | Full national ID |
| `student.sensitive.view` | Grantable | Target group and priority |
| `student.sensitive.edit` | Grantable | Change target group and priority |
| `student.identifier.export`, `student.sensitive.export` | Reserved | Phase 6 exports; refused until then |
| `owner.year_correction`, `owner.priority_catalog`, `owner.assessment_periods` | Owner only | Scoped correction, priority catalog, assessment periods |

Existing delegates gain none of the new permissions automatically: the tests assert that a delegate's effective permissions after the upgrade are exactly those granted. License repair, maintenance, rotation, frozen and must-change-password states stay blocked by `Demand`, as before.

## 4. Academic years, closure and the scoped correction (O-08)

- **Years.** A year runs from 1 Mehr to the end of Khordad. Its state is draft, active or closed, and moves forward only. A partial unique index allows at most one active year per school.
- **Closed years.** A closed year is read-only at both boundaries:
  - The services refuse every write with `year.closed`.
  - Triggers refuse writes to enrollments, guardians, classes, subject offerings and assessment periods of a closed year, and any change or reopening of the year itself.
- **Correction.** The Owner alone may open a correction of a closed year (`BeginYearCorrection`). It needs:
  - a fresh re-authentication ticket with intent `YearCorrection` (at most 2 minutes old, single use);
  - a reason of 3–500 characters.
- **Correction lifetime.** A correction lasts at most 30 minutes and is bound to the session generation. It ends on:
  - expiry;
  - lock, including the existing 15-minute inactivity lock;
  - logout;
  - an explicit end.
  A restart closes a leftover open row as `restart` at the next sign-in, before any business work. The year stays `closed` throughout.
- **Correction scope.** Only enrollment and guardian rows of that year can change. The triggers require the open `year_correction` row. Catalogs and historical meaning stay immutable.
- **Audit.** Every write under a correction is audited as `year.correction` with ids only. The reason stays in the encrypted `year_correction` row and never reaches the audit text.

## 5. Catalogs and versioning

- **Teachers.** Per school, retired rather than deleted. Classes reference a teacher and keep the name snapshot for history.
- **Subjects.** Configurable per year and grade with an explicit "not applicable" state. No curriculum is invented. While a year is a draft, offerings are edited in place. In an active year an edit creates a new version (`version`, `replaces_id`) and retires the old row, so historical meaning is preserved. Offerings of a non-draft year are never deleted. Copying from an earlier year is explicit.

## 6. Assessment periods (approved EDU-03 / O-02 policy)

| Rule | Implementation |
|---|---|
| Catalog per year | `assessment_period`: stable id, Persian name (1–60), display order, start/end date, retired flag, `version` / `replaces_id` |
| Owner edits | Add, rename, reorder, change dates, retire (`owner.assessment_periods`) |
| Dates | Inside the academic year; start ≤ end; no overlap with another current period. Checked by `AssessmentPeriodRules` and by the triggers (`period_out_of_year_or_overlap`) |
| Count | No fixed count and no hard-coded columns: 1, 2, 3, 5 periods are tested |
| Presets | The source two-period preset (Mehr–Azar, Dey–Esfand). The optional three-season preset (پاییز Mehr–Azar, زمستان Dey–Esfand, بهار Farvardin–Khordad). Applied only to a year without periods; the result stays editable |
| Seasonal status | Independent of the periods; no aggregation (Phase 4 data) |
| Referenced periods | Immutable through versioned replacement once the year is active (the rule that Phase 4 assessments rely on) |
| Closed years | Immutable |
| Print | The two-column source layout is a print option for Phase 6. Additional periods are never truncated |

Phase 3B adds no Phase 4 forms.

## 7. Promotion

- **Flow.** The user previews, then commits. The preview reports a conflict per row. The commit runs in **one transaction** and writes nothing when any conflict exists.
- **Decisions.** Promote (+1 grade, grades 1–5), repeat, transfer out, withdraw and complete (grade 6 only). Grade 7 is never created.
- **Years.** The destination is explicit. A closed source is allowed; a closed destination is refused.
- **Idempotency.** A durable operation id (`promotion_operation`, `promotion_item`, both immutable) makes a commit idempotent. Repeating the same id and list returns the recorded result. The same id with another list is refused. A new id for placements that already exist creates nothing.
- **What is copied.** Guardians, the follow-up guardian and a non-retired priority value are copied as **pending defaults** (`defaults_pending = 1`) until confirmed for the new year. The target group restarts as unspecified. Notes, assessments, talents and attachments are never copied. Source-year rows and snapshots are not modified.

## 8. Deletion and the recycle bin

- **Soft deletion only.** Deletion is soft, and there is no purge in v1. Triggers forbid `DELETE` of students and enrollments.
- **Two operations.** Removing an annual enrollment is separate from moving the identity to the recycle bin. An identity with a current (not removed) enrollment in a year that is not closed must have that enrollment removed first. Closed-year history is never touched, and nothing cascades.
- **Restore.** Restore needs `student.delete_restore`, as do listing the recycle bin and opening a deleted record.

## 9. Migration order and generation invariants

Phase 3A migrated the database during sign-in before the rotation and ambiguity checks ran. Migrating an ambiguous generation G to schema 4 while G′ stayed at schema 3 would have broken the lineage proof (D-3A-11). Phase 3B therefore:

1. Verifies the applied migrations without writing when it opens a database (`MigrationRunner.VerifyApplied`). It applies only security-schema migrations (≤ 3) before authentication.
2. Applies business migrations (schema 4) in `FinishSignIn`, after the rollback decision, then closes leftover corrections, then runs the license gate. A migration failure is audited and the sign-in fails with the database unchanged.
3. Leaves an ambiguous pair alone. `OpenVerified` accepts any supported schema at or above the security schema, and the lineage proof requires the same schema version on both sides. A Phase 3A S3′ state (both at schema 3) is completed by Phase 3B and migrated afterwards.

Every new table is inside `DatabaseDigest` (rotation and backup verification) and the business digest of the ambiguity check. The tests delete one row of each school table in turn and assert that the digest changes each time.

Backup layout v2 and the PNBK format are unchanged. The archive records schema 4, and older builds refuse it.

## 10. Privacy

- Audit entries for school operations carry ids, kinds and fixed words only. A test asserts that names, national IDs, notes, guardian names and mobile numbers never appear in the audit trail.
- No plaintext appears in installation files: the files are scanned for the synthetic values after lock.
- Fixtures are synthetic. National IDs come from `Fixtures.InvalidCheckDigitNationalId`; the one valid-check-digit value is `0000000000`, which is never issued.
- The UI smoke uses invented names and an unknown national ID only.

## 11. Deferred

| Item | Phase | Reason |
|---|---|---|
| Photo ingestion | 5 | The approved vault; no plaintext and no interim store |
| Seasonal status, visits, talents, assessments | 4 | Phase 4 forms; periods are ready for them |
| Exports of identifiers and sensitive values | 6 | Reserved permissions refuse them until then |
| Purge | After v1 | Not authorized (O-08) |
