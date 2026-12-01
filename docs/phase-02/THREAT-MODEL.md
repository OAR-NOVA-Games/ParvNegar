# Threat model (updated for Phase 2 and its review follow-up)

Extends the Phase 0/1 security architecture. Assets:
- children's records, in the encrypted database (from Phase 3);
- the LMK and the keys derived from it;
- account credentials;
- the license entitlement;
- the publisher signing key.

| ID | Threat | Mitigation in Phase 2 | Residual risk |
|---|---|---|---|
| T-01 | Copying the data folder to another PC | The DB is encrypted under the LMK; the LMK is wrapped under password + device secret (DPAPI LocalMachine of the original Windows installation) | An attacker with the files **and** the password **and** code execution on the original Windows installation |
| T-02 | Another standard Windows user on a shared PC reads the files | Protected DACL on a new root; existing roots validated and narrowed at every start, fail closed otherwise; junction roots refused (SESSION-SECURITY §7); encrypted DB | Administrators. Group "ParvNegar Users" (O-ACL, approved 2026-11-30) gets Modify; non-members get no access; narrowing only under the data-root lock |
| T-03 | Online password guessing in the UI | Persistent progressive throttling, global and per name; Argon2id 64 MiB | A local admin can reset the throttle file |
| T-04 | Offline guessing with copied envelopes | Argon2id 64 MiB with t = 3; the device secret is needed (DPAPI on the same Windows installation); 15-character minimum and a blocklist | Weak but "long" passwords outside the curated patterns: the versioned in-house list (stems, layouts, Unicode digits) is not a breach corpus (PASSWORD-POLICY §4) |
| T-05 | Envelope swap, stale or transplanted envelope | PNKE v2 AAD binding; the DB is the authority for envelope ID and revision; installation ID in the KEK | Full-folder rollback by an administrator |
| T-06 | Privilege escalation by a delegate | Authorization in services, inside transactions; owner-only operations not grantable (now including full portable backup); exactly one active Owner, no promotion (`OwnershipTransferRequiredException`); last-owner protection | A delegate who is also a Windows admin can attack the process |
| T-07 | A former insider keeps access (copied the LMK while authorized) | Envelope removal and audit. Deleting an envelope does **not** revoke an extracted LMK | **Needs LMK rotation**: designed in LMK-ROTATION-PLAN, to be implemented in Phase 3 before real student records |
| T-08 | Forged or tampered license | ES256-P1363, pinned anchors per build profile, canonical payload, low-S, domain separation, strict parser | Patched binaries |
| T-09 | License shared to other PCs | 2-of-3 device binding; reissue workflow | Cloned PCs and VMs; spoofed identifiers; offline PCs cannot be revoked |
| T-10 | Provisioning replay to take over a PC | Bound to license, request and the pending request on this PC; one-time; refused after initialization; bootstrap commitment | Theft of both the provisioning file and the separately delivered code **before** setup |
| T-11 | Leak of the publisher signing key | Offline ceremony, encrypted key file, no keys in Git or CI, isolation gate, rotation and revocation process | Leak before revocation reaches customer builds |
| T-12 | Development or test key trusted in production | Profile-specific embedded anchors; TrustStore prefix rules; tests and the isolation gate | — |
| T-13 | Unlocked session left unattended | 15-minute inactivity lock; Windows lock, switch and suspend lock; lock clears pages and closes windows | Up to 15 minutes of exposure; 15 s timer granularity |
| T-14 | Secrets in logs, screenshots or files | Audit content rules; no plaintext key on disk (tested); smoke and UI evidence use synthetic roots; capture privacy guard | Managed-memory copies; Windows crash dumps |
| T-15 | Crash during setup, password change, delegate reset, recovery, re-binding or recovery-key rotation | Staging folder with an atomic move; ordered file/DB/file updates; pending → confirmed recovery key (always ≥ 1 valid key); restricted sign-in until a used key is replaced; orphan and stale cleanup; pending device-secret promotion. Child-process kill tests at every step (RECOVERY-POLICY §5a) | Disk-level corruption; malicious full-folder rollback (not a crash) |
| T-16 | Clock manipulation | No expiry; monotonic inactivity; a backward clock means the maximum throttle delay | — |
| T-17 | Concurrent instances corrupting data | Exclusive data-root guard (`parvnegar.lock`, FileShare.None) held for the SessionManager lifetime across all sessions and accounts; fail closed; setup lock; single Argon2id gate | Real multi-session run not yet executed (manual procedure); a process that bypasses ParvNegar and edits files directly |
| T-18 | Smoke or debug modes bypassing authentication | Smoke always uses a synthetic root inside its output folder, refuses overlap with the real root, and passes through the real gates; no compiled credentials (hygiene gate); `PARV_PRODUCTION` builds ignore `--smoke`; commercial release gate (RELEASE-GATE) | — |
| T-20 | Session stays usable past the inactivity limit (UI timer blocked) or a queued operation commits after a lock | Timeout enforced in `Demand`/`Run`; lock-requested flag refuses new work and blocks commits; running work rolls back | Real OS event delivery not yet qualified on all Windows versions |
| T-21 | Downgrade to an older license revision | A lower revision than the installed file or the MAC-protected binding anchor is refused (`Superseded`) | Full-folder rollback; an administrator deleting the anchor and the license file |
| T-19 | Public repository exposing implementation details | No secrets or keys in Git (gates); the owner chose to stay public | Attackers can read the code (no security by obscurity is assumed) |

The trust boundaries are drawn in ARCHITECTURE §3.

## Added at Phase 2 closure (2026-11-30)

| ID | Threat | Mitigation | Residual risk |
|---|---|---|---|
| T-22 | A valid license of another entitlement (another school or customer) replaces the installed one, or is used to operate an installed dataset | `ForeignEntitlement` before sign-in (anchor) and while signed in (database); sign-in and recovery refuse when the installed license is not `installation_info.license_id` (LICENSING-ARCHITECTURE §6a) | Without the anchor, a valid installed license is the provisional binding (a foreign import is refused); the anchor is re-created from the database after a credential check (2026-12-01). Residual: with no valid license installed, a foreign license can be imported but cannot unlock; the revision floor restarts after anchor loss (no DB column yet) |
| T-23 | A delegate escalates to Owner, or a second Owner is re-enabled | Role change never creates an Owner; re-enable of a disabled Owner refused while one is active; ownership transfer deferred (G-OWNER-TRANSFER). **Since 2026-12-01:** a database with zero or several active Owners fails closed at sign-in and recovery (`OwnerInvariantViolation`); no Owner is chosen, demoted or deleted automatically | Legacy development databases with two Owners can no longer be opened; they are recreated (synthetic data only). Controlled repair comes with G-OWNER-TRANSFER |
| T-24 | A delegate exports the whole dataset in a portable backup | `backup.create` owner-only; legacy grants ignored by `Demand` | A delegate who is also a Windows administrator can copy the encrypted folder (still needs the LMK) |
| T-25 | ACL repair races a running instance in another Windows session | Narrowing only while holding the data-root lock; script refuses while `parvnegar.lock` is held | An administrator using other tools |
| T-26 | A standard Windows account outside "ParvNegar Users" reaches the data folder: it owns the root (implicit permission-change right), or the owner gave it a named entry, or a subfolder has its own entry or is a junction | Only SYSTEM, Administrators or the running bootstrap account may own the root. Named entries are accepted only on an administrator-owned root and without permission-change rights. Subfolders are scanned. Anything else fails closed and is never removed automatically. The repair script sets the Administrators owner and reduces Full control to Modify, reporting each change (SESSION-SECURITY §7) | Files are not scanned; a group member owns the files it creates (owner rights on those files); administrators are not limited |
| T-27 | CI marks an unqualified change as merge-ready (draft run, skipped or cancelled job, stale check, moved base, unknown path) | `ci-result` fails unless full qualification passed, is proven by verified tree-equal evidence, or is not needed (CI-STRATEGY §4). Owner exact-SHA merge check `Test-MergeReadiness.ps1` | Free plan: no server-enforced required checks on a private repository; a PR can change its own workflow (owner-only repository) |
