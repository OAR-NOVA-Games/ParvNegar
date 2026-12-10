# Migration report: schema 2 → 3

| Case | Behaviour | Evidence |
|---|---|---|
| New installation | Setup applies migrations 1–3; V1 marker, legacy generation 1; floor from the verified license; witness written | `RotationTests`, `LicenseFloorTests` |
| Phase 2 installation (schema 2, V1) | Migration 3 runs transactionally at the first sign-in (defaults `legacy`/1); the floor is initialized from trusted evidence (§18.8); the witness is written | `LicenseFloorTests.Migration_initializes_the_floor_…` (4 cases), `…higher_anchor…`, `An_untrusted_anchor_is_no_evidence` |
| Phase 1 data sets (schema 1) | Migrations 2 and 3 in sequence | Cross-edition 16 Phase 1 data sets (CROSS-EDITION-EVIDENCE) |
| Uninitialized or malformed | Unchanged Phase 2 behaviour; a malformed marker means `InvalidInstallation` | `RotationTests.Witness_conflict_and_malformed_markers_fail_closed` |
| Downgrade to Phase 2 | Refused before any protected mutation: schema 3 is "newer than the app", and marker V2 is "malformed" | Real Phase 2 binaries: `tools/Run-DowngradeCheck.ps1` (CROSS-EDITION-EVIDENCE §3) |

Previously applied migrations were not rewritten (checksums verified at every open). A revision that was lost before migration cannot be reconstructed.
