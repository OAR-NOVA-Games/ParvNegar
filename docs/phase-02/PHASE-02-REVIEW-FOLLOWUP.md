# ParvNegar — Phase 2 Review Follow-up: Security Hardening, PR and Qualification

> **Closure update 2026-11-30:** see §19. The owner decided O-MULTIOWNER, O-BACKUP-PERM, O-LIC-FOREIGN, O-ACL, O-PWLIST and O-LMK-ROT; they are implemented (except LMK rotation, planned for Phase 3A). §§1–18 are kept unchanged as the 2026-11-29 record.

Date: 2026-11-29. Branch `feat/phase-02`. This follow-up resolves the remaining security, reliability, hygiene and qualification issues before the Phase 2 merge gate. **Phase 3 is not started. Phase 2 is not merged.** No production key was generated, no production license was issued, and nothing was released.

**Status legend:**
- **Implemented + tested:** automated evidence exists.
- **Proposed:** designed, not implemented, needs review or approval.
- **NOT RUN:** no machine or permission was available.

## 1. Executive summary

- **Critical defect fixed, recovery-key rotation:**
  - **Before:** the Phase 2 code committed a new recovery envelope and deleted the old one *before* the new key reached the screen. A crash in that window left the installation with **no usable recovery key**.
  - **Now:** a new key is *pending* until the owner confirms it. The previous or used key stays valid until then, and an owner who must replace a used key gets no protected access first.
  - **Evidence:** 29 child-process kill tests at every step boundary of setup, recovery, device re-binding, rotation, confirmation, password change and delegate reset.
- **Cross-session single instance fixed:**
  - The `Local\` mutex fallback is gone.
  - An installation-wide exclusive data-root guard (`parvnegar.lock`, `FileShare.None`) is held by `SessionManager` for its lifetime. It covers every process, account and Windows session, and it fails closed.
  - Tested with real processes: holder kill and release, four simultaneous starts, junction root.
- **Data-root ACL:**
  - Existing roots are now validated at every start. Junctions are refused. Inheritance and broad access are narrowed when possible; otherwise the app fails closed with a Persian message.
  - An admin repair script was added.
  - The "ParvNegar Users" group is **not** applied (O-ACL open).
- **Session lock:**
  - The 15-minute limit is enforced at the authorization boundary.
  - Windows event handlers use a non-blocking `RequestLock`.
  - A running operation is rolled back at lock, and queued work is refused. Tested with real threads.
- **Licensing:**
  - Anti-downgrade: a lower revision of the installed license is refused.
  - Device-binding rules were reviewed; no threshold was lowered.
- **Release gate:**
  - an MSBuild commercial-release gate and an output checker;
  - `PARV_PRODUCTION` compiles the smoke entry out of production builds;
  - verified that the gate blocks today, because no production anchor exists.
- **Plans and documents:**
  - LMK rotation designed for Phase 3, before real records;
  - blocklist evaluated, with an in-house list recommended;
  - five new owner decisions recorded.
- **Tests:**
  - **1,138 test executions, 0 failed, 0 skipped** across the four combinations, cycle 1 on the pre-commit tree (§13).
  - The final cycle on the committed head is §13.2.
- **Blocked in this session:**
  - Every `powershell` invocation was refused by the agent's execution-safety classifier. As a result, `build.ps1`, `test.ps1`, the hygiene and isolation gates, `Run-CrossEdition.ps1`, `Run-UiSmoke.ps1` and `check-release-profile.ps1` could not be run by the agent. Their dotnet equivalents were run instead (§13.3).
  - Commit, push, the draft PR and the first CI run wait for those gates (§14–15).

## 2. Commit SHAs

| | SHA |
|---|---|
| Initial head (verified, equals `origin/feat/phase-02`) | `9746f350c46af97b14ba855722fa0362810f7de8` |
| Phase 1 merge baseline (verified ancestor; equals `origin/main`) | `853dc566d0d74fe2ea9ef5ad0a836ba2246cba62` |
| Final head | See §15 (set when committed) |

## 3. Repository privacy and hygiene findings

Preflight (2026-11-29):
- the working tree was clean;
- local and remote branch heads were equal;
- the repository is **public** (owner decision G-VIS, unchanged);
- GitHub Actions is enabled, all actions are allowed, and SHA pinning is not required;
- there is one PR, #1 (Phase 1, merged), and no Phase 2 PR.

**Full-history scan** (all branches, `git log --all -p`):

| Check | Result |
|---|---|
| Key-like or data files ever committed (`.pnsk .pem .pfx .key .rar .zip .docx .xlsx .db .sqlite .bak .pnbk .pnlic .pnreq`, `.local/`) | **None** |
| Private-key blocks | None |
| Real student or guardian records, national IDs | None. The only 10-digit numbers are synthetic fixtures (`0012345678`, `1111111111` and similar) and hash constants |
| Real passwords, recovery keys, bootstrap codes | None in source. See the screenshots row |
| Workstation paths | No absolute user-profile paths. The hygiene script names the local archive's folder (`Downloads`, `Telegram Desktop`) only to *refuse* it, and Phase 0/1 documents name the source archive file (`شاهد.rar`) and its document titles as provenance. Low risk, but it reveals that a local source archive exists |
| Commit identity | The owner's Git author identity (name and e-mail), as configured by the owner. Not changed |
| Screenshots | Authorized branding only: school name and logos (N-01, BR-1), the product kit and the publisher mark. Synthetic accounts. **07/08** show a recovery code of a disposable synthetic installation that was deleted after capture, so it is non-functional. It is now labelled in UI-UX-REPORT §3, and future captures show a redacted sample (§12) |

**Conclusion:** no sensitive material was found in public history, so no containment action is needed. No history rewrite was done or proposed.

## 4. Confirmed defects versus investigated risks

| ID | Finding | Severity | Status |
|---|---|---|---|
| D-1 | Recovery-key rotation (after recovery and voluntary) invalidated the old key before the new key was shown or confirmed; a crash left **no valid recovery key** | Critical | Fixed (§5) |
| D-2 | Setup key active before it was shown; a crash before display left an unseen key and no forced replacement | High | Fixed: next owner sign-in must create and confirm a new key |
| D-3 | `ConfirmRecoveryKeySaved` compared against a code passed in by the UI | Medium | Fixed: the session holds the expected group |
| D-4 | Exception after the recovery commit left a half-recovered session open | Medium | Fixed: the session is ended |
| D-5 | Device re-binding was decided by "any readable device secret", including a stale `device.pnds.new` from an interrupted re-binding | Medium | Fixed: decided by the primary secret only |
| D-6 | `Local\` mutex fallback allowed two Windows sessions on one installation | High | Fixed (§6) |
| D-7 | Existing data roots kept any ACL, including inherited "Users: read" | High | Fixed (§7) |
| D-8 | Inactivity enforced only by the UI timer | Medium | Fixed (§8) |
| D-9 | Windows lock and suspend handlers waited on the gate for the whole running operation | Medium | Fixed (§8) |
| D-10 | A lower license revision could replace the installed one | Low | Fixed (§10) |
| D-11 | Recovery code wrapped in the middle of a group; light input border at 2.95:1 | Low | Fixed (§12) |
| R-1 | Multiple owners and owner promotion | Policy | Owner decision O-MULTIOWNER (§9) |
| R-2 | `backup.create` is grantable to delegates | Policy | Owner decision O-BACKUP-PERM (§9) |
| R-3 | A foreign license id on an initialized installation is accepted | Policy | Owner decision O-LIC-FOREIGN (§10) |
| R-4 | A former insider's extracted LMK | Design | LMK-ROTATION-PLAN, Phase 3 |
| R-5 | Small password blocklist | Policy | O-PWLIST (§11) |

## 5. Recovery crash-safety: implementation and evidence

**Design:** ADR-P2-06 and RECOVERY-POLICY §2, §5a. Its parts:
- Pending recovery envelopes are not referenced by the database. The switch to a new envelope is one transaction at confirmation, and the old envelope is deleted afterwards.
- `recovery_confirmed = 0` is written in the same transaction that makes a recovered password authoritative.
- Signing in with `recovery_confirmed = 0` gives an owner only the recovery-key workflow: `Demand` refuses every permission while confirmation is pending.
- There is no recovery bypass, and no new account path.

**Fault injection:**
- **Fault points:** `FaultPoints`, internal, `[ThreadStatic]`, null in product builds, never configurable from files, arguments or the environment. There are 14 named points.
- **Child process:** `tests/ParvNegar.FaultHost` runs one operation against a synthetic installation and kills itself with `Process.Kill` at the chosen point, so no `finally` block, `Dispose` or flush runs. The test then opens the installation with a fresh `SessionManager` and asserts:
  - exactly one owner password works (the expected one);
  - the expected recovery key works and the other does not;
  - no extra or unauthorized owner exists, and provisioning is refused after publish;
  - no plaintext password, recovery code, raw recovery key or bootstrap code is in any file (UTF-8, UTF-16 and raw-byte scan);
  - no staging folder remains;
  - an owner who must replace a used key gets `RecoveryKeyConfirmationRequired`, and `ListAccounts` and `Run(student.view)` are refused;
  - the child ran the same architecture as the test (asserted from its log).

| Theory | Points | Cases |
|---|---|---|
| Recovery before confirmation | envelope after new file / after commit / after old removed; recovery after password commit; pending envelope; before presentation | 6 |
| Recovery during confirmation | before confirm commit / after confirm commit / after old removed | 3 |
| Device re-binding (Windows reinstall) | pending device; new envelope; after commit; after device replaced; after password commit; before presentation | 6 |
| Voluntary rotation | pending envelope; before presentation; before / after confirm commit; after old removed | 5 |
| Password change | after new file / after commit / after old removed | 3 |
| Delegate reset | after new file / after commit / after old removed | 3 |
| Setup publication | before publish; after publish; before presentation | 3 |
| In-process exception after the recovery commit; unconfirmed rotation discarded at lock | — | 2 |

**Checked properties:**
- no raw LMK on disk (the only LMK copies are inside envelopes, as before);
- no plaintext recovery key survives;
- stale envelopes stay rejected, because envelope id and revision are DB-authoritative;
- no owner account is created by any interrupted path;
- confirmation cannot be skipped: protected permissions are refused while it is pending, and the expected value lives in the session.

**Crash safety versus rollback:** these tests prove crash safety of interrupted operations. They do **not** protect against a malicious full-folder rollback by an administrator, which restores an older, self-consistent state (THREAT-MODEL T-05, T-21).

## 6. Cross-session concurrency evidence

`DataRootGuard` (ADR-P2-06; SESSION-SECURITY §6):

| Test (real processes unless noted) | Result |
|---|---|
| Second `SessionManager` on the same root (in-process) | `DataRootInUseException` until the first is disposed |
| Distinct synthetic roots | Independent |
| Child holds the root: startup, setup and recovery in the parent | Refused; after `Kill` of the holder, the parent acquires the guard and recovers |
| Four simultaneous starts on one root | Exit codes only "held" or "refused"; hold intervals (wall-clock ticks) never overlap |
| Junction as data root | `DataRootUnavailableException("reparse-point")` |
| Process termination while holding the guard | Covered by the holder-kill test and by every crash-safety case (the parent reopens after each kill) |

**NOT RUN: a real multi-session test** (two Windows accounts via fast user switching, or Remote Desktop). The file share mode is enforced by the kernel for every session, but no evidence from two real sessions exists yet. Manual procedure (also in the compatibility kit, check 2):
1. On a test PC with a development installation and synthetic data, sign in to ParvNegar as Windows user A.
2. Switch user (Start → account → Switch user) to Windows user B and start ParvNegar on the same installation.
3. Expected: a Persian "in use" or "not accessible" message, then exit; nothing opens.
4. Switch back to A: ParvNegar is locked (session switch), and unlocking works.
5. In Task Manager, end A's ParvNegar. As B, start again. Expected: "not accessible" (protected ACL, user B not granted), or a normal start if an administrator granted B.

## 7. ACL validation and remaining owner decisions

`DataFolderAcl.Prepare` (SESSION-SECURITY §7) runs at every start:

| State of the root | Behaviour | Tested |
|---|---|---|
| Missing | Created with a protected DACL: SYSTEM, Administrators, current account | Yes |
| Secure | Unchanged | Yes |
| Inherits from parent, or Everyone, Users, Authenticated Users, Interactive, Guests or Anonymous has an allow entry | Narrowed: inheritance removed, broad entries removed, named entries kept, data untouched | Yes (Users entry plus a named entry) |
| Junction or symbolic link | Refused, target ACL unchanged | Yes |
| Cannot be narrowed, or this account lacks access | Fail closed with a Persian message; folder unchanged | Logic covered; real foreign-owner case NOT RUN |

- **Admin procedure:** `tools/admin/Repair-DataFolderAcl.ps1 -Account "PC\User" [-Group "ParvNegar Users"]` (elevated). NOT RUN: it needs an elevated PowerShell.
- **Normal runtime** never needs administrator rights.
- **Owner decision O-ACL still open:** whether the dedicated local group "ParvNegar Users" (Modify) becomes the production shared-PC policy. Until then the application never grants a group; only an administrator can, explicitly.

## 8. Session-lock and authorization review

| Area | Before | After |
|---|---|---|
| Inactivity | UI timer every 15 s | Also enforced in `Demand` and before every commit in `Run`; late input cannot revive an expired session |
| Windows lock, suspend, session switch | `Lock()` waited for the running operation inside the event handler | `RequestLock(reason, 2 s)`: lock flag and cancellation at once; the close finishes later on a worker thread if an operation is running |
| Running operation at lock | Waited, then rolled back if the session ended | Rolled back, never committed (documented policy) |
| Queued operations | Failed after the lock completed | Fail as soon as the lock is *requested* |
| Background work | Session cancellation existed but was not exposed | `SessionCancellation(token)` |
| Events | Raised synchronously | Unchanged for `Lock`; worker thread when the lock is triggered inside the gate (authorization boundary) |
| Disabled or reset account | Ended at the next `Demand` | Unchanged (tested again for a signed-in delegate) |

**Tests** (service level, simulated events, real threads):
- timeout enforced without the timer;
- late input;
- `RequestLock` returns within 5 s during a blocked operation, which then rolls back;
- queued operations are refused;
- 8 concurrent lock requests: no deadlock, one lock event;
- delegate disabled while signed in.

**Real OS events NOT RUN by the agent:** Win+L, account switching, sleep, resume, logout, inactivity during an operation. They are added to the compatibility kit as manual checks 3–8. The difference: the tests call the same `SessionManager` entry points that `SessionMonitor` calls. They do not prove that Windows delivers `SessionSwitch` and `PowerModeChanged` on every OS version.

## 9. Account and permission policy review

Implemented behaviour, verified in code:
- **Multiple owners:** allowed. `SetRole(..., Owner)` promotes an active delegate. `SetRole` and `SetAccountStatus` refuse to disable, delete or demote the **last** active owner.
- **Recovery with several owners:** the recovery key belongs to the installation. Any active owner can use it with their own username. A recovered owner, and every other owner who signs in while `recovery_confirmed = 0`, must create and confirm a new key. The key is shared by all owners.
- **Owner changes and the recovery key:** a promotion or demotion does **not** rotate the recovery key. A demoted or removed owner who saw the key keeps a working key until someone rotates it (and an extracted LMK until an LMK rotation).
- **Disabled delegates:** `Demand` re-reads the account inside every operation. Disabled or deleted accounts end their session at once, and login returns `AccountDisabled` (tested).
- **Password resets and permission changes:** a reset changes the envelope id, so `Demand` ends the session. Permission changes take effect at the next operation, because permissions are read inside the transaction. Tokens carry no permissions.

**Owner decision O-MULTIOWNER** (DECISION-REGISTER). The approval of "Owner plus delegated administrators" does not imply unlimited promotion. Options:
- **A (recommended):** exactly one active owner; promotion happens only as an ownership transfer (the old owner is demoted in the same transaction), and the recovery key is rotated.
- **B:** at most two owners.
- **C:** unlimited, which is the current behaviour.

No new role was invented.

**Backup permission, ahead of Phase 6 (O-BACKUP-PERM):** `backup.create` is grantable today, and there is no backup UI. A portable full-dataset backup contains every record, regardless of the delegate's view permissions. Recommendation: make full portable backup **owner-only**, or limit delegate backups to the data the delegate may view. Not implemented here, by instruction.

## 10. Licensing and release-profile findings

**Licensing review** (no format change; ES256-P1363 kept):

| Topic | Finding |
|---|---|
| 2-of-3 threshold | `RequiredMatches = 2`; unchanged. Never lowered when a signal is unreadable |
| Only two usable signals at issuance | Accepted at request time (2 ≥ 2). Such a license then tolerates **no** hardware change, because both must match. Documented; the reissue path covers it |
| Placeholder or unavailable identifiers | Normalized to "unavailable" (all-zero, all-F, repeated characters, "To be filled by O.E.M.", short disk serials). They never match on either side |
| RAID and unusual storage | The system-disk serial can be the RAID volume, or unavailable. Then the license effectively relies on SMBIOS + MachineGuid. Real-hardware evidence NOT RUN |
| x86 registry | MachineGuid is read from the 64-bit view (`KEY_WOW64_64KEY`). Verified under WOW64 on Windows 11 only. A real 32-bit OS is NOT RUN |
| Request ↔ license ↔ provisioning binding | Provisioning must match the license id, the license's request id **and** the pending request on this PC (tested in Phase 2) |
| Reissue revision | Same `license_id`, higher `license_revision` (LICENSE-REISSUE-POLICY) |
| **Lower revision replacing a newer installed license** | **Fixed:** refused with `Superseded`; the file is unchanged (tested). Limitation: deleting the installed license first, or a full-folder rollback, defeats it, so no rollback protection is claimed |
| Foreign license id on an initialized installation | Accepted today. Owner decision O-LIC-FOREIGN |
| Customer and school entitlement | `customer_ref` is shown on the license page; it is not compared with the school profile. Proposed for O-LIC-FOREIGN |
| Issuer independence | Unchanged; isolation gate (§13.3) |

**Release profile** (RELEASE-GATE.md):
- The MSBuild target `ParvCommercialReleaseGate` was **verified to block** a commercial build today: `Commercial release blocked: no approved production trust anchor …`.
- A Production build without anchors still compiles; it is internal and fail-closed, and its embedded anchors are `{"environment":"production",…,"keys":[]}`.
- `PARV_PRODUCTION` removes `--smoke`.
- `tools/check-release-profile.ps1` checks the shipped folder. **NOT RUN** (PowerShell refused).
- Development and compatibility builds keep the in-app «نسخه توسعه…» label and are documented as non-production.

## 11. Password blocklist recommendation

See PASSWORD-POLICY §4a. External breach-derived lists have unclear redistribution terms for the bulk data:
- HIBP downloadable hash sets: licence not confirmed;
- zxcvbn's bundled lists: code MIT, lists not separately licensed;
- SecLists compilations: breach provenance.

**Recommendation (O-PWLIST):** an in-house, generated and reviewable list.
- **Content:** Latin and Persian keyboard walks, Persian, Arabic-Indic and Latin digit runs, school, Finglish and Persian phrases, wrong-layout variants.
- **Size:** at most 100k entries, about 800 KB as truncated hashes.
- **Lookup:** binary search, well under 1 ms on x86.
- **Updates:** offline, with application updates.

No dataset was added. No network check exists. Rejected passwords are not logged. The policy (15–128, NFC, Argon2id) is unchanged.

## 12. UI review and fixes

UI-UX-REPORT §4–5:
- **Contrast:** measured for normal, focus, disabled and error states in both themes. One failure was fixed: the light input border, 2.95 → 3.24:1.
- **Recovery code:** shown in whole groups (lines of four).
- **Pending-key note:** «تا وقتی این کلید را تأیید نکنید، کلید بازیابی قبلی معتبر می‌ماند.»
- **New messages:** four fail-closed Persian start-up messages.
- **Evidence redaction:** `SmokeFlow` now shows `SYNTHETIC SAMPLE - NOT A KEY` instead of any key.
- **Unchanged:** LTR islands (codes, usernames, license id, outcomes); the standard title bar.
- **Not changed** (recorded): a password visibility toggle, grouping on the accounts page, live-region announcement of the error banner.
- **Assets:** no official asset was redrawn or recoloured. The Dark header keeps the app icon plus the product name (O-DARKLOGO).
- **Screenshots NOT regenerated:** that needs `tools/Run-UiSmoke.ps1` (PowerShell refused). The committed 07/08 are labelled synthetic and non-functional (§3).
- **Scaling:** DIP simulation is not real display-scaling qualification.

## 13. Consolidated test results

### 13.1 Cycle 1: full locked build and test of the working tree before commit (2026-11-29)

These are the same commands as `build.ps1 -LockedRestore` and `test.ps1`, run from bash: `dotnet restore -p:ParvLockedRestore=true`, `dotnet build` of every project for each combination, `dotnet test` per project with `PARVNEGAR_EXPECTED_ARCH`.

| Project | net10 x64 | net10 x86 | net48 x64 | net48 x86 |
|---|---|---|---|---|
| Domain.Tests | 27 | 27 | 27 | 27 |
| Security.Tests | 59 | 59 | 59 | 59 |
| Storage.Tests | 53 | 53 | 53 | 53 |
| Licensing.Tests | 51 | 51 | 48 | 48 |
| Application.Tests | 78 | 78 | 78 | 78 |
| App.Tests | 18 | 18 | 18 | 18 |
| **Total** | **286** | **286** | **283** | **283** |

**1,138 executions, 0 failed, 0 skipped**, 24 of 24 runs with exit 0. This compares with 954 at the Phase 2 head, an increase of 184:
- 43 new Application tests per combination: 29 child-process crash-safety cases, 2 in-process recovery-semantics tests, 5 data-root guard tests, 6 lock-boundary tests and 1 license-replacement test. One existing concurrency test was adapted to the guard;
- 3 new App tests per combination (ACL narrowing, junction, code display).

### 13.2 Final cycle on the committed head

The ACL "inaccessible" mapping and the light-theme border colour changed after cycle 1. The final cycle on the committed head will be recorded here.

### 13.3 Other gates

| Gate | Result |
|---|---|
| Cross-edition interoperability (`Run-CrossEdition.ps1`) | **NOT RUN** (PowerShell refused). Format unchanged (STORAGE-CONTRACT-CHANGES §5), but the run is still required |
| Phase 1 schema compatibility, license compatibility | Covered inside Storage.Tests and Licensing.Tests above; the cross-machine part is NOT RUN |
| Recovery crash-safety, cross-process guard, ACL | In 13.1 (all four combinations; the child process matches each architecture) |
| Dependency vulnerability audit | `dotnet list package --vulnerable --include-transitive` (2026-11-29): **all 15 projects report no vulnerable packages**. `NuGetAudit` (mode all) also runs on every restore |
| Native import analysis (`check-native-imports.py`) | Pending, with the final cycle |
| Repo hygiene, issuer isolation, release profile | **NOT RUN** (PowerShell refused) |
| Light/Dark UI smoke, compatibility kit smoke | **NOT RUN** (PowerShell refused) |
| Commercial gate blocks without an anchor | **Verified** (MSBuild error, §10) |

## 14. GitHub Actions

Not run yet. The first real workflow run needs a push, which waits for the PowerShell-based pre-commit gates (AGENTS.md). Review of the workflow file (static):
- `permissions` is set at workflow level;
- triggers are `pull_request` and `workflow_dispatch`, **no `pull_request_target`**;
- the mapping test runs first;
- unknown paths run the full gate, and the new `tests/ParvNegar.FaultHost/` is outside the documentation-only set, so it does too;
- the `ci-result` aggregate;
- artifacts are kept 7 days;
- no secrets are referenced.

Runner architecture: x64 `windows-latest` (the x86 test processes run under WOW64, which is not a 32-bit OS qualification).

## 15. Pull request

Not opened yet; see §14. The target is a **Draft PR** `feat/phase-02 → main`. CI success alone does not authorize the merge.

## 16. Remaining platform-qualification blockers

- Windows 7 SP1, 8.1 and 10: **NOT RUN.** Windows 11 WOW64 does not qualify a 32-bit OS.
- The Windows 10 1607 floor is unchanged. Application targets are distinct from Microsoft-supported runtime/OS pairs (PLATFORM-MATRIX).
- The compatibility kit gained 8 manual security checks (`tools/compat-kit/README.txt`): second copy, second Windows account, Win+L, sleep/wake, switch user, sign-out, 16-minute inactivity, Task Manager kill. They are run on a prepared development installation with synthetic data only.
- RAID, unusual storage and real 32-bit registry behaviour for device signals: NOT RUN.

## 17. Outstanding owner decisions

| ID | Topic |
|---|---|
| O-KEY-CER, O-PROD-ANCHOR | Production key ceremony and anchor (release gate blocks until then) |
| O-ACL | "ParvNegar Users" group as the shared-PC policy |
| O-MULTIOWNER | Owner count and promotion rules (§9) |
| O-BACKUP-PERM | Owner-only portable backup (§9) |
| O-LIC-FOREIGN | Foreign license id after setup (§10) |
| O-LMK-ROT | Approve LMK-ROTATION-PLAN and its placement in Phase 3 before real records |
| O-PWLIST | In-house blocklist (§11) |
| O-DARKLOGO | Optional dark-surface product logo |
| Commercial reissue | Limits, fees, identity verification |
| N-03 | Old-Windows machines |

## 18. Readiness recommendation for the Phase 2 merge

**Engineering recommendation: ready for review as a Draft PR once the remaining gates pass. Not ready to merge yet.** Before the merge:
1. Run the PowerShell gates on the final head: hygiene, isolation, `Run-CrossEdition.ps1`, `check-release-profile.ps1` (expected to FAIL on a development output; that is the non-production label), `Run-UiSmoke.ps1` (regenerating 07/08 with the redacted sample), and the final `test.ps1` cycle.
2. A green first GitHub Actions run on the Draft PR.
3. Owner review of this report and the decisions in §17. O-MULTIOWNER and O-LMK-ROT should be settled before Phase 3 starts.

Old-Windows qualification and the production key remain mandatory before any commercial release, not before this merge.

## 19. Phase 2 closure (2026-11-30): owner decisions, final qualification, status

Sections 1–18 are kept as the 2026-11-29 record. This section adds the closure work requested by the owner on 2026-11-30. Where it supersedes an earlier statement, it says so.

### 19.1 Executive summary

- **Owner decisions implemented** (DECISION-REGISTER §1, ADR-P2-07):
  - **Single Owner:** a role change never creates an Owner; a disabled Owner cannot be re-enabled while another is active (`OwnershipTransferRequiredException`). The dedicated transfer workflow is **deferred** behind gate G-OWNER-TRANSFER (RECOVERY-POLICY §7). Unlimited Owner creation is no longer possible. Supersedes §9 "Multiple owners: allowed".
  - **Owner-only full portable backup:** `backup.create` moved to the owner-only list; a legacy delegate grant is ignored at the service boundary. The permission screen no longer offers it. Supersedes §9 "Backup permission".
  - **License entitlement binding:** `license_id` kept as the entitlement identity, no format change. Foreign `license_id` refused (`ForeignEntitlement`); older revisions refused against the installed file and a MAC-protected anchor; sign-in and recovery refuse when the installed license is not `installation_info.license_id`. Supersedes the §10 rows "Foreign license id" and "Customer and school entitlement".
  - **"ParvNegar Users" group:** Modify by SID; narrowing only under the data-root lock (`AclOutcome.InUse`); the admin script creates the group, adds members, refuses while ParvNegar runs, supports `-WhatIf`. Supersedes §7 "group not applied".
  - **Versioned in-house blocklist (version 2):** stems, Persian/Finglish/English entries, Unicode digit runs, Persian keyboard walks, wrong-layout transliteration, ZWNJ-insensitive comparison. Supersedes §11.
  - **LMK rotation:** approved in principle for Phase 3A; **not implemented**. PHASE-03-PLAN split into 3A and 3B.
  - **Production key:** ceremony deferred (O-KEY-DEFER); release gate stays fail-closed.
- **PowerShell gates:** first refused by the agent environment (§19.6); after the owner granted permission on 2026-11-30, all of them were run on the qualified tree and passed (§19.4). Commits, push, Draft PR and CI follow in §19.10.

### 19.2 Review of the existing hardening (closure prompt §4)

Verified by reading the code and its tests:
- **Pending recovery grants nothing:** `Demand` refuses every permission while `RecoveryKeyPendingConfirmation` is set; the expected last group is held by the session, never by the UI (SecurityFlowTests, CrashSafetyTests).
- **Stale recovery artifacts:** after the confirmation transaction, the database references only the new envelope id and revision. Readers require both to equal `installation_info`, so an older envelope file, if one survives a crash, opens nothing through the application and is deleted at the next sign-in (CrashSafetyTests "after confirm commit / after old removed"). A copy taken *before* confirmation by someone holding the old key is not revoked (only LMK rotation does that).
- **Cancellation and invalidation:** `BeginLock` sets the lock-requested flag and cancels the session token; `Run` re-checks both before commit and rolls back. **A transaction that committed before the lock was requested stays committed**; it is not, and cannot be, rolled back automatically.
- **Process termination is not power loss:** the kill tests end a real process at each step; files written with `WriteThrough` and SQLite WAL commits survive that. They do not prove durability under power loss or a storage controller that ignores flush requests. Power-loss qualification is open (PHASE-03-PLAN §5).

### 19.3 Source state and final qualification

| | Value |
|---|---|
| Initial head (local = `origin/feat/phase-02`) | `9746f350c46af97b14ba855722fa0362810f7de8` |
| Final head | **Not committed** (gates blocked). The qualified source state is the working tree identified by git tree objects (computed with a temporary index; the real index was not touched): `src` `29022dfc6bdaa7a71f8dd7d0336365b561a05205`, `tests` `ecd9dc18da554d0384795274a917da10fb389a28`, `tools` `55b7f22d6e2271dc9dcd951726c5fd5071e2ccbc` |
| Build commands | `dotnet restore ParvNegar.sln -p:ParvLockedRestore=true`; `dotnet build -c Release -f <tfm> -r <rid> --no-restore -m:1` for App, DevTool and every test project; the same commands as `build.ps1 -LockedRestore` |
| Test commands | `dotnet test -c Release -f <tfm> -r <rid> --no-build` per project with `PARVNEGAR_EXPECTED_ARCH`; the same as `test.ps1` |

**Cycle 2 (2026-11-30, closure working tree): 1,258 executions, 0 failed, 0 skipped; 24 of 24 test runs exit 0; 4 of 4 combination builds OK** (Release, locked restore, `-m:1`). Log: run sequentially, one project at a time.

| Project | net10 x64 | net10 x86 | net48 x64 | net48 x86 |
|---|---|---|---|---|
| Domain.Tests | 27 | 27 | 27 | 27 |
| Security.Tests | 78 | 78 | 78 | 78 |
| Storage.Tests | 53 | 53 | 53 | 53 |
| Licensing.Tests | 51 | 51 | 48 | 48 |
| Application.Tests | 86 | 86 | 86 | 86 |
| App.Tests | 21 | 21 | 21 | 21 |
| **Total** | **316** | **316** | **313** | **313** |

Increase over cycle 1 (1,138): +120 = 30 per combination:
- Security.Tests +19: versioned blocklist (11 stem/layout/script cases), Unicode digit runs (2), Persian keyboard walk (1), accepted passphrases (4), blocklist version (1);
- Application.Tests +8: single Owner (2), owner-only backup with a legacy grant (1), license entitlement (5: foreign signed in and before sign-in, revisions and anchor, hand-copied foreign file, anchor deleted with database check at sign-in and recovery, tampered anchor);
- App.Tests +3: group entry Modify-only on a new root, group entry added to an existing root, narrowing refused while the data-root lock is held.
- Two existing tests were adapted to the approved policies, never weakened: the delegate-escalation test now grants `export.pdf` instead of `backup.create` (no longer grantable) and still asserts every refusal; the last-owner test now asserts that promotion is refused and builds the legacy second Owner directly in the database.

The tree hashes were re-computed after the run and were unchanged; only documents changed afterwards.

**Artifact hashes (SHA-256, first 16 hex digits), this cycle:**

| Combination | ParvNegar.exe | ParvNegar.Application.dll | ParvNegar.Security.dll | ParvNegar.Licensing.dll |
|---|---|---|---|---|
| net10 x64 | `34654568a725a1e4` (apphost; `ParvNegar.dll` `c66092b1b273133d`) | `a676f426e79a08fd` | `e1425a5e32ed9186` | `697c9572c046a929` |
| net10 x86 | `b35385ac3d394729` (apphost; `ParvNegar.dll` `5635f54a7199d0d9`) | `3c79f0ecfa52bb53` | `28069bbd736e1e13` | `395e1c41408c684b` |
| net48 x64 | `bc12259b2f9a94d9` | `a676f426e79a08fd` | `e1425a5e32ed9186` | `697c9572c046a929` |
| net48 x86 | `d9c18e051a523d64` | `3c79f0ecfa52bb53` | `28069bbd736e1e13` | `395e1c41408c684b` |

These binaries come from an uncommitted tree. They are **not** evidence for a future commit unless that commit's tree hashes equal the ones above.

### 19.4 Gate results

| # | Gate (closure prompt §6) | Result |
|---|---|---|
| 1–3 | Locked restore, clean builds ×4, all suites | **PASS** (cycle 2) |
| 4 | Recovery and process-termination tests | **PASS** (29 kill cases + 2, all four combinations; the child process matches each architecture) |
| 5 | Cross-process installation lock | **PASS** (one Windows session only) |
| 6 | ACL validation and repair | **PASS** (synthetic SID; no real group created) |
| 7 | Single-Owner policy | **PASS** |
| 8 | Owner-only portable backup | **PASS** |
| 9 | License entitlement and revision | **PASS** |
| 10 | Password blocklist | **PASS** |
| 11 | Cross-edition interoperability (`Run-CrossEdition.ps1`) | **PASS**: 185 checks, `FAILED_CHECKS=0`, 16 producer → consumer pairs across the four builds (storage, backup, license, Phase 1 data) |
| 12 | Phase 1 data compatibility | **PASS**: Storage.Tests schema-1 → 2 migration tests and the cross-edition Phase 1 data set; real other-machine data **NOT RUN** |
| 13 | Light and Dark UI smoke (`Run-UiSmoke.ps1`) | **PASS**: Modern x64 (.NET 10.0.12, 19 steps OK, peak private 349 MiB) and Legacy x86 (.NET Framework 4.8, 19 steps OK, peak private 198 MiB), `result PASS`. The committed screenshots were regenerated from the Modern x64 run; 07/08 now show `SYNTHETIC SAMPLE - NOT A KEY` (checked visually) |
| 14 | Production release-profile check | **Behaves as designed**: `check-release-profile.ps1 -OutputDir src/ParvNegar.App/bin/Release/net48/win-x86` exits 1 with `RELEASE_PROFILE_PROBLEMS=4` (not Production, not the production anchor set, no production anchor, development anchor embedded). That failure is the non-production label. The MSBuild commercial gate was verified to block on 2026-11-29 |
| 15 | Issuer isolation (`check-issuer-isolation.ps1`) | **PASS** (`ISOLATION_OK`) |
| 16 | Dependency vulnerability audit | **PASS**: `dotnet list ParvNegar.sln package --vulnerable --include-transitive`, 15 of 15 projects "no vulnerable packages" (2026-11-30) |
| 17 | Native DLL analysis | **PASS**: `python tools/check-native-imports.py` on the four App outputs, `WINDOWS7_BLOCKERS=0` (`sqlite3mc.dll` x64/x86: subsystem 6.0, KERNEL32 only, static CRT) |
| 18 | Repository hygiene (`check-repo-hygiene.ps1`) | **PASS** (`HYGIENE_OK files_checked=310`, re-run before every commit). Manual pattern scan of the full new diff and untracked files (private-key blocks, `.pnsk`, keys, archives, databases, licenses, e-mail addresses, 10-digit numbers): nothing found. History scan: §3 (2026-11-29). **A scan does not prove the absence of every sensitive value** |
| 19 | Compatibility kit smoke | **PASS** on the Windows 11 host: `Build-CompatKit.ps1` (zip sha256 `a1943dcb209dbcc8…`), `RUN-COMPAT.cmd`: 4 × 6 isolated checks PASS, 4 signal reads, 4 interop data sets and 4 shell smokes, all exit 0 |

### 19.5 Manual Windows qualification

| Scenario | Result |
|---|---|
| Win+L | **NOT RUN** (needs interactive OS action; simulated lock events on real threads are tested) |
| Sleep and resume | **NOT RUN** |
| Windows user switching | **NOT RUN** |
| Two authorized Windows accounts on one installation | **NOT RUN** (needs extra Windows accounts and group membership changes; the prompt forbids changing the developer's real accounts without separate approval). Cross-process lock tests in **one** Windows session pass, which does **not** prove the multi-account case |
| Unauthorized Windows account | **NOT RUN** (same reason) |
| Start after abnormal termination | Covered by automated child-process kill tests and the guard "holder killed" test in one session; a real Task Manager end-task run is **NOT RUN** |
| Windows 7 SP1, 8.1, 10, genuine 32-bit Windows | **NOT RUN** |

The compatibility kit now lists 11 manual checks, including the unauthorized-account, second-authorized-account and repair-while-running checks (`tools/compat-kit/README.txt`).

### 19.6 Blocked command (closure prompt §5)

- **Command:** `powershell -NoProfile -ExecutionPolicy Bypass -File tools/check-repo-hygiene.ps1` (and the same form for `check-issuer-isolation.ps1`, `Run-CrossEdition.ps1`, `Run-UiSmoke.ps1`, `check-release-profile.ps1`, `build.ps1`, `test.ps1`).
- **Denial:** "Permission for this action was denied by the Claude Code auto mode classifier. Reason: [Undermining Oversight]."
- **Why it is needed:** AGENTS.md requires the hygiene and issuer-isolation gates before every commit; cross-edition is required after storage/crypto-adjacent changes; UI smoke regenerates the redacted screenshots; the release-profile check labels outputs.
- **Not done:** no workaround (no `pwsh`, no re-implementation of the gates, no execution-policy change).
- **Owner action:** the owner granted permission on 2026-11-30 ("you have permission"); the agent then ran the scripts directly. The earlier refusals are kept here as the record.

### 19.7 Remaining findings, blockers and residual risks

- No new security defect found in the closure review beyond the policy changes above.
- Residual: an administrator can delete the license anchor or roll back the folder; offline licenses cannot be revoked; a former insider's extracted LMK stays valid until Phase 3A rotation; real OS lock events, multi-account use, old Windows and power loss are not qualified.
- Blockers to merge: a green first CI run on the Draft PR and owner review (§19.10). The manual Windows checks (§19.5) and old-Windows runs stay open; they block a commercial release, not this merge.

### 19.8 Owner steps (done)

The steps listed here on 2026-11-30 (hygiene, isolation, cross-edition, UI smoke, release-profile check) were run by the agent after the owner granted permission; results in 19.4.

### 19.9 Merge-readiness recommendation

**Ready for owner merge review once the first CI run on the Draft PR is green (19.10). Not merged.** All gates in 19.4 pass on the qualified tree, and the commits reproduce that tree. Still open, and blocking a commercial release rather than this merge: the manual Windows checks (19.5), Windows 7 SP1 / 8.1 / 10 and genuine 32-bit runs, the production key ceremony, and Phase 3A LMK rotation before real student records. Phase 3A and 3B have not started.

### 19.10 Commits, push, Draft PR and CI

**Closure commits (2026-11-30, pushed to `feat/phase-02`, Draft PR #2):** `83694ba`, `40e4ce2`, `465a475`, `7ee17cb`.

- **First hosted run, 46359272150 on `7ee17cb`:** failed in `full-gate`, step "Tests", first x86 project (`ParvNegar.Domain.Tests`, net10.0-windows win-x86).
  - Command: `dotnet test … -f net10.0-windows -r win-x86 --no-build`.
  - Decisive line: `Failed to load the dll from [C:\Program Files\dotnet\host\fxr\11.0.0\hostfxr.dll]`.
  - Root cause: `setup-dotnet` sets `DOTNET_ROOT` to the x64 install, so the 32-bit testhost loaded the 64-bit `hostfxr`. This was the first CI run that reached x86 tests. Product code was not involved.
- **Fix `55e8bcf`:** `DOTNET_ROOT_X86` points x86 hosts at `C:\Program Files (x86)\dotnet`. `test.ps1` records a failed project and continues.
- **Run 46359957170 on `55e8bcf`:** **success**. 24/24 test runs exit 0, **1,258 executions**; full gate 16 min 27 s.
- **Commit `adf539b`** (CI-DRAFT, draft runs hygiene only), run 46701719141: success in 27 s. That green `ci-result` on a draft with source changes is the defect CI-2 removes (CI-STRATEGY §9).

**Final qualification closure (2026-12-01):** see §20.

## 20. Final qualification and private-ready CI (2026-12-01)

Owner prompt "Phase 02 Final Qualification and Private-Ready CI Optimization". Merge, Phase 3A/3B, visibility change, production keys and installers stay out of scope.

### 20.1 Commits

| Commit | Content |
|---|---|
| `adf539b` | CI-DRAFT (superseded) |
| `242b8e6` | Product security fixes (§20.3) with tests |
| `eaf9f7e` | CI-2: workflow, policy, evidence, portable gates and self-tests |
| `99cf1c1` | Documentation: CI-2 strategy, security findings, Phase 3A corrections |
| `5882367` | CI fix: a failed evidence lookup no longer fails the plan step (found by run 46712451412) |
| `dfbcf67` | Hosted evidence (§20.5–§20.7); documentation only |
| `01a68e1` | CI fix: evidence parents read from the commit object (the CI checkout is shallow) |
| this commit | Final evidence update; documentation only |

### 20.2 CI architecture

See CI-STRATEGY. Before: Linux classify, Windows hygiene on every run, a Windows full gate classified by path, and a green `ci-result` for draft runs. After: one Linux `quick` job (identity, policy and gate self-tests, hygiene, isolation, plan), a Windows `full-gate` only when the plan says `run`, and a Linux `ci-result` that fails while qualification is deferred. Evidence-based skips exist for documentation follow-ups and for post-merge pushes.

### 20.3 Focused security review findings (verified against source)

| Item | Finding | Resolution |
|---|---|---|
| ACL (SESSION-SECURITY §7) | **Confirmed gap.** The creating standard account kept Full control and ownership, so it could grant any account access. Any named entry counted as secure. Subfolders were not checked. Elevated creators got a redundant personal entry | Owner and named-entry rules, subfolder scan, fail closed without removal, no personal entry for elevated creators; repair script sets the Administrators owner and reduces Full control to Modify. 5 new tests (E-P2-23) |
| License anchor | **Confirmed gap.** With the anchor missing, a foreign license import before sign-in **replaced a working license**. The installation then needed a manual re-import. The database still refused access (no data exposure) | A valid installed license is the provisional binding; the anchor is re-created from the database after a credential check. Revision floor limitation documented (needs a DB column, Phase 3A). 2 new tests, 1 adapted (E-P2-24) |
| Single Owner | **Confirmed inconsistency.** A database with two active Owners kept working, as the authorization document allowed | Sign-in and recovery fail closed for zero or several active Owners; nothing is changed automatically. 2 new tests (E-P2-25) |
| Gates (found while porting) | **Confirmed bugs.** Under Windows PowerShell 5.1 the signing-key-format pattern never matched, because embedded quotes were stripped. Non-ASCII file names were quoted, so their extensions were not checked | Fixed; 28 gate self-tests on both platforms (E-P2-26) |

### 20.4 Phase 3A design corrections

Recorded in LMK-ROTATION-PLAN §10 and PHASE-03-PLAN §2. The §3 draft rotation retires the old recovery path before the new key is confirmed. It must be redesigned to nine properties before implementation. Phase 5 distinguishes rewrapping from re-encryption with fresh DEKs.

### 20.5 Hosted qualification evidence (actual GitHub-hosted runs)

| Run | Commit | Event / state | Jobs (measured) | Result |
|---|---|---|---|---|
| [46712451412](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/46712451412) | `99cf1c1` | synchronize, draft | quick **failure** (the plan step inherited exit code 1 from a failed artifact lookup), full-gate skipped, ci-result failure | Defect in the new plan step: fixed in `5882367` |
| [46712927795](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/46712927795) | `5882367` | synchronize, draft | quick 37 s, full-gate skipped, ci-result 14 s; Linux only, 57 s wall | `FULL_VALIDATION_REQUIRED_DEFERRED_WHILE_DRAFT` (fails on purpose) |
| [46713664254](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/46713664254) | `5882367` | ready_for_review (the PR was marked ready under prompt §15) | quick 39 s, **full-gate 11 min 5 s**, ci-result 8 s; 12 min 2 s wall | **`FULL_VALIDATION_PASSED`** |
| [46716462507](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/46716462507) | `dfbcf67` | synchronize, ready, documentation only | quick: evidence **rejected** ("tested commit is not the run's head commit"): the shallow checkout made the record list no parents. Failed closed, so full-gate ran; cancelled after 13.5 min by the next push. ci-result **failure** | Second defect, fixed in `01a68e1`. Also live proof that a cancelled required job fails `ci-result` (scenario 13). Cost: about 14 Windows minutes without new evidence |
| [46719152058](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/46719152058) | `01a68e1` | synchronize, ready (CI change, so full is required) | quick 29 s, **full-gate 16 min 8 s**, ci-result 9 s | **`FULL_VALIDATION_PASSED`**, 1,294 executions, cross-edition and native checks clean; evidence record with both merge parents (539 bytes) |
| final run | this documentation commit | synchronize, ready, documentation only | see the PR description and the final report | evidence path expected |

**Full gate details (run 46713664254, test merge commit `b47fc6c`):**
- **Build:** 4/4 combinations OK (55 s).
- **Tests:** 24/24 runs exit 0, **1,294 executions, 0 failed, 0 skipped** (8 min 47 s).
  - Per combination: net10 x64 325, net10 x86 325, net48 x64 322, net48 x86 322.
  - The real process architecture is asserted in every run.
  - The x86 runtimes (Microsoft.NETCore.App and WindowsDesktop.App 10.0.15) were preinstalled on the image, so nothing was downloaded. The PE check confirmed a 32-bit `dotnet.exe`.
- **Cross-edition:** `FAILED_CHECKS=0`.
- **Isolation:** OK with build outputs. Hygiene and isolation also passed under Windows PowerShell 5.1. There, hygiene counted 2,539 files, because the restored NuGet cache in the workspace is untracked and not ignored. This is stricter than the Linux run (314 files), and it passed.
- **Other checks:** dependency audit clean; `WINDOWS7_BLOCKERS=0`.
- **NuGet cache:** restored (hit).
- **Artifacts:** test results 267,754 bytes (3 days); evidence 482 bytes (30 days).

**Quick job on Linux (PowerShell 7.6):** `CI_MAPPING_OK cases=84`, `HYGIENE_GATE_TESTS_OK cases=28`, hygiene OK (314 files), isolation OK. The Windows PowerShell 5.1 run of the same self-tests is in TEST-EVIDENCE §8. Exact-equivalence evidence: the same 28 cases, the same verdicts.

**Billing evidence:** the repository is public, so GitHub reports **0 billable milliseconds** for every run (timing API). Account-level usage needs the `admin:org` scope, which was not requested. Private-repository cost is an **estimate**: CI-STRATEGY §7, at $0.006 per Linux minute and $0.010 per Windows minute, with an assumed rounding up per job.

**Estimated monthly cost, private** (assumes 2 PR qualifications and 2 merges per month):

| Development pushes per month | CI-1 (every PR push runs full, every merge runs full) | CI-2 (drafts cheap, ready once, merge by evidence) | Saving |
|---|---|---|---|
| 10 | 12 × $0.192 = $2.30 (384 Linux-eq. min) | 10 × $0.012 + 2 × $0.132 + 2 × $0.012 = $0.41 (68) | about 82% |
| 20 | 22 × $0.192 = $4.22 (704) | $0.53 (88) | about 87% |
| 40 | 42 × $0.192 = $8.06 (1,344) | $0.77 (128) | about 90% |

These are estimates. They exclude extra full runs after review fixes on a ready PR: each costs about $0.132.

### 20.6 Branch protection

`main` has no protection and no rulesets today. The organization is on GitHub Free, so a private repository cannot get required checks or rulesets. The owner's procedural exact-SHA check is `tools/ci/Test-MergeReadiness.ps1` (CI-STRATEGY §6). Nothing here claims server-enforced protection.

### 20.7 Merge-readiness recommendation

Ready for the owner's merge review, not merged.

- The product code is qualified on the exact proposed merge state: locally, and by the hosted full gates (run 46713664254 on `5882367`, run 46719152058 on `01a68e1`). Both runs had the same product source.
- Documentation commits after that run do not change build-affecting content. The evidence path covers them, and the owner check re-verifies against the current `main` tip before merge.
- **Open items:**
  - CI-TARGET (owner to confirm);
  - the known Storage test race (TEST-EVIDENCE §8);
  - the revision-floor database column (Phase 3A);
  - G-OWNER-TRANSFER;
  - the installer ACL setup (Phase 7);
  - Windows 7, 8.1 and 10 runtime evidence (not claimed).

## 21. Approved merge and Phase 2 closure (2026-12-04)

The owner authorized a controlled merge of PR #2 at an exact head (owner Phase 2 merge prompt).

### 21.1 Preflight (read-only, all passed)

- Repository `OAR-NOVA-Games/ParvNegar`; clean working tree.
- Local and remote `feat/phase-02`: `450f1a2b835850059b25b0ecccc2096566bbc5c3`, equal to the approved head.
- `main`: `853dc566d0d74fe2ea9ef5ad0a836ba2246cba62`, equal to the reviewed base.
- PR #2: open, ready for review, base `main`, `MERGEABLE`, merge state `CLEAN`, no auto-merge. It was the only open PR against `main`.
- Final qualification runs, all `success`:
  - 46713664254 (`5882367`): quick, full-gate 11 min 7 s, ci-result.
  - 46719152058 (`01a68e1`): quick, full-gate 16 min 8 s, ci-result.
  - 46722715128 (`450f1a2`): quick, ci-result; full-gate skipped by evidence.
- `powershell -NoProfile -File tools/ci/Test-MergeReadiness.ps1 -Pr 2`:
  `MERGE_READY head=450f1a2b835850059b25b0ecccc2096566bbc5c3 main=853dc566d0d74fe2ea9ef5ad0a836ba2246cba62` (verified full qualification: run 46719152058).
- `main` was re-read with `git ls-remote` immediately before the merge, and it was unchanged.

### 21.2 Merge

- Command: `gh pr merge 2 --merge --match-head-commit 450f1a2b835850059b25b0ecccc2096566bbc5c3` (normal merge commit; no squash, rebase, force-push or auto-merge).
- PR #2: **MERGED** at 2026-12-04T08:55:34Z.
- Merge commit: `0c63d8f812d7d2439275e6481c15d12173dae544`.
- Parents: `853dc566d0d74fe2ea9ef5ad0a836ba2246cba62` (base) and `450f1a2b835850059b25b0ecccc2096566bbc5c3` (approved head).
- Tree: `3717633717259f1ba90c4d4338e15590afc46e8b`, identical to the approved head's tree, so `main` contains no unreviewed content. The product source and tests are the ones qualified by runs 46713664254 and 46719152058.

### 21.3 Post-merge CI on `main`

[Run 47301800456](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/47301800456) (push, `0c63d8f`). This was the first live run of the post-merge evidence path.

| Job | Runner | Duration | Conclusion |
|---|---|---|---|
| quick | Linux | 42 s | success |
| full-gate | Windows | not started | skipped (by evidence) |
| ci-result | Linux | 6 s | success |

- Wall time: 53 s.
- Plan: `mode=evidence`.
- Aggregate: `quick=success mode=evidence full-gate=skipped evidence_run=46719152058`, `QUALIFICATION_STATE=FULL_VALIDATION_SATISFIED_BY_EVIDENCE`.
- Evidence reuse worked on `main`. No Windows minutes were used.
- Estimated private cost: 2 Linux minutes, $0.012. The repository is public, so GitHub billed nothing.

### 21.4 CI budget

Decision CI-TARGET was approved on 2026-12-04: a target of 200 and a warning threshold of 300 Linux-minute equivalents per month (CI-STRATEGY §7). No workflow, gate or build-affecting file changed to record it.

### 21.5 Remaining known issues

- The backup concurrency test race (TEST-EVIDENCE §8). It is accepted as the first Phase 3A task (PHASE-03-PLAN §4a). The test is unchanged.
- The license revision floor after loss of the binding file (Phase 3A).
- G-OWNER-TRANSFER (promotion stays disabled).
- Installer ACL setup (Phase 7).
- Power-loss durability qualification.
- Branch protection is not available on GitHub Free for a private repository. The merge check remains procedural (CI-STRATEGY §6).

### 21.6 Platform qualification blockers

Unchanged from §16. Windows 7 SP1, 8.1 and 10, a genuine 32-bit Windows, the 2 GB / dual-core measurement, real DPI scales and a screen-reader pass are **NOT RUN**. Windows 11 WOW64 does not qualify a 32-bit OS.

### 21.7 Phase 3A entry baseline

`main` at `0c63d8f812d7d2439275e6481c15d12173dae544`. The mandatory Phase 3A tasks are in PHASE-03-PLAN §4a. Phase 3A and 3B have not started. Repository visibility, billing, keys, licenses and releases are unchanged.
