# Storage format changes in Phase 3B

This file extends `docs/phase-01/STORAGE-FORMAT.md`, `docs/phase-02/STORAGE-CONTRACT-CHANGES.md` (§8 points here) and `docs/phase-03a/STORAGE-FORMAT.md`.

| Item | Version | Change |
|---|---|---|
| Database schema | **4** (`0004_school_management.sql`; migrations 1–3 unchanged and checksummed) | See below |
| Backup | Layout V2 and PNBK v1 unchanged | The archive header records schema 4. Older builds refuse it (`MaxSchemaVersion`) |
| Installation marker, witness, envelopes, license | Unchanged | — |

## Schema 4

**New tables.** All are `STRICT`, with foreign keys `ON DELETE RESTRICT`.

| Table | Purpose |
|---|---|
| `teacher` | Teachers per school (retired flag) |
| `priority_option` | The Owner's «اولویت ایثارگری» catalog (order, retired flag) |
| `subject`, `subject_offering` | Stable subject identity; offering per year and grade with `applicable`, `version` and `replaces_id` |
| `assessment_period` | Periods per year: name, order, start and end date, `version` and `replaces_id` |
| `enrollment_guardian` | Father, mother or other per enrollment (PK `enrollment_id, relation`). No father name: it lives on `student` |
| `promotion_operation`, `promotion_item` | The durable idempotency journal of promotions (immutable) |
| `year_correction` | The Owner's scoped corrections: reason, start, expiry, end and end reason (immutable after closing) |

**Added columns.**

| Table | Columns |
|---|---|
| `classroom` | `teacher_id` |
| `student` | `first_name`, `family_name`, `school_id`, `national_id_ack_by`, `deleted_utc`, `deleted_by` |
| `enrollment` | `target_group` (0 no, 1 yes, 2 unspecified; default 2), `priority_option_id`, `follow_up_guardian`, `defaults_pending`, `notes`, `removed_utc`, `removed_by` |

**Data migration.**

- Existing students get `first_name = full_name` (truncated to 75 characters) and the school of their first enrollment.
- Existing enrollments start with the target group unspecified.
- The legacy `student.is_target_group` column stays unchanged.

**Indexes.**

- `ux_academic_year_single_active`: at most one active year per school.
- Current-version uniqueness of offerings.
- One open correction per year.
- Search and paging indexes.

**Triggers (persistence boundary).**

| Message | Rule |
|---|---|
| `year_closed_or_invalid_transition`, `year_not_draft` | Year lifecycle |
| `year_closed` | No writes to a closed year's enrollments, guardians, classes, offerings or periods. Enrollments and guardians are allowed only while that year has an open `year_correction` row |
| `period_out_of_year_or_overlap` | Period range checks |
| `catalog_retire_only`, `priority_referenced` | Catalog rules |
| `soft_delete_only` | No delete of students or enrollments |
| `journal_immutable` | Promotion journal and closed corrections |

**Compatibility.**

- Phase 3A builds refuse schema 4 with every protected file byte-identical (`tools/Run-UpgradeCheck.ps1`).
- Phase 2 builds refuse schema 4 as before (`tools/Run-DowngradeCheck.ps1`).
- Phase 3B opens schema 3 databases (upgrade), and completes Phase 3A ambiguous S3′ states at schema 3 before migrating them (PHASE-03B-DESIGN §9).
