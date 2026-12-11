# Phase 04 source and print contract

The [sanitized source field map](../phase-00/SOURCE-FIELD-MAP.md) defines the field IDs and source labels. The [executable map](../../src/ParvNegar.Application/School/SourceFieldMap.cs) records every field ID, model target and disposition. The application and domain suites cover the map and assessment pagination.

| Source | Model |
|---|---|
| Form A, educational assessments | Each cell refers to the annual enrollment and exact versions of the subject offering and assessment period. Missing cells have no row. The four source levels and explicit not-applicable status have distinct values. Remarks belong to the subject offering, and analysis and behavior belong to the enrollment. Behavior remains bounded text pending confirmation. The empty footer row has no storage field pending confirmation. |
| Form B, student profile | Reuse Phase 3B identity, enrollment, class, teacher and guardian data. Both father-name positions read the same value. The three seasonal fields are independent bounded text, with distinct absent and not-applicable states. The two visit labels address separate bounded text fields. Photo ingestion belongs to Phase 5. |
| Form C, talent and activity | Preserve the six documented groups and available options in an Owner-managed catalog. Selections retain their historical option versions. An absent form and a completed form with zero selections are distinct. |

## Assessment pagination

Phase 6 can use `AssessmentPrintLayout.Plan` with the authorized selection of exact period IDs in display order. The source preset uses two columns. For longer selections, paginate by both period columns and subject rows. Repeat the school, student, enrollment and column headings on continuation pages. Preserve each selected historical period, label and date range. Resolve values with the selected period and subject-offering IDs. Keep remarks aligned to subject rows and preserve the locations and meanings of the behavior, analysis and signature sections. Use the configured school title. Apply the relevant record, identifier and annual sensitive-value permissions when supplying layout data.

## Storage contract

Schema 5 adds `record_section`, `assessment_entry`, `assessment_remark`, `assessment_summary`, `season_status`, `visit_record`, `talent_form`, `talent_selection`, `talent_category` and `talent_option`. `record_section` carries the optimistic version for each enrollment and section. Services save the section in one transaction. Foreign keys and triggers enforce enrollment/year/grade association, historical references and the closed/removed enrollment rules. The archive and generation formats retain their existing versions. All schema tables participate in the generation logical digest. Audit events identify the action and record identifiers.

The checksummed migration adds the new tables without modifying migrations 1–4. The generation resolver selects or completes the authoritative generation before migration. Earlier binaries reject the newer business schema. See the [Phase 3B storage contract](../phase-03b/STORAGE-FORMAT.md) for inherited enrollment and catalog rules.
