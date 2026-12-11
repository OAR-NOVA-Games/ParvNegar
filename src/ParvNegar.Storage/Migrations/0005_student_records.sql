-- ParvNegar schema 5 (Phase 4): native student profile records per annual enrollment: educational assessment sheet
-- (levels per subject offering x assessment period, subject remarks, behaviour and performance-analysis text), seasonal
-- status (fall/winter/spring), the two visit texts of the profile form, and the talent/activity form with its Owner catalog
-- (docs/phase-04/PHASE-04-DESIGN.md, docs/phase-04/SOURCE-MODEL-MAP.md). Migrations 1-4 are unchanged.
-- IDs: lowercase canonical GUID text. Timestamps: ISO-8601 UTC. Unset = no row; explicit "not applicable" is its own value.
-- Every Phase 4 record is writable only while its enrollment is current (not removed), its student is not in the recycle bin
-- and its academic year is ACTIVE. A closed year is read-only here even while an Owner correction is open (that correction
-- covers enrollment and guardian rows only, O-08). Nothing in this schema is copied by promotion.

-- ---------------------------------------------------------------- talent catalog (Owner-configurable, retire-only)

CREATE TABLE talent_category (
    id             TEXT PRIMARY KEY NOT NULL,
    school_id      TEXT NOT NULL REFERENCES school_profile(id) ON DELETE RESTRICT,
    label          TEXT NOT NULL CHECK (length(label) BETWEEN 1 AND 100),
    display_order  INTEGER NOT NULL CHECK (display_order >= 1),
    retired        INTEGER NOT NULL DEFAULT 0 CHECK (retired IN (0, 1)),
    created_utc    TEXT NOT NULL,
    updated_utc    TEXT NOT NULL
) STRICT;

CREATE TABLE talent_option (
    id             TEXT PRIMARY KEY NOT NULL,
    category_id    TEXT NOT NULL REFERENCES talent_category(id) ON DELETE RESTRICT,
    label          TEXT NOT NULL CHECK (length(label) BETWEEN 1 AND 120),
    display_order  INTEGER NOT NULL CHECK (display_order >= 1),
    retired        INTEGER NOT NULL DEFAULT 0 CHECK (retired IN (0, 1)),
    created_utc    TEXT NOT NULL,
    updated_utc    TEXT NOT NULL
) STRICT;

CREATE INDEX ix_talent_category_school ON talent_category(school_id, retired, display_order);
CREATE INDEX ix_talent_option_category ON talent_option(category_id, retired, display_order);

-- ---------------------------------------------------------------- per-enrollment records

-- One row per enrollment and section once that section has been saved. version is the optimistic-concurrency token:
-- a save names the version it was based on, and a stale save is refused instead of overwriting.
-- section: 1 assessment, 2 seasonal status, 3 visits, 4 talents.
CREATE TABLE record_section (
    enrollment_id  TEXT NOT NULL REFERENCES enrollment(id) ON DELETE RESTRICT,
    section        INTEGER NOT NULL CHECK (section IN (1, 2, 3, 4)),
    version        INTEGER NOT NULL CHECK (version >= 1),
    updated_utc    TEXT NOT NULL,
    updated_by     TEXT NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
    PRIMARY KEY (enrollment_id, section)
) STRICT;

-- level: 1 «خیلی خوب», 2 «خوب», 3 «قابل قبول», 4 «نیاز به تلاش بیشتر» (EDU-01 source labels), 9 explicitly not applicable.
-- No row = unrecorded. No numeric conversion exists.
CREATE TABLE assessment_entry (
    enrollment_id  TEXT NOT NULL REFERENCES enrollment(id) ON DELETE RESTRICT,
    offering_id    TEXT NOT NULL REFERENCES subject_offering(id) ON DELETE RESTRICT,
    period_id      TEXT NOT NULL REFERENCES assessment_period(id) ON DELETE RESTRICT,
    level          INTEGER NOT NULL CHECK (level IN (1, 2, 3, 4, 9)),
    PRIMARY KEY (enrollment_id, offering_id, period_id)
) STRICT;

CREATE INDEX ix_assessment_entry_offering ON assessment_entry(offering_id);
CREATE INDEX ix_assessment_entry_period ON assessment_entry(period_id);

-- «ملاحظات»: one remark per subject offering and year (one column in the source form, not per period).
CREATE TABLE assessment_remark (
    enrollment_id  TEXT NOT NULL REFERENCES enrollment(id) ON DELETE RESTRICT,
    offering_id    TEXT NOT NULL REFERENCES subject_offering(id) ON DELETE RESTRICT,
    remark         TEXT NOT NULL CHECK (length(remark) BETWEEN 1 AND 500),
    PRIMARY KEY (enrollment_id, offering_id)
) STRICT;

CREATE INDEX ix_assessment_remark_offering ON assessment_remark(offering_id);

-- «وضعیت تربیتی» and «تحلیل عملکرد (ارتقاء، افت)». The source cells are empty in every sample, so their exact form is not
-- known: both are kept as bounded free text (isolated, pending owner confirmation; SOURCE-MODEL-MAP).
CREATE TABLE assessment_summary (
    enrollment_id  TEXT PRIMARY KEY NOT NULL REFERENCES enrollment(id) ON DELETE RESTRICT,
    behavior_text  TEXT NULL CHECK (behavior_text IS NULL OR length(behavior_text) BETWEEN 1 AND 1000),
    analysis_text  TEXT NULL CHECK (analysis_text IS NULL OR length(analysis_text) BETWEEN 1 AND 2000),
    CHECK (behavior_text IS NOT NULL OR analysis_text IS NOT NULL)
) STRICT;

-- «وضعیت تحصیلی» پاییز / زمستان / بهار of the profile form, entered independently of the assessment sheet and never derived
-- from it. season: 1 fall, 2 winter, 3 spring. state: 1 entered (text), 2 explicitly not applicable. No row = unset.
CREATE TABLE season_status (
    enrollment_id  TEXT NOT NULL REFERENCES enrollment(id) ON DELETE RESTRICT,
    season         INTEGER NOT NULL CHECK (season IN (1, 2, 3)),
    state          INTEGER NOT NULL CHECK (state IN (1, 2)),
    status_text    TEXT NULL CHECK (status_text IS NULL OR length(status_text) BETWEEN 1 AND 200),
    PRIMARY KEY (enrollment_id, season),
    CHECK ((state = 1) = (status_text IS NOT NULL))
) STRICT;

-- The two separate text sections of the profile form: «ثبت موارد پیگیری در طرح دیدار» (follow_up_text) and
-- «ثبت دیدار و بازدید» (visit_text). They are never merged. NULL = unset.
CREATE TABLE visit_record (
    enrollment_id   TEXT PRIMARY KEY NOT NULL REFERENCES enrollment(id) ON DELETE RESTRICT,
    follow_up_text  TEXT NULL CHECK (follow_up_text IS NULL OR length(follow_up_text) BETWEEN 1 AND 4000),
    visit_text      TEXT NULL CHECK (visit_text IS NULL OR length(visit_text) BETWEEN 1 AND 4000),
    CHECK (follow_up_text IS NOT NULL OR visit_text IS NOT NULL)
) STRICT;

-- Talent/activity form (TAL-01). A row means "completed" (possibly with no selection); no row means "not started".
CREATE TABLE talent_form (
    enrollment_id  TEXT PRIMARY KEY NOT NULL REFERENCES enrollment(id) ON DELETE RESTRICT,
    completed_utc  TEXT NOT NULL
) STRICT;

CREATE TABLE talent_selection (
    enrollment_id  TEXT NOT NULL REFERENCES talent_form(enrollment_id) ON DELETE RESTRICT,
    option_id      TEXT NOT NULL REFERENCES talent_option(id) ON DELETE RESTRICT,
    PRIMARY KEY (enrollment_id, option_id)
) STRICT;

CREATE INDEX ix_talent_selection_option ON talent_selection(option_id);

-- ---------------------------------------------------------------- persistence-boundary rules

-- Catalog values that are referenced keep their label; nothing in the catalog is deleted.
CREATE TRIGGER tr_talent_option_label BEFORE UPDATE ON talent_option
WHEN NEW.category_id <> OLD.category_id
  OR (NEW.label <> OLD.label AND EXISTS (SELECT 1 FROM talent_selection WHERE option_id = OLD.id))
BEGIN SELECT RAISE(ABORT, 'catalog_referenced'); END;
CREATE TRIGGER tr_talent_category_label BEFORE UPDATE ON talent_category
WHEN NEW.school_id <> OLD.school_id
  OR (NEW.label <> OLD.label AND EXISTS (SELECT 1 FROM talent_selection s JOIN talent_option o ON o.id = s.option_id WHERE o.category_id = OLD.id))
BEGIN SELECT RAISE(ABORT, 'catalog_referenced'); END;
CREATE TRIGGER tr_talent_option_no_delete BEFORE DELETE ON talent_option
BEGIN SELECT RAISE(ABORT, 'catalog_retire_only'); END;
CREATE TRIGGER tr_talent_category_no_delete BEFORE DELETE ON talent_category
BEGIN SELECT RAISE(ABORT, 'catalog_retire_only'); END;

-- A Phase 4 record changes only while its year is active, its enrollment current and its student not deleted.
-- No exception for an open correction. The key never moves to another enrollment.
CREATE TRIGGER tr_record_section_lock_insert BEFORE INSERT ON record_section
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = NEW.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_record_section_lock_update BEFORE UPDATE ON record_section
WHEN NEW.enrollment_id <> OLD.enrollment_id OR EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_record_section_lock_delete BEFORE DELETE ON record_section
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_assessment_entry_lock_insert BEFORE INSERT ON assessment_entry
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = NEW.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_assessment_entry_lock_update BEFORE UPDATE ON assessment_entry
WHEN NEW.enrollment_id <> OLD.enrollment_id OR EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_assessment_entry_lock_delete BEFORE DELETE ON assessment_entry
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_assessment_remark_lock_insert BEFORE INSERT ON assessment_remark
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = NEW.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_assessment_remark_lock_update BEFORE UPDATE ON assessment_remark
WHEN NEW.enrollment_id <> OLD.enrollment_id OR EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_assessment_remark_lock_delete BEFORE DELETE ON assessment_remark
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_assessment_summary_lock_insert BEFORE INSERT ON assessment_summary
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = NEW.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_assessment_summary_lock_update BEFORE UPDATE ON assessment_summary
WHEN NEW.enrollment_id <> OLD.enrollment_id OR EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_assessment_summary_lock_delete BEFORE DELETE ON assessment_summary
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_season_status_lock_insert BEFORE INSERT ON season_status
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = NEW.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_season_status_lock_update BEFORE UPDATE ON season_status
WHEN NEW.enrollment_id <> OLD.enrollment_id OR EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_season_status_lock_delete BEFORE DELETE ON season_status
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_visit_record_lock_insert BEFORE INSERT ON visit_record
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = NEW.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_visit_record_lock_update BEFORE UPDATE ON visit_record
WHEN NEW.enrollment_id <> OLD.enrollment_id OR EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_visit_record_lock_delete BEFORE DELETE ON visit_record
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_talent_form_lock_insert BEFORE INSERT ON talent_form
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = NEW.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_talent_form_lock_update BEFORE UPDATE ON talent_form
WHEN NEW.enrollment_id <> OLD.enrollment_id OR EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_talent_form_lock_delete BEFORE DELETE ON talent_form
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_talent_selection_lock_insert BEFORE INSERT ON talent_selection
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = NEW.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_talent_selection_lock_update BEFORE UPDATE ON talent_selection
WHEN NEW.enrollment_id <> OLD.enrollment_id OR EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;
CREATE TRIGGER tr_talent_selection_lock_delete BEFORE DELETE ON talent_selection
WHEN EXISTS (SELECT 1 FROM enrollment e JOIN academic_year y ON y.id = e.academic_year_id JOIN student s ON s.id = e.student_id
             WHERE e.id = OLD.enrollment_id AND (y.state <> 1 OR e.removed_utc IS NOT NULL OR s.deleted_utc IS NOT NULL))
BEGIN SELECT RAISE(ABORT, 'record_locked'); END;

-- Assessment cells and remarks reference a current, applicable subject offering of the enrollment's own year and grade and
-- a current assessment period of the same year. Rows that reference a retired version are history: they stay readable
-- and never change.
CREATE TRIGGER tr_assessment_entry_reference_insert BEFORE INSERT ON assessment_entry
WHEN NOT EXISTS (SELECT 1 FROM subject_offering o JOIN enrollment e ON e.id = NEW.enrollment_id
                WHERE o.id = NEW.offering_id AND o.academic_year_id = e.academic_year_id AND o.grade = e.grade
                  AND o.applicable = 1 AND o.retired = 0)
  OR NOT EXISTS (SELECT 1 FROM assessment_period p JOIN enrollment e ON e.id = NEW.enrollment_id
                WHERE p.id = NEW.period_id AND p.academic_year_id = e.academic_year_id AND p.retired = 0)
BEGIN SELECT RAISE(ABORT, 'record_reference'); END;
CREATE TRIGGER tr_assessment_entry_reference_update BEFORE UPDATE ON assessment_entry
WHEN NEW.offering_id <> OLD.offering_id OR NEW.period_id <> OLD.period_id
  OR NOT EXISTS (SELECT 1 FROM subject_offering o JOIN enrollment e ON e.id = OLD.enrollment_id
                WHERE o.id = OLD.offering_id AND o.academic_year_id = e.academic_year_id AND o.grade = e.grade
                  AND o.applicable = 1 AND o.retired = 0)
  OR NOT EXISTS (SELECT 1 FROM assessment_period p JOIN enrollment e ON e.id = OLD.enrollment_id
                WHERE p.id = OLD.period_id AND p.academic_year_id = e.academic_year_id AND p.retired = 0)
BEGIN SELECT RAISE(ABORT, 'record_reference'); END;
CREATE TRIGGER tr_assessment_entry_reference_delete BEFORE DELETE ON assessment_entry
WHEN NOT EXISTS (SELECT 1 FROM subject_offering o JOIN enrollment e ON e.id = OLD.enrollment_id
                WHERE o.id = OLD.offering_id AND o.academic_year_id = e.academic_year_id AND o.grade = e.grade
                  AND o.applicable = 1 AND o.retired = 0)
  OR NOT EXISTS (SELECT 1 FROM assessment_period p JOIN enrollment e ON e.id = OLD.enrollment_id
                WHERE p.id = OLD.period_id AND p.academic_year_id = e.academic_year_id AND p.retired = 0)
BEGIN SELECT RAISE(ABORT, 'record_reference'); END;
CREATE TRIGGER tr_assessment_remark_reference_insert BEFORE INSERT ON assessment_remark
WHEN NOT EXISTS (SELECT 1 FROM subject_offering o JOIN enrollment e ON e.id = NEW.enrollment_id
                WHERE o.id = NEW.offering_id AND o.academic_year_id = e.academic_year_id AND o.grade = e.grade
                  AND o.applicable = 1 AND o.retired = 0)
BEGIN SELECT RAISE(ABORT, 'record_reference'); END;
CREATE TRIGGER tr_assessment_remark_reference_update BEFORE UPDATE ON assessment_remark
WHEN NEW.offering_id <> OLD.offering_id OR NOT EXISTS (SELECT 1 FROM subject_offering o JOIN enrollment e ON e.id = OLD.enrollment_id
                WHERE o.id = OLD.offering_id AND o.academic_year_id = e.academic_year_id AND o.grade = e.grade
                  AND o.applicable = 1 AND o.retired = 0)
BEGIN SELECT RAISE(ABORT, 'record_reference'); END;
CREATE TRIGGER tr_assessment_remark_reference_delete BEFORE DELETE ON assessment_remark
WHEN NOT EXISTS (SELECT 1 FROM subject_offering o JOIN enrollment e ON e.id = OLD.enrollment_id
                WHERE o.id = OLD.offering_id AND o.academic_year_id = e.academic_year_id AND o.grade = e.grade
                  AND o.applicable = 1 AND o.retired = 0)
BEGIN SELECT RAISE(ABORT, 'record_reference'); END;

-- Talent selections reference current catalog values; a selection of a value retired later is history and never changes.
CREATE TRIGGER tr_talent_selection_reference_insert BEFORE INSERT ON talent_selection
WHEN NOT EXISTS (SELECT 1 FROM talent_option o JOIN talent_category k ON k.id = o.category_id
                WHERE o.id = NEW.option_id AND o.retired = 0 AND k.retired = 0)
BEGIN SELECT RAISE(ABORT, 'record_reference'); END;
CREATE TRIGGER tr_talent_selection_reference_update BEFORE UPDATE ON talent_selection
BEGIN SELECT RAISE(ABORT, 'record_reference'); END;
CREATE TRIGGER tr_talent_selection_reference_delete BEFORE DELETE ON talent_selection
WHEN NOT EXISTS (SELECT 1 FROM talent_option o JOIN talent_category k ON k.id = o.category_id
                WHERE o.id = OLD.option_id AND o.retired = 0 AND k.retired = 0)
BEGIN SELECT RAISE(ABORT, 'record_reference'); END;
-- A completed talent form returns to "not started" only when it holds no historical selection.
CREATE TRIGGER tr_talent_form_no_orphan BEFORE DELETE ON talent_form
WHEN EXISTS (SELECT 1 FROM talent_selection WHERE enrollment_id = OLD.enrollment_id)
BEGIN SELECT RAISE(ABORT, 'record_reference'); END;
