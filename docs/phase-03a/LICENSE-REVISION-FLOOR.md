# Durable license revision floor and repair

- **Design:** PHASE-03A-DESIGN §18.8 (supersedes §9).
- **Decision:** D-3A-05; ADR-P3A-03.
- **Code:**
  - `GenerationStore.AdvanceLicenseFloor` and `InitializeLicenseFloor`;
  - `SessionManager.LicenseGate`, `ImportLicenseSignedIn`, `PendingLicenseCandidate`;
  - setup in `BuildInstallation`.

## Contract

| Item | Rule |
|---|---|
| Identity | SHA-256 of the signed canonical payload (`LicenseCheck.PayloadSha256`) |
| State | `installation_info.license_max_revision`, `license_payload_sha256`, `license_floor_state` (0 unset, 1 established, 2 identity unknown) |
| Advance | Higher revision → accepted. Equal revision → unchanged only when established and the hash is identical. Otherwise conflict or lower. Never `<=` |
| Setup | Floor = the verified setup license (state 1) |
| Migration (state 0) | `max(installed same-entitlement revision, anchor revision)`; the anchor counts only with a valid MAC, the same entitlement and a revision above 1. The hash is stored only when the installed revision equals the floor; otherwise state 2 (repair) |
| Pre-unlock import into an initialized installation | Staged in `license.pnlic.pending`; the working file is never replaced before the floor accepts the candidate |
| Signed-in Owner import | pending → compare-and-set → replace (`DurableFile.Replace`) → anchor rebuilt from the floor |
| Sign-in gate | Foreign → refused. Lower, conflict or unknown identity → Owner gets `LicenseRepairRequired`, delegates are refused. Higher → advanced |
| Narrow sign-in exception | A pending candidate that verifies for this hardware and product allows sign-in and recovery; the gate then decides |
| Repair state | License import and sign-out only; `Demand` refuses every permission. The Persian status line says that the recorded revision floor is newer than the installed license (`Strings.LicenseRepairFloorNewer`, 2026-12-10); it no longer claims that a newer file is installed on this computer |
| Ambiguous S3′ completion (D-3A-11) | G′ must carry the same license id as G and a floor not lower than G's; the entitlement must be installed or pending for the same license id. Otherwise the completion is refused (`LicenseInvalid` or `Refused`) and nothing is written |

## Tests

- **`LicenseFloorTests`:** 13 cases, covering:
  - migration matrix (installed only; equal; installed higher; anchor higher);
  - untrusted anchor;
  - conflict after migration;
  - signed-in advance, lower and conflict;
  - lost anchor with an older license copied in by hand (Owner repair, delegate refused);
  - pre-unlock staging and promotion;
  - staged conflict discarded;
  - wrong device with a pending reissue;
  - floor across rotation and transfer;
  - interrupted import.
- **Crash tests:** `License_import_killed_at_each_step_…` (3 points).

## Not claimed

- Resistance to a full-folder rollback.
- Reconstruction of a floor lost before migration.
