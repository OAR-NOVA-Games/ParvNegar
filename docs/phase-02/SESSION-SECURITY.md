# Session security

Source: `Application/Security/SessionManager*.cs`, `App/Services/AppServices.cs` (`SessionMonitor`, `InstanceGuard`, `ThemeManager`), `App/Services/DataFolderAcl.cs`, `App/ViewModels/Shell.cs`.

## 1. State machine

| State | Meaning | Screen |
|---|---|---|
| `Unlicensed` | No license, or the license is invalid for this PC, edition or architecture | License |
| `LicensedNotInitialized` | Valid license, no installation | Provisioning import |
| `ProvisioningRequired` | Provisioning file verified and bound; waiting for the bootstrap code and a new password | Setup |
| `RecoveryKeyConfirmationRequired` | Session open, but the owner has not confirmed storing the recovery key (after setup, recovery or rotation). Every protected operation is refused | Recovery key |
| `Locked` | Installation ready, no session | Login or lock screen |
| `PasswordChangeRequired` | Session open with a temporary password. Every protected operation is refused | Password change |
| `Authenticated` | Normal session | Workspace |
| `RecoveryRequired` | The device secret cannot be read (DPAPI of another Windows installation) | Owner recovery |
| `InvalidInstallation` | Installation folder without a valid marker, or the database is missing | Error. A new database is **never** created |

The state is recomputed from disk and the license on every `Refresh()`. Before a session exists, the branded home screen is the only screen that does not need a license and a sign-in. It shows the school name, title and logos only.

## 2. Inactivity

- **Timeout:** 15 minutes (`SessionOptions.InactivityTimeout`), measured on the **monotonic clock** (`Stopwatch`). Wall-clock changes neither shorten nor extend it (tested at exactly 15:00.000 versus 14:59.999).
- **What counts as activity:** keyboard, text, mouse-button, wheel, touch and stylus input **in ParvNegar windows** (`InputManager.PreProcessInput`). Mouse movement and input to other applications do not count.
- **Check interval:** a background timer checks every 15 seconds, so the lock *screen* appears at most 15 seconds after the deadline.
- **Authorization boundary (review follow-up):** `Demand` refuses every protected operation once the timeout has elapsed, and `Run` refuses to commit, whether or not the timer has run. Input that arrives after the deadline never revives the session (tested with the timer never called).

## 3. Immediate locks

| Event | Source | Reason |
|---|---|---|
| Windows lock (Win+L, screen saver with lock) | `SystemEvents.SessionSwitch` → `SessionLock` | `WindowsLock` |
| User switching, remote disconnect, logoff | `ConsoleDisconnect`, `RemoteDisconnect`, `SessionLogoff` | `SessionSwitch` |
| Sleep or hibernate | `SystemEvents.PowerModeChanged` → `Suspend` | `Suspend` |
| Resume | `PowerModeChanged` → `Resume` (defensive: locks again) | `Suspend` |
| «قفل» button / «خروج از حساب» button | UI | `Explicit` / `Logout` |
| Account disabled, deleted or reset while signed in | Detected in `Demand` | `AccountChanged` |

**What a lock does:**
1. Writes the audit event.
2. Increments the session generation, which invalidates every token.
3. Cancels the session's `CancellationTokenSource`.
4. Disposes the SQLite connection and clears the pools: the database file has no open handle afterwards (tested by renaming it).
5. Wipes the LMK and the audit-key buffers.
6. The shell clears the current page (`PageViewModel.Clear` empties lists and messages), closes every other window, and shows the lock screen with the reason.

**Lock request from Windows event handlers (review follow-up):** handlers call `RequestLock(reason, 2 s)` and never wait longer than that.
1. At once, a lock-requested flag is set. From then on, every new or queued protected operation is refused, and a running operation cannot commit.
2. The session's cancellation token is cancelled (`SessionCancellation(token)` exposes it to long-running work).
3. The database is closed and the keys are wiped:
   - immediately, if no protected operation is running;
   - otherwise on a worker thread, right after the running operation has rolled back.

**Policy:** an operation that is running when a lock is requested is **rolled back, never committed**. Tests cover this with a real second thread and a blocked operation, and also simultaneous lock requests from 8 threads (no deadlock, one lock event). These are service-level tests with simulated events. Real Win+L, account switching, sleep and resume on Windows are listed as manual checks in PHASE-02-REVIEW-FOLLOWUP §8 and the compatibility kit.

**Memory limit:** managed strings (for example `PasswordBox.Password` while it is passed to the service) and copies made by the runtime cannot be guaranteed to be erased. Byte buffers that ParvNegar controls are wiped.

## 4. Persistent progressive throttling

- **Keys:** `u:<first 24 hex of the username hash>` per name; `global` across all names; plus `bootstrap` and `recovery`.
- **Delay after n consecutive failures for a name:** 0 for n ≤ 3, then 5, 15, 30, 60, 120, 300 seconds, and at most 600 seconds. The global key allows 10 free failures, then uses the same steps. There is **no permanent lockout**: after the wait, a correct sign-in always succeeds (tested).
- **Storage:** `security/throttle.pnth` is canonical JSON with an HMAC-SHA256 under a key derived from the **guard key**. The guard key is 32 random bytes protected with DPAPI LocalMachine.
- **Survives restarts** (tested).
- **Clock moved backwards:** the maximum delay from now, never a reset (tested).
- **Tampered or unverifiable file:** one maximum delay, then normal counting (tested). This also happens once after a Windows reinstall, when DPAPI can no longer open the old guard key.
- **Within a process:** a monotonic deadline is enforced as well.

**Limits:**
- A local administrator can delete the throttle file and reset the counters.
- An attacker who copies the envelope files and runs code on this Windows installation (DPAPI) can guess offline. Then only Argon2id and password strength slow them down.

Throttling protects the interactive login, not stolen files.

## 5. Pre-unlock journal

Covered in AUDIT-LOG-FORMAT §5.

## 6. Concurrency and single instance

- **Argon2id:** one at a time per process (`SemaphoreSlim`). A concurrent request gets `Busy`.
- **Installation-wide exclusive guard (review follow-up, ADR-P2-06):**
  - `SessionManager` opens `<root>\parvnegar.lock` with `FileShare.None` before it touches anything else, and holds it for its lifetime.
  - That covers startup, setup, login, recovery, migration and every protected operation of the installation.
  - The kernel enforces the share mode for every process of every Windows account and session, so two sessions cannot open one installation.
  - The OS releases the handle when a process ends for any reason.
  - A reparse-point root is refused.
  - **Fail closed:** «پوشه داده‌های پرونگار هم‌اکنون در اختیار پنجره دیگری از پرونگار است…» and exit. There is no weaker fallback.
  - Tested with real child processes: holder kill and release, four simultaneous starts, distinct roots, junction root.
- **Advisory mutex:** `InstanceGuard` keeps `Global\ParvNegar-<hash>` only for a fast "already open" message. The `Local\` fallback was removed. Safety does not depend on the mutex.
- **Setup:** `setup.lock` is still held exclusively during setup, inside the data-root guard.
- **Not run:** a real two-account fast-user-switching test (manual procedure in PHASE-02-REVIEW-FOLLOWUP §6).

## 7. Data-folder ACL

Policy approved by the owner on 2026-11-30 (O-ACL): a dedicated local Windows group **"ParvNegar Users"**.

- **New data root:** when ParvNegar creates `%ProgramData%\OARNOVA\ParvNegar`, it applies a **protected DACL**:
  - SYSTEM: full control;
  - Administrators: full control;
  - the local group "ParvNegar Users", when an administrator has created it: **Modify** (read, write, create, rename, delete; no permission or ownership change), inherited by files and folders (tested with a synthetic SID);
  - the Windows account that created it: full control (it owns the folder). **Since 2026-12-01:** only when it is a standard (not elevated) account. An elevated administrator creates an administrator-owned root with no personal entry.
  - Other standard Windows accounts get no access.
- **Ownership and named entries (review closure, 2026-12-01).** The approved policy says other standard accounts get no access. The original implementation kept the creating account's Full control and ownership, plus any named entry, so that account could grant access to anyone. Validation at every start now also checks:
  - **Owner:** SYSTEM or Administrators (production model), or the account that is running ParvNegar (development or bootstrap: one Windows account). An owner that is another standard account fails closed (`UnapprovedOwner`).
  - **Named allow entries on the root:** accepted only when an administrator owns the root, and only without permission-change, ownership or generic-all rights. On a root owned by a standard account, any named entry for another account fails closed, because that owner, not an administrator, may have added it.
  - **Group entry:** "ParvNegar Users" with permission-change rights fails closed.
  - **Subfolders:** explicit broad or unapproved entries, and junctions or symbolic links inside the root, fail closed. Files are not scanned (residual: a group member owns the files it creates).
  - Inherited entries are covered by the inheritance rule and removed by narrowing.
  - **Nothing is removed automatically.** An unapproved owner or entry leaves the folder unchanged (`Insecure`, message «…ابزار ترمیم دسترسی…»), because the application cannot tell a mistake from an administrator's intent.
- **Production ownership and ACL model (administrator-controlled):** an administrator creates or repairs the root with `tools/admin/Repair-DataFolderAcl.ps1` (the Phase 7 installer will do the same). The script:
  - sets the owner of the whole tree to Administrators;
  - removes inheritance and broad groups;
  - grants SYSTEM and Administrators Full control and "ParvNegar Users" Modify;
  - reduces any standard account that had Full control or permission-change rights to Modify, and reports each one;
  - reports explicit entries below the root, and resets them only with `-ResetSubfolders`;
  - changes nothing with `-WhatIf`.
  Development folders owned by the developer's account stay valid while that same account runs ParvNegar.
- **Tests (synthetic SIDs only):** owner rules, named-entry rules (administrator-owned and bootstrap), a non-member account that matches no entry on a new root and its nested folders, a named entry never removed, a subfolder with a broad entry or a junction, and the existing inheritance, group, lock and junction cases. The developer's real accounts and groups are not changed.
  - Inherited "Users can read" from `%ProgramData%` is removed (tested).
- **Existing root (review follow-up):** validated at every start (`DataFolderAcl.Prepare`):
  - **Reparse point** (junction or symbolic link): refused and left unchanged. Message «…یک میان‌بر (پیوند) به جای دیگری است…».
  - **Inheritance from the parent, or an allow entry for Everyone, Users, Authenticated Users, Interactive, Guests or Anonymous:** the application narrows the DACL to the policy above when the current account may change it (it owns the folder). Explicit entries for named accounts or groups are never removed. Since 2026-12-01 they must also pass the ownership and named-entry rules below, or the start fails closed. Data is never moved or deleted (tested).
  - **The group exists but has no entry:** the entry is added (only this group, never a broad SID).
  - **Exclusion:** narrowing runs only while ParvNegar holds the installation-wide data-root lock (§6). If another ParvNegar process holds it, the start stops with the "in use" message and the folder is unchanged (`AclOutcome.InUse`, tested). The admin script also refuses while `parvnegar.lock` is held.
  - **Narrowing impossible, or the current account lacks read, write and delete access:** fail closed with «دسترسی پوشه داده‌های پرونگار برای کاربران دیگر ویندوز باز است…». The folder is left unchanged. An administrator runs `tools/admin/Repair-DataFolderAcl.ps1 -CreateGroup -AddMember "PC\User"`.
  - **A Windows account that is not a member** cannot read the folder: ParvNegar stops with «پوشه داده‌های پرونگار در دسترس نیست…» (`Inaccessible`).
- **Never** does ParvNegar add a broad group to get around a permission error. Normal runtime never needs administrator rights.
- **Group handling:**
  - The application resolves `<this PC>\ParvNegar Users` once and uses its **SID**; it accepts only a local machine group (never a well-known or broad SID). Localized names of built-in groups do not matter, because SYSTEM, Administrators and the broad groups are always handled by well-known SIDs.
  - The application **never creates the group and never changes membership**. That is an administrator action: `tools/admin/Repair-DataFolderAcl.ps1 -CreateGroup -AddMember …` (elevated, `net.exe`, works on Windows 7 SP1 and later; `-WhatIf` reports without changing). The installer will do the same in Phase 7.
  - Group membership is an operating-system prerequisite only. It never replaces ParvNegar sign-in; the LMK stays protected by password + DPAPI LocalMachine device secret.
  - The tests use a synthetic SID and never create Windows groups or change the developer's accounts.
- **Scope:** the ACL limits other *standard* users, not administrators.

## 8. Remembered username

Optional checkbox on the login screen. `%LocalAppData%\OARNOVA\ParvNegar\settings.json` stores only `theme` and `remembered_username`. Passwords are never remembered.
