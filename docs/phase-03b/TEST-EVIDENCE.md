# Phase 3B test and qualification evidence

Machine: Windows 11 Home 10.0.26300 x64, .NET SDK 10.0.401. Every gate ran alone, in the foreground, one after the other, with its own log under `artifacts/logs/p3b-*.log` (local, ignored). Synthetic data and test keys only.

**Qualified source:** `b9d99659adf493f0161d1e1be3d61383be616c34`. After that commit, only documentation and screenshots changed; under CI-2 they are not build-affecting.

## 1. Gates

| # | Gate | Command | Result | Exit |
|---|---|---|---|---|
| 1 | Locked build ×4 | `build.ps1 -LockedRestore` | `BUILD_OK`; 0 warnings; net10 x64 13 s, net10 x86 14 s, net48 x64 11 s, net48 x86 10 s | 0 |
| 2 | Full unfiltered test suite | `test.ps1 -NoBuild` (six projects × four combinations, sequential) | 24/24 runs, **1,970 executions**, 0 failed, 0 skipped (§2) | 0 |
| 3 | Cross-edition | `tools/Run-CrossEdition.ps1` | 297/297 rows PASS, `FAILED_CHECKS=0` (§3) | 0 |
| 4 | Upgrade from a real Phase 3A build | `tools/Run-UpgradeCheck.ps1` (Phase 3A `a6a12bb`), net10 x64 and `-Tfm net48 -Rid win-x86` | 15/15 checks each, `UPGRADE_FAILED_CHECKS=0` (§4) | 0 / 0 |
| 5 | Downgrade to real Phase 2 binaries | `tools/Run-DowngradeCheck.ps1` (Phase 2 `0c63d8f`) | 4 cases × 4 combinations pass, `DOWNGRADE_FAILED_RUNS=0` | 0 |
| 6 | UI evidence | `tools/Run-UiSmoke.ps1` (net10 x64) and `-Tfm net48 -Rid win-x86 -OutDir C:\pnui86` | `result PASS` on both, Light and Dark, including six Phase 3B steps; peak private bytes 424 MB and 237 MB (§5) | 0 / 0 |
| 6b | UI on a long Legacy x86 path | same, `-OutDir` of 116 characters | All Phase 3B steps OK. Rotation steps 24–28 fail as in Phase 3A (known long-path residual, §5) | 3 |
| 7 | Compatibility kit | `tools/Build-CompatKit.ps1` | 41,281,566 bytes, SHA-256 `ab41b6d0fe8503a5c4a48709cd3b7e248f45b3995c9a65f347a710d4f25393aa` | 0 |
| 7b | Kit smoke on this Windows 11 | `ParvNegar.DevTool compat` (net10 x64, net48 x86) | 6/6 PASS each | 0 / 0 |
| 8 | Release gate on the development build (negative) | `tools/check-release-profile.ps1 -OutputDir …\net48\win-x86` | Refused for the 4 expected reasons | 1 (expected) |
| 9 | Native imports | `python tools/check-native-imports.py` | `WINDOWS7_BLOCKERS=0`; `sqlite3mc.dll` imports KERNEL32 only | 0 |
| 10 | Dependency audit | `dotnet list ParvNegar.sln package --vulnerable --include-transitive` | 15 projects, no vulnerable packages; package locks unchanged from Phase 3A | 0 |
| 11 | CI policy and gate self-tests | `tools/ci/Test-CiMapping.ps1`, `tools/ci/Test-HygieneGates.ps1` | `CI_MAPPING_OK cases=85`, `HYGIENE_GATE_TESTS_OK cases=28` | 0 / 0 |
| 12 | Hygiene and issuer isolation | `tools/check-repo-hygiene.ps1`, `tools/check-issuer-isolation.ps1` | `HYGIENE_OK`, `ISOLATION_OK` (also before every commit) | 0 |

**History.** The first background run of gate 2 was stopped by Claude Code under system memory pressure before any project finished. It produced no result and is not evidence. The rerun at the user's request completed (row 2).

## 2. Test executions

| Project | net10 x64 | net10 x86 | net48 x64 | net48 x86 |
|---|---:|---:|---:|---:|
| Domain | 38 | 38 | 38 | 38 |
| Security | 78 | 78 | 78 | 78 |
| Storage | 64 | 64 | 64 | 64 |
| Licensing | 51 | 51 | 48 | 48 |
| Application | 227 | 227 | 227 | 227 |
| App | 36 | 36 | 36 | 36 |
| **Total** | **494** | **494** | **491** | **491** |

That is 1,970 executions, up from 1,778 in Phase 3A (+48 per combination). The new tests are listed below.

| Area | Tests |
|---|---|
| Required fields and normalization | `SchoolTests.Required_fields_*`, `Names_are_normalized_*`, `SchoolRulesTests.Letters_are_normalized_*` |
| National ID | `National_id_needs_ten_digits_*` (format, Persian digits, leading zeros, checksum acknowledgement, re-acknowledgement), `Duplicate_known_ids_*` (including deleted records, restore, no name matching), `Check_digit_agrees_*`, `Masked_form_*` |
| Sensitive data and permissions | `Sensitive_values_and_full_ids_*` (masking, opt-in columns, separate view and edit, delegates gain nothing, Owner-only catalogs), `Restricted_states_*` |
| Years | `Years_move_draft_active_closed_*` (single active year, no reopen, persistence triggers), `A_closed_year_is_read_only_*` (services and triggers) |
| Scoped correction | `Owner_correction_needs_fresh_reauthentication_*` (ticket intent and age, reason, 30-minute expiry, audit without the reason), `A_delegate_cannot_open_a_correction_and_lock_logout_and_restart_end_it` |
| Catalogs | `Subject_offerings_*` (versioning, not applicable, no invented curriculum), `Priority_values_*` (empty start, referenced labels fixed, retire only) |
| Assessment periods | `Any_number_of_non_overlapping_periods_*` (1, 2, 3, 5), `Periods_validate_range_overlap_*` (presets, versioned rename, closed year, triggers), `Two_period_preset_*`, `Period_rules_*` |
| Promotion | `Promotion_previews_conflicts_commits_atomically_and_is_idempotent`, `Grade_six_completes_*` (no grade 7, closed target refused, closed source allowed) |
| Recycle bin and search | `Soft_deletion_separates_*`, `Search_pages_are_bounded_*` |
| Privacy | `Audit_records_ids_and_actions_only_*` (audit text and every installation file scanned for names, IDs, notes, guardian names and mobile numbers) |
| Generations and backup | `Rotation_carries_every_school_table_unchanged`; `A_fresh_backup_contains_the_school_tables_*` (schema 4 archive restores equal, and deleting one row of any of the 14 school tables changes the logical digest) |
| Migration | `Phase_3A_schema_3_database_with_data_upgrades_to_schema_4_*`, `Failed_schema_4_migration_leaves_the_schema_3_database_unchanged`, `Verify_applied_writes_nothing_and_refuses_newer_or_changed_schemas` |
| UI strings | `SchoolStringsTests` (every error code and conflict has its own Persian message, no Arabic Yeh/Kaf, Solar date parsing) |

## 3. Cross-edition

- **School data in the generation chain.** `gen-setup` now creates the school data through the real `SchoolService`:
  - years and classes, a teacher, a subject;
  - three-season periods and the priority catalog;
  - five students with guardians and sensitive values;
  - a committed promotion, a closed year and a finished correction.
- **Digest.** The chain digest covers every row of all 14 school tables.
- **What it shows.** The digest stays equal on all four builds through:
  - rotation;
  - interrupted-rotation rollback;
  - ownership transfer and delegate re-enrollment;
  - completion of the ambiguous state after a real kill, for both a rotation and a transfer.
- **Data-set interop.** The produced data set now holds schema 4 records: teacher, identity parts, annual sensitive values, guardian, subject offering and periods. Every build verifies them on every producer's data set and backup (16 pairs).

## 4. Upgrade and downgrade

| Scenario | Result (net10 x64 and net48 x86) |
|---|---|
| A. Populated Phase 3A installation, rotated to generation 2 by the Phase 3A build | Phase 3B migrates it to schema 4. Students are equal to the Phase 3A digest; the audit is intact |
| A. The Phase 3A build signs in or rotates afterwards | Refused. Every protected file is byte-identical (the pre-unlock throttle and journal are excluded, as in `Phase2DowngradeTests`) |
| A. Phase 3B rotates the upgraded installation | Generation 3; students equal; audit intact |
| B. Phase 3A rotation killed right after P6 (S3′, schema 3 on both sides) | Phase 3B detects the ambiguity and completes forward with both recovery keys. It migrates only afterwards: schema 4, students equal, audit intact |
| Phase 2 builds on Phase 3B installations | Refused in all four cases on all four combinations, with files unchanged |

## 5. UI

- **Steps.** Six new smoke steps run with invented names and an unknown national ID:
  - years, a teacher and classes;
  - the two-period preset plus a third period, subjects including "not applicable", and the priority catalog;
  - the check-digit refusal;
  - a saved student with guardian and sensitive values, and a second student;
  - the promotion preview;
  - the two-click promotion commit.
- **Screenshots.** The steps are captured in Light and Dark on both builds (`screenshots/`, 28 images).
- **Capture guard.** An earlier attempt had every capture refused by the privacy guard ("another window covers the capture area") while another window was in front. The guard was not changed. The final runs had an uncovered window.
- **Long path.** On a 116-character output path, Legacy x86 completes every Phase 3B step. The rotation steps fail at the same point as in Phase 3A (UI-UX-REPORT §8 of Phase 3A: rotation file I/O under a long synthetic path on .NET Framework). That is an existing platform release gate, not a Phase 3B change. The short-path run passes.
- **Cosmetic.** In Dark, ComboBox drop-downs keep the light system style. This is the same class as the known scroll-bar item.

## 6. Fingerprints (`b9d9965` build)

| Item | SHA-256 (first 16 hex) |
|---|---|
| `Directory.Packages.props` | `3af16c8620e74684` (unchanged) |
| `global.json` | `6a8e9044030d136b` (unchanged) |
| 16 `packages.lock.json` (concatenated, sorted by path) | `b08d0d0d0e96e86c` (unchanged) |
| ParvNegar.exe net10 x64 / net10 x86 / net48 x64 / net48 x86 | `98521f1b70171b31` / `ad9f72bfe5b87463` / `ff4344dc3652767f` / `7965fb6b19525034` |
| Full test log `artifacts/logs/p3b-test-full.log` | `fbc7fc369ac17785` |
