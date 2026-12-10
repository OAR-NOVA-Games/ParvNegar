-- ParvNegar schema 4 (Phase 3B): school, academic year, class, teacher, subject, priority and assessment-period
-- catalogs; student identity, annual enrollment, guardians, promotion journal, recycle bin and scoped correction of
-- closed years (docs/phase-03b/PHASE-03B-DESIGN.md). Migrations 1-3 unchanged. Security tables are not touched.
-- IDs: lowercase canonical GUID text. Dates: 'yyyy-MM-dd' (Gregorian). Timestamps: ISO-8601 UTC 'yyyy-MM-ddTHH:mm:ss.fffZ'.
-- Closed academic years are read-only at this persistence boundary (triggers below), independent of the services.

-- ---------------------------------------------------------------- catalogs

CREATE TABLE teacher (
    id           TEXT PRIMARY KEY NOT NULL,
    school_id    TEXT NOT NULL REFERENCES school_profile(id) ON DELETE RESTRICT,
    name         TEXT NOT NULL CHECK (length(name) BETWEEN 1 AND 150),
    retired      INTEGER NOT NULL DEFAULT 0 CHECK (retired IN (0, 1)),
    created_utc  TEXT NOT NULL,
    updated_utc  TEXT NOT NULL
) STRICT;

-- Owner-configurable values of «اولویت ایثارگری». No official categories are seeded. A referenced value is retired,
-- never deleted, and its label is never changed (the trigger below), so history keeps its meaning.
CREATE TABLE priority_option (
    id             TEXT PRIMARY KEY NOT NULL,
    school_id      TEXT NOT NULL REFERENCES school_profile(id) ON DELETE RESTRICT,
    label          TEXT NOT NULL CHECK (length(label) BETWEEN 1 AND 100),
    display_order  INTEGER NOT NULL CHECK (display_order >= 1),
    retired        INTEGER NOT NULL DEFAULT 0 CHECK (retired IN (0, 1)),
    created_utc    TEXT NOT NULL,
    updated_utc    TEXT NOT NULL
) STRICT;

-- Stable subject identity across years. What a subject means in a year and grade is the offering below.
CREATE TABLE subject (
    id            TEXT PRIMARY KEY NOT NULL,
    school_id     TEXT NOT NULL REFERENCES school_profile(id) ON DELETE RESTRICT,
    source_label  TEXT NULL,
    created_utc   TEXT NOT NULL
) STRICT;

-- Subject per academic year and grade. applicable = 0 records "not applicable" explicitly. In a draft year an offering
-- is edited in place; in an active year a change creates a new version that replaces the old one (replaces_id), which is
-- retired; in a closed year nothing changes.
CREATE TABLE subject_offering (
    id                TEXT PRIMARY KEY NOT NULL,
    academic_year_id  TEXT NOT NULL REFERENCES academic_year(id) ON DELETE RESTRICT,
    grade             INTEGER NOT NULL CHECK (grade BETWEEN 1 AND 6),
    subject_id        TEXT NOT NULL REFERENCES subject(id) ON DELETE RESTRICT,
    display_name      TEXT NOT NULL CHECK (length(display_name) BETWEEN 1 AND 100),
    display_order     INTEGER NOT NULL CHECK (display_order >= 1),
    applicable        INTEGER NOT NULL CHECK (applicable IN (0, 1)),
    retired           INTEGER NOT NULL DEFAULT 0 CHECK (retired IN (0, 1)),
    version           INTEGER NOT NULL DEFAULT 1 CHECK (version >= 1),
    replaces_id       TEXT NULL REFERENCES subject_offering(id) ON DELETE RESTRICT,
    created_utc       TEXT NOT NULL,
    UNIQUE (academic_year_id, grade, subject_id, version)
) STRICT;

CREATE UNIQUE INDEX ux_subject_offering_current ON subject_offering(academic_year_id, grade, subject_id) WHERE retired = 0;
CREATE UNIQUE INDEX ux_subject_offering_replaces ON subject_offering(replaces_id) WHERE replaces_id IS NOT NULL;

-- Owner-configurable assessment periods per academic year (EDU-03 / O-02, approved 2026-12-10). No fixed count.
-- Same versioning rule as subject offerings. Enabled periods of one year never overlap and stay inside the year.
CREATE TABLE assessment_period (
    id                TEXT PRIMARY KEY NOT NULL,
    academic_year_id  TEXT NOT NULL REFERENCES academic_year(id) ON DELETE RESTRICT,
    name              TEXT NOT NULL CHECK (length(name) BETWEEN 1 AND 60),
    display_order     INTEGER NOT NULL CHECK (display_order >= 1),
    start_date        TEXT NOT NULL CHECK (length(start_date) = 10),
    end_date          TEXT NOT NULL CHECK (length(end_date) = 10),
    retired           INTEGER NOT NULL DEFAULT 0 CHECK (retired IN (0, 1)),
    version           INTEGER NOT NULL DEFAULT 1 CHECK (version >= 1),
    replaces_id       TEXT NULL REFERENCES assessment_period(id) ON DELETE RESTRICT,
    created_utc       TEXT NOT NULL,
    CHECK (start_date <= end_date)
) STRICT;

CREATE UNIQUE INDEX ux_assessment_period_replaces ON assessment_period(replaces_id) WHERE replaces_id IS NOT NULL;
CREATE INDEX ix_assessment_period_year ON assessment_period(academic_year_id, retired, display_order);

-- ---------------------------------------------------------------- existing foundation tables (schema 1)

-- At most one active year per school.
CREATE UNIQUE INDEX ux_academic_year_single_active ON academic_year(school_id) WHERE state = 1;

ALTER TABLE classroom ADD COLUMN teacher_id TEXT NULL REFERENCES teacher(id) ON DELETE RESTRICT;

-- Identity: first and family name are required for every record written by schema 4 (service rule); rows written
-- before schema 4 keep full_name and get first_name = full_name, family_name = NULL until edited.
-- national_id NULL is the explicit "unknown" state. national_id_ack_by records who accepted an invalid check digit.
ALTER TABLE student ADD COLUMN first_name TEXT NULL CHECK (first_name IS NULL OR length(first_name) BETWEEN 1 AND 75);
ALTER TABLE student ADD COLUMN family_name TEXT NULL CHECK (family_name IS NULL OR length(family_name) BETWEEN 1 AND 75);
ALTER TABLE student ADD COLUMN school_id TEXT NULL REFERENCES school_profile(id) ON DELETE RESTRICT;
ALTER TABLE student ADD COLUMN national_id_ack_by TEXT NULL REFERENCES account(id) ON DELETE RESTRICT;
ALTER TABLE student ADD COLUMN deleted_utc TEXT NULL;
ALTER TABLE student ADD COLUMN deleted_by TEXT NULL REFERENCES account(id) ON DELETE RESTRICT;
UPDATE student SET first_name = substr(full_name, 1, 75) WHERE first_name IS NULL;
-- Earlier rows keep their single full name in first_name (family_name stays unknown until edited) and take the school
-- of their first enrollment. The legacy student.is_target_group column is kept unchanged and is never copied into a year:
-- the target group is an annual, explicitly confirmed fact (O-07), so earlier enrollments start as unspecified.
UPDATE student SET school_id = (SELECT e.school_id FROM enrollment e WHERE e.student_id = student.id ORDER BY e.created_utc, e.id LIMIT 1) WHERE school_id IS NULL;
CREATE INDEX ix_student_deleted ON student(deleted_utc, full_name_key);

-- Annual facts. target_group: 0 no, 1 yes, 2 unspecified (never inferred). priority_option_id NULL = unspecified.
-- defaults_pending = 1: guardian and priority values were copied by a promotion and are not yet confirmed for this year.
ALTER TABLE enrollment ADD COLUMN target_group INTEGER NOT NULL DEFAULT 2 CHECK (target_group IN (0, 1, 2));
ALTER TABLE enrollment ADD COLUMN priority_option_id TEXT NULL REFERENCES priority_option(id) ON DELETE RESTRICT;
ALTER TABLE enrollment ADD COLUMN follow_up_guardian INTEGER NULL CHECK (follow_up_guardian IS NULL OR follow_up_guardian IN (1, 2, 3));
ALTER TABLE enrollment ADD COLUMN defaults_pending INTEGER NOT NULL DEFAULT 0 CHECK (defaults_pending IN (0, 1));
ALTER TABLE enrollment ADD COLUMN notes TEXT NULL CHECK (notes IS NULL OR length(notes) <= 2000);
ALTER TABLE enrollment ADD COLUMN removed_utc TEXT NULL;
ALTER TABLE enrollment ADD COLUMN removed_by TEXT NULL REFERENCES account(id) ON DELETE RESTRICT;
CREATE INDEX ix_enrollment_student ON enrollment(student_id, academic_year_id);

-- Parents and guardian per enrollment (annual snapshot). The father's name is stored once, on student.father_name.
CREATE TABLE enrollment_guardian (
    enrollment_id  TEXT NOT NULL REFERENCES enrollment(id) ON DELETE RESTRICT,
    relation       INTEGER NOT NULL CHECK (relation IN (1, 2, 3)),   -- 1 father, 2 mother, 3 other
    name           TEXT NULL CHECK (name IS NULL OR length(name) BETWEEN 1 AND 150),
    education      TEXT NULL CHECK (education IS NULL OR length(education) <= 100),
    occupation     TEXT NULL CHECK (occupation IS NULL OR length(occupation) <= 100),
    mobile         TEXT NULL CHECK (mobile IS NULL OR (length(mobile) BETWEEN 4 AND 15 AND mobile NOT GLOB '*[^0-9]*')),
    PRIMARY KEY (enrollment_id, relation),
    CHECK (relation <> 1 OR name IS NULL)
) STRICT;

-- ---------------------------------------------------------------- promotion journal (idempotent by op_id)

CREATE TABLE promotion_operation (
    op_id           TEXT PRIMARY KEY NOT NULL,
    source_year_id  TEXT NOT NULL REFERENCES academic_year(id) ON DELETE RESTRICT,
    target_year_id  TEXT NOT NULL REFERENCES academic_year(id) ON DELETE RESTRICT,
    created_by      TEXT NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
    created_utc     TEXT NOT NULL,
    item_count      INTEGER NOT NULL CHECK (item_count >= 1),
    CHECK (source_year_id <> target_year_id)
) STRICT;

-- decision: 0 promote, 1 repeat, 2 complete (grade 6), 3 withdraw, 4 transfer out.
CREATE TABLE promotion_item (
    op_id                 TEXT NOT NULL REFERENCES promotion_operation(op_id) ON DELETE RESTRICT,
    student_id            TEXT NOT NULL REFERENCES student(id) ON DELETE RESTRICT,
    source_enrollment_id  TEXT NOT NULL REFERENCES enrollment(id) ON DELETE RESTRICT,
    decision              INTEGER NOT NULL CHECK (decision IN (0, 1, 2, 3, 4)),
    target_enrollment_id  TEXT NULL REFERENCES enrollment(id) ON DELETE RESTRICT,
    PRIMARY KEY (op_id, student_id),
    CHECK ((decision IN (0, 1)) = (target_enrollment_id IS NOT NULL))
) STRICT;

CREATE INDEX ix_promotion_item_source ON promotion_item(source_enrollment_id);

-- ---------------------------------------------------------------- scoped correction of a closed year (Owner only)

-- One open correction per year at most. The year stays closed. The service ends it on finish, expiry (30 minutes),
-- lock, logout and at the next sign-in after a restart; the triggers below allow enrollment writes only while open.
CREATE TABLE year_correction (
    id                TEXT PRIMARY KEY NOT NULL,
    academic_year_id  TEXT NOT NULL REFERENCES academic_year(id) ON DELETE RESTRICT,
    granted_to        TEXT NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
    reason            TEXT NOT NULL CHECK (length(reason) BETWEEN 3 AND 500),
    started_utc       TEXT NOT NULL,
    expires_utc       TEXT NOT NULL,
    ended_utc         TEXT NULL,
    end_reason        TEXT NULL CHECK (end_reason IS NULL OR end_reason IN ('finished', 'expired', 'lock', 'logout', 'restart', 'revoked')),
    CHECK ((ended_utc IS NULL) = (end_reason IS NULL))
) STRICT;

CREATE UNIQUE INDEX ux_year_correction_open ON year_correction(academic_year_id) WHERE ended_utc IS NULL;

-- ---------------------------------------------------------------- persistence-boundary rules

-- Year lifecycle: draft -> active -> closed only. A closed year never changes (no reopen, no date change).
CREATE TRIGGER tr_academic_year_lifecycle BEFORE UPDATE ON academic_year
WHEN OLD.state = 2 OR NEW.state < OLD.state OR NEW.school_id <> OLD.school_id OR NEW.start_solar_year <> OLD.start_solar_year
  OR NEW.start_date <> OLD.start_date OR NEW.end_date <> OLD.end_date
BEGIN SELECT RAISE(ABORT, 'year_closed_or_invalid_transition'); END;

CREATE TRIGGER tr_academic_year_no_delete BEFORE DELETE ON academic_year
WHEN OLD.state <> 0
BEGIN SELECT RAISE(ABORT, 'year_not_draft'); END;

-- Classes, subject offerings and assessment periods of a closed year never change (no correction exception).
CREATE TRIGGER tr_classroom_closed_insert BEFORE INSERT ON classroom
WHEN (SELECT state FROM academic_year WHERE id = NEW.academic_year_id) = 2
BEGIN SELECT RAISE(ABORT, 'year_closed'); END;
CREATE TRIGGER tr_classroom_closed_update BEFORE UPDATE ON classroom
WHEN (SELECT state FROM academic_year WHERE id = OLD.academic_year_id) = 2 OR NEW.academic_year_id <> OLD.academic_year_id
BEGIN SELECT RAISE(ABORT, 'year_closed'); END;
CREATE TRIGGER tr_classroom_closed_delete BEFORE DELETE ON classroom
WHEN (SELECT state FROM academic_year WHERE id = OLD.academic_year_id) = 2
BEGIN SELECT RAISE(ABORT, 'year_closed'); END;

CREATE TRIGGER tr_subject_offering_closed_insert BEFORE INSERT ON subject_offering
WHEN (SELECT state FROM academic_year WHERE id = NEW.academic_year_id) = 2
BEGIN SELECT RAISE(ABORT, 'year_closed'); END;
CREATE TRIGGER tr_subject_offering_closed_update BEFORE UPDATE ON subject_offering
WHEN (SELECT state FROM academic_year WHERE id = OLD.academic_year_id) = 2 OR NEW.academic_year_id <> OLD.academic_year_id
BEGIN SELECT RAISE(ABORT, 'year_closed'); END;
CREATE TRIGGER tr_subject_offering_no_delete BEFORE DELETE ON subject_offering
WHEN (SELECT state FROM academic_year WHERE id = OLD.academic_year_id) <> 0
BEGIN SELECT RAISE(ABORT, 'catalog_retire_only'); END;

CREATE TRIGGER tr_assessment_period_closed_insert BEFORE INSERT ON assessment_period
WHEN (SELECT state FROM academic_year WHERE id = NEW.academic_year_id) = 2
BEGIN SELECT RAISE(ABORT, 'year_closed'); END;
CREATE TRIGGER tr_assessment_period_closed_update BEFORE UPDATE ON assessment_period
WHEN (SELECT state FROM academic_year WHERE id = OLD.academic_year_id) = 2 OR NEW.academic_year_id <> OLD.academic_year_id
BEGIN SELECT RAISE(ABORT, 'year_closed'); END;
CREATE TRIGGER tr_assessment_period_no_delete BEFORE DELETE ON assessment_period
BEGIN SELECT RAISE(ABORT, 'catalog_retire_only'); END;

-- Enabled periods lie inside their academic year and never overlap another enabled period of the same year.
CREATE TRIGGER tr_assessment_period_range_insert BEFORE INSERT ON assessment_period
WHEN NEW.retired = 0 AND (
       NEW.start_date < (SELECT start_date FROM academic_year WHERE id = NEW.academic_year_id)
    OR NEW.end_date > (SELECT end_date FROM academic_year WHERE id = NEW.academic_year_id)
    OR EXISTS (SELECT 1 FROM assessment_period p WHERE p.academic_year_id = NEW.academic_year_id AND p.retired = 0
               AND p.id <> NEW.id AND p.start_date <= NEW.end_date AND NEW.start_date <= p.end_date))
BEGIN SELECT RAISE(ABORT, 'period_out_of_year_or_overlap'); END;
CREATE TRIGGER tr_assessment_period_range_update BEFORE UPDATE ON assessment_period
WHEN NEW.retired = 0 AND (
       NEW.start_date < (SELECT start_date FROM academic_year WHERE id = NEW.academic_year_id)
    OR NEW.end_date > (SELECT end_date FROM academic_year WHERE id = NEW.academic_year_id)
    OR EXISTS (SELECT 1 FROM assessment_period p WHERE p.academic_year_id = NEW.academic_year_id AND p.retired = 0
               AND p.id <> NEW.id AND p.start_date <= NEW.end_date AND NEW.start_date <= p.end_date))
BEGIN SELECT RAISE(ABORT, 'period_out_of_year_or_overlap'); END;

-- A referenced priority value keeps its label; it can only be retired.
CREATE TRIGGER tr_priority_option_label BEFORE UPDATE OF label ON priority_option
WHEN NEW.label <> OLD.label AND EXISTS (SELECT 1 FROM enrollment WHERE priority_option_id = OLD.id)
BEGIN SELECT RAISE(ABORT, 'priority_referenced'); END;
CREATE TRIGGER tr_priority_option_no_delete BEFORE DELETE ON priority_option
BEGIN SELECT RAISE(ABORT, 'catalog_retire_only'); END;

-- Enrollments and guardians of a closed year change only while an Owner correction of that year is open.
CREATE TRIGGER tr_enrollment_closed_insert BEFORE INSERT ON enrollment
WHEN (SELECT state FROM academic_year WHERE id = NEW.academic_year_id) = 2
 AND NOT EXISTS (SELECT 1 FROM year_correction WHERE academic_year_id = NEW.academic_year_id AND ended_utc IS NULL)
BEGIN SELECT RAISE(ABORT, 'year_closed'); END;
CREATE TRIGGER tr_enrollment_closed_update BEFORE UPDATE ON enrollment
WHEN NEW.academic_year_id <> OLD.academic_year_id OR NEW.student_id <> OLD.student_id OR NEW.school_id <> OLD.school_id
  OR ((SELECT state FROM academic_year WHERE id = OLD.academic_year_id) = 2
      AND NOT EXISTS (SELECT 1 FROM year_correction WHERE academic_year_id = OLD.academic_year_id AND ended_utc IS NULL))
BEGIN SELECT RAISE(ABORT, 'year_closed'); END;
CREATE TRIGGER tr_enrollment_no_delete BEFORE DELETE ON enrollment
BEGIN SELECT RAISE(ABORT, 'soft_delete_only'); END;

CREATE TRIGGER tr_guardian_closed_insert BEFORE INSERT ON enrollment_guardian
WHEN (SELECT y.state FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id WHERE e.id = NEW.enrollment_id) = 2
 AND NOT EXISTS (SELECT 1 FROM enrollment e JOIN year_correction k ON k.academic_year_id = e.academic_year_id
                 WHERE e.id = NEW.enrollment_id AND k.ended_utc IS NULL)
BEGIN SELECT RAISE(ABORT, 'year_closed'); END;
CREATE TRIGGER tr_guardian_closed_update BEFORE UPDATE ON enrollment_guardian
WHEN NEW.enrollment_id <> OLD.enrollment_id OR NEW.relation <> OLD.relation
  OR ((SELECT y.state FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id WHERE e.id = OLD.enrollment_id) = 2
      AND NOT EXISTS (SELECT 1 FROM enrollment e JOIN year_correction k ON k.academic_year_id = e.academic_year_id
                      WHERE e.id = OLD.enrollment_id AND k.ended_utc IS NULL))
BEGIN SELECT RAISE(ABORT, 'year_closed'); END;
CREATE TRIGGER tr_guardian_closed_delete BEFORE DELETE ON enrollment_guardian
WHEN (SELECT y.state FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id WHERE e.id = OLD.enrollment_id) = 2
 AND NOT EXISTS (SELECT 1 FROM enrollment e JOIN year_correction k ON k.academic_year_id = e.academic_year_id
                 WHERE e.id = OLD.enrollment_id AND k.ended_utc IS NULL)
BEGIN SELECT RAISE(ABORT, 'year_closed'); END;

-- Identity records and the promotion journal are never deleted (soft deletion only; no purge in v1).
CREATE TRIGGER tr_student_no_delete BEFORE DELETE ON student
BEGIN SELECT RAISE(ABORT, 'soft_delete_only'); END;
CREATE TRIGGER tr_promotion_item_immutable BEFORE UPDATE ON promotion_item
BEGIN SELECT RAISE(ABORT, 'journal_immutable'); END;
CREATE TRIGGER tr_promotion_item_no_delete BEFORE DELETE ON promotion_item
BEGIN SELECT RAISE(ABORT, 'journal_immutable'); END;
CREATE TRIGGER tr_promotion_operation_immutable BEFORE UPDATE ON promotion_operation
BEGIN SELECT RAISE(ABORT, 'journal_immutable'); END;
CREATE TRIGGER tr_promotion_operation_no_delete BEFORE DELETE ON promotion_operation
BEGIN SELECT RAISE(ABORT, 'journal_immutable'); END;
CREATE TRIGGER tr_year_correction_no_delete BEFORE DELETE ON year_correction
BEGIN SELECT RAISE(ABORT, 'journal_immutable'); END;
CREATE TRIGGER tr_year_correction_closed_row BEFORE UPDATE ON year_correction
WHEN OLD.ended_utc IS NOT NULL OR NEW.academic_year_id <> OLD.academic_year_id OR NEW.granted_to <> OLD.granted_to
  OR NEW.reason <> OLD.reason OR NEW.started_utc <> OLD.started_utc OR NEW.expires_utc <> OLD.expires_utc
BEGIN SELECT RAISE(ABORT, 'journal_immutable'); END;
