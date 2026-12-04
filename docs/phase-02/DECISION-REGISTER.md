# Phase 2 — Decision Register

Date: 2026-11-27. Continues `docs/phase-01/DECISION-REGISTER.md`.

Status values:
- **Approved:** an owner decision, with its date.
- **Engineering:** an agent decision; it can be reviewed and changed.
- **Open:** not decided yet.

## 1. Owner decisions recorded in Phase 2

| ID | Decision | Status | Where implemented |
|---|---|---|---|
| G-P1-MERGE | Phase 1 review follow-up accepted; push `feat/phase-01`, open the pull request and merge it into `main` | **Approved 2026-11-27** | PR #1, merge commit `853dc56` |
| G-VIS | Repository visibility: stays **public** for now (GitHub Actions minutes are free for public repositories). The agent may make it private if needed | **Approved 2026-11-27** | Risk noted in PRIVACY-CHECKLIST §5 |
| N-01 | Formal school name «دبستان دخترانه شاهد شهیده شهناز کریمی» and the two supplied school logos may be used in the application | **Approved 2026-11-27** | `src/ParvNegar.App/Config/school-profile.xml`, `Config/school/` |
| UI-SPLASH | Startup splash with the OAR NOVA studio mark for 2 seconds | **Approved 2026-11-27** | `SplashWindow` (Phase 1 follow-up) |
| L-POL-1 | Perpetual offline license | **Approved** (Phase 2 prompt §4) | LICENSE-FORMAT §3 (`policy = perpetual`, `expires_at = null`) |
| L-POL-2 | One licensed device; limited hardware-change tolerance; publisher-approved reissue for substantial changes or a replacement PC | **Approved** | DEVICE-BINDING §3, LICENSE-REISSUE-POLICY |
| L-POL-3 | The same license is valid for the Modern and Legacy editions and for x86 and x64 | **Approved** | `editions`, `architectures` claims; CROSS-EDITION-EVIDENCE §3 |
| L-KEY | Independent product-specific signing key, not the YariZan key | **Approved** | SIGNING-KEY-CUSTODY |
| R-KEY | Owner-held, installation-specific recovery key | **Approved** | RECOVERY-POLICY |
| A-MODEL | Owner and delegated-administrator accounts; explicit permissions; delegates denied by default | **Approved** | AUTHORIZATION-MATRIX |
| P-POL | Passwords of 15–128 characters; Unicode; paste allowed; offline common-password blocklist; no composition rules; mandatory change of the initial password; no forced periodic change | **Approved** | PASSWORD-POLICY |
| T-POL | Persistent progressive throttling; no permanent automatic lockout | **Approved** | SESSION-SECURITY §4 |
| S-POL | Passwords are never remembered; remembering the username is optional; lock after 15 minutes of inactivity, at once when Windows locks, and on suspend, sleep or hibernation | **Approved** | SESSION-SECURITY §2–3 |
| O-10 | **Light and Dark themes** (supersedes the Phase 1 "Light only" decision) | **Approved** | `Themes/Light.xaml`, `Themes/Dark.xaml` |
| BR-1 | Official school and publisher logos displayed in the application | **Approved** | Home, footer, About, splash |
| CI-1 | Selective GitHub Actions CI with controlled minute use | **Approved** | CI-STRATEGY |
| CI-DRAFT | Draft pull requests run the hygiene gate only (commit `adf539b`) | **Approved 2026-12-01, superseded the same day by CI-2**: it let a draft with source changes report `ci-result = success` | CI-STRATEGY §9 |
| CI-2 | **Local-first, selective, merge-gated CI for the future private repository** (shared, limited Actions allowance; free public usage is not a design argument). All four build/test combinations and x86 stay in CI; security tests unchanged. Draft PRs: Linux quick validation only, and `ci-result` fails while full qualification is required. Full gate when ready, on build-affecting changes to a ready PR, on manual request, and after merge unless verified evidence ties main's tree to a qualified PR. No visibility change, no paid runners, no billing change | **Approved 2026-12-01** (owner closure prompt §2) | `ci.yml`, `tools/ci/*`; CI-STRATEGY |
| CI-TARGET | **Monthly ParvNegar CI budget.** Target 200 Linux-minute equivalents per month (about 10% of the shared organization allowance); warning threshold 300 (about 15%). Planning and reporting targets only: never a reason to skip required qualification. All four build/test combinations, the Linux-only draft path, full qualification before merging build-affecting changes and verified evidence reuse stay. Unknown or unverifiable qualification states fail closed or run full validation. No additional paid usage, no billing change, no visibility change, no change to other organization repositories | **Approved 2026-12-04** (owner Phase 2 merge prompt §2) | CI-STRATEGY §7 |
| OFF-1 | Fully offline application runtime | **Approved** | No network code in the product |
| O-MULTIOWNER | **Single Owner.** Exactly one active Owner per initialized installation; any number of delegated administrators. Ordinary role changes never create an Owner. Ownership moves only through a dedicated, authenticated, transactional and crash-safe transfer operation (current Owner re-authenticates, new Owner credentials, new recovery key confirmed before the old one is invalidated, affected sessions ended, privacy-minimized audit event). The transfer workflow is deferred behind gate **G-OWNER-TRANSFER**; until then promotion is disabled | **Approved 2026-11-30** | `SetRole`/`SetAccountStatus` refuse with `OwnershipTransferRequiredException`; RECOVERY-POLICY §7; AUTHORIZATION-MATRIX §1 |
| O-BACKUP-PERM | **Full-dataset portable backup creation is Owner-only.** Restore and recovery stay Owner-only. A legacy `backup.create` grant is ignored. Permission-scoped exports are a separate future design. No backup UI in Phase 2 | **Approved 2026-11-30** | `Permissions.BackupCreate` moved to `OwnerOnly`; AUTHORIZATION-MATRIX |
| O-LIC-FOREIGN | **An initialized installation stays bound to its original entitlement** (`license_id`). Same revision re-import is idempotent, a newer revision of the same `license_id` is accepted, an older revision known locally is refused, a foreign `license_id` is refused. Reissue or migration only through the publisher procedure. No silent reinitialization; no license-based decryption. Perpetual offline licensing and 2-of-3 binding unchanged. Commercial reissue: manual, case by case, no numeric limit | **Approved 2026-11-30** | `LicenseStatus.ForeignEntitlement`, `LicenseBinding` anchor, sign-in check against `installation_info.license_id`; LICENSING-ARCHITECTURE §6a; LICENSE-REISSUE-POLICY |
| O-ACL | **Dedicated local Windows group "ParvNegar Users".** SYSTEM and Administrators Full control; the group Modify (minimum for operation); other standard accounts no access. SIDs, not localized names. Group membership is an OS prerequisite only; ParvNegar sign-in and DPAPI LocalMachine + password unlock unchanged. Junctions refused, no broad grants, ACL maintenance inside the installation-wide exclusion, administrator-controlled setup/repair, no routine elevation. Installer integration in Phase 7. The developer's real accounts and groups are not changed | **Approved 2026-11-30** | `DataFolderAcl` (group SID, lock-guarded narrowing), `tools/admin/Repair-DataFolderAcl.ps1`; SESSION-SECURITY §7 |
| O-PWLIST | **Versioned, internally maintained offline blocklist** (English, Persian, Finglish, numeric, keyboard and context words). Only material with established provenance; no third-party datasets of unclear licence; no online checks; passwords and rejected values never logged. 15–128, NFC, paste, no composition rules, Argon2id bounds and throttling unchanged | **Approved 2026-11-30** | `common-passwords.txt` version 2, `PasswordPolicy` stems and layout checks; PASSWORD-POLICY §4 |
| O-LMK-ROT | **LMK rotation approved in principle for Phase 3A**, subject to its detailed engineering review. Not implemented in Phase 2. Phase 3 is split into 3A (cryptographic lifecycle) and 3B (school data). Phase 5 extends rotation to attachments and per-document keys | **Approved 2026-11-30** | LMK-ROTATION-PLAN, PHASE-03-PLAN |
| O-KEY-DEFER | Production signing-key ceremony deferred until commercial-release preparation; no production key, license or trust anchor in this phase | **Approved 2026-11-30** | RELEASE-GATE, SIGNING-KEY-CUSTODY |

## 2. Engineering decisions (reviewable)

| ID | Decision | Reference |
|---|---|---|
| E-P2-01 | Signed artifacts use ES256 in IEEE P1363 form, with a separate domain prefix per artifact type. The payload is canonical JSON, carried as base64url; the envelope is canonical JSON. Only low-S signatures are accepted | ADR-P2-01, LICENSE-FORMAT |
| E-P2-02 | Device binding v1: SMBIOS UUID, system-disk serial and MachineGuid, read with plain Win32 calls (no WMI); a match needs 2 of the 3 signals | ADR-P2-02, DEVICE-BINDING |
| E-P2-03 | Owner provisioning is a signed file holding an HMAC commitment to a 160-bit bootstrap code that is delivered separately | ADR-P2-03, PROVISIONING-ARCHITECTURE |
| E-P2-04 | PNKE v2 key envelope: its AAD binds the envelope ID, revision and username hash. The database is the authority for accounts | ADR-P2-04, STORAGE-CONTRACT-CHANGES |
| E-P2-05 | A pre-unlock guard key protected by DPAPI LocalMachine is used for the throttling state and the pre-unlock journal | SESSION-SECURITY §4–5 |
| E-P2-06 | Audit log as an HMAC chain under the LMK-derived audit key, limited to 50,000 events and pruned behind a moving anchor | AUDIT-LOG-FORMAT |
| E-P2-07 | The recovery key is rotated automatically after every recovery; recovery after a Windows reinstall re-binds the device | RECOVERY-POLICY |
| E-P2-08 | Only one Argon2id operation runs at a time per process (memory limit for 32-bit PCs with 2 GB) | SESSION-SECURITY §6 |
| E-P2-09 | Trust anchors are embedded per build profile: Development or Production. Production is empty until the key ceremony | SIGNING-KEY-CUSTODY §5 |
| E-P2-10 | Passwords are normalized with NFC only. There is no Persian/Arabic letter unification, so the student-name search normalization is not used for passwords | PASSWORD-POLICY §2 |
| E-P2-11 | Dark theme header: the brand kit has no product logo for dark surfaces, so the Dark header shows the approved app icon and the product name as text. No logo is recolored | UI-UX-REPORT §4 |
| E-P2-12 | A single CI workflow with path classification. Unknown paths always run the full gate; `ci-result` is the one aggregate required check | CI-STRATEGY |
| E-P2-13 | (2026-11-29) A new recovery key is pending until the owner confirms it; the used or previous key stays valid until then; signing in with `recovery_confirmed = 0` is restricted to the recovery-key workflow | ADR-P2-06, RECOVERY-POLICY §2 |
| E-P2-14 | (2026-11-29) Installation-wide exclusive data-root guard (`parvnegar.lock`, FileShare.None) held by SessionManager; fail closed; the mutex is advisory only (Local fallback removed) | ADR-P2-06, SESSION-SECURITY §6 |
| E-P2-15 | (2026-11-29) Existing data roots validated at every start: junctions refused; inheritance and broad entries narrowed when the owner account may do so, otherwise fail closed; named entries kept | SESSION-SECURITY §7 |
| E-P2-16 | (2026-11-29) Inactivity timeout enforced in `Demand`/`Run`; non-blocking `RequestLock` for Windows events; a running operation is rolled back at lock | SESSION-SECURITY §2–3 |
| E-P2-17 | (2026-11-29) A lower revision of the installed license id never replaces a higher one (`Superseded`) | PHASE-02-REVIEW-FOLLOWUP §10 |
| E-P2-18 | (2026-11-29) Commercial release gate: MSBuild `ParvCommercialRelease` and `tools/check-release-profile.ps1`; `PARV_PRODUCTION` compiles out the smoke entry | RELEASE-GATE |
| E-P2-19 | (2026-11-29) Public screenshots show a labelled non-functional sample instead of any recovery key | UI-UX-REPORT, SmokeFlow |
| E-P2-20 | (2026-11-30) License entitlement anchor `security/license-binding.json` (MAC with the DPAPI guard key) for pre-unlock decisions; `installation_info.license_id` stays authoritative and is checked at sign-in and recovery | LICENSING-ARCHITECTURE §6a, STORAGE-CONTRACT-CHANGES §5 |
| E-P2-21 | (2026-11-30) The group is resolved once by name on the local machine and used by SID; a group entry is only added (never broad SIDs); narrowing runs only while holding the data-root lock (`AclOutcome.InUse` otherwise) | SESSION-SECURITY §7 |
| E-P2-22 | (2026-11-30) Blocklist stems, Unicode-digit sequences, ZWNJ-insensitive comparison and Persian/Latin keyboard-layout transliteration; hash-set lookup, a few thousand entries at most | PASSWORD-POLICY §4 |
| E-P2-23 | (2026-12-01) Data-root ownership and named entries: only SYSTEM, Administrators or the running bootstrap account may own the root; named entries only on an administrator-owned root and without permission-change rights; subfolders scanned; unapproved entries fail closed and are never removed automatically; elevated creators get no personal entry; the repair script sets the Administrators owner and reduces Full control to Modify (supersedes "named entries kept" in E-P2-15) | SESSION-SECURITY §7 |
| E-P2-24 | (2026-12-01) Without a verifiable license anchor, a valid installed license is the provisional pre-unlock binding; the anchor is re-created from the database after a credential check when the installed license is not the entitlement. No storage format change; the revision floor limit is documented | LICENSING-ARCHITECTURE §6a |
| E-P2-25 | (2026-12-01) Single Owner invariant enforced at sign-in and recovery: zero or several active Owners fail closed (`OwnerInvariantViolation`), with no automatic choice, demotion or deletion | AUTHORIZATION-MATRIX §1 |
| E-P2-26 | (2026-12-01) CI qualification evidence: GitHub API facts plus a recomputed merge tree and a fingerprint of build-affecting content; anything unproven runs the full gate. The hygiene and isolation gates are portable and self-tested on Windows PowerShell 5.1 and PowerShell 7 on Linux (fixes the quote-stripping bug in the signing-key pattern and the quoted non-ASCII names) | CI-STRATEGY §4–5 |

## 3. Open decisions and owner inputs

| ID | Topic | Needed by | Recommendation |
|---|---|---|---|
| G-OWNER-TRANSFER | Dedicated ownership-transfer workflow (O-MULTIOWNER): design, crash-safety tests and UI | Before an Owner handover is needed in the field | RECOVERY-POLICY §7. Until then a lost or departing Owner is handled by the recovery key |
| O-PHASE3A | Detailed engineering review of LMK-ROTATION-PLAN before Phase 3A starts | Before Phase 3A | PHASE-03-PLAN §1 |
| O-KEY-CER | Production signing-key ceremony: date, offline machine, custody location, passphrase holders, backup location (deferred, O-KEY-DEFER) | Commercial-release preparation | SIGNING-KEY-CUSTODY §4. Two sealed backups in separate places |
| O-PROD-ANCHOR | Enrolling the production public key in `Config/trust/Production.json` | After O-KEY-CER | Separate reviewed commit |
| O-DARKLOGO | A product logo variant for dark surfaces (optional) | Any time | Supply it, or keep the current app icon + text treatment |
| O-06 | Backup passphrase policy and the restore UI | Phase 6 | Unchanged from Phase 1 |
| O-07, O-08 | Student data rules, year closure | Phase 3B | PHASE-03-PLAN |
| D-06 | PDF engine for Legacy | Before Phase 6 | Unchanged |
| N-03 | Windows 7 SP1, 8.1 and 10 test machines | Before release | Run the compatibility kit |
