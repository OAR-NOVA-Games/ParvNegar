# Owner recovery policy

Owner-approved: an installation-specific Owner Recovery Key. Source: `SessionManager.Recovery.cs`, `SessionManager.Auth.cs` (`RotateRecoveryKey`, `ConfirmRecoveryKeySaved`); tested in `RecoveryTests` and `CrashSafetyTests`.

**Review follow-up (2026-11-29):** a new key is now *pending* until the owner confirms it (§2, §5; ADR-P2-06). The installation therefore always has at least one valid recovery key, including after a crash at any step (child-process kill tests).

## 1. The key

- **What it is:** 256 random bits (`CryptoRandom`). It protects a PNKE v2 recovery envelope of the LMK: HKDF(recovery key, envelope salt). No password and no device secret are needed, so it also works after a Windows reinstall.
- **How it is shown:** as a typed code of 55 characters in 11 groups (LICENSE-FORMAT §6), with input-error detection. Persian digits are accepted.
- **Shown once:** after setup, after every recovery and after every rotation. It is never stored in plaintext, logged, copied to the clipboard by the app, or saved to the installation folder. A test scans every file of the installation for the key bytes and its text.
- **Explained consequences:** if the password and the recovery key are both lost, the data cannot be recovered. OAR NOVA has no master key, universal password or backdoor (the recovery-key screen states this in Persian).

## 2. Confirmation (pending → confirmed)

- **How:** the owner re-types the last group of 5 characters. The expected group is held by the session, not supplied by the UI.
- **Until then:**
  - the state is `RecoveryKeyConfirmationRequired`;
  - every protected operation is refused (tested);
  - the **previous** recovery key stays valid, and the new key is not yet usable.
- **On confirmation:** one database transaction switches `installation_info` to the new envelope and sets `recovery_confirmed = 1`. The previous envelope file is deleted afterwards.
- **Code no longer on screen** (restart, crash, lock): the owner must generate a new key. A code that was shown but never confirmed is not valid. The pending envelope is deleted at lock or at the next sign-in.
- **When confirmation is required at sign-in:** an owner who signs in while `recovery_confirmed = 0` gets only the recovery-key workflow. That happens after a recovery, or after a setup whose key was never confirmed.

## 3. Recovery on the same installation (device secret readable)

1. Requires a **valid license**, the owner username, the recovery key and a new password that meets the policy.
2. Throttled with the `recovery` key. A mistyped code (bad check value) is not counted.
3. Unwrap the recovery envelope, then open the database. Then require:
   - the installation ID matches;
   - `recovery_envelope_id` and `recovery_revision` equal the envelope binding, so a stale recovery envelope from before a rotation is rejected (tested);
   - the user is an **active owner**.
4. The owner gets a new envelope (revision + 1) and the old envelope file is deleted, so the old password stops working (tested).
5. **The used recovery key must be replaced:**
   - the transaction of step 4 also sets `recovery_confirmed = 0`;
   - a new key is generated as a pending key and shown once;
   - the used key keeps working until the owner confirms the new one (§2). From then on, it stops working (tested).
   - If the process ends before confirmation, the owner's new password works, the used key still works, and the next sign-in requires a new key before any protected work (tested at every step).
6. No account is created by recovery.

## 4. Recovery after Windows reinstall or replacement hardware (device re-binding)

- **When:** DPAPI cannot open `device.pnds`. The installation folder was restored or moved, but the Windows installation is new. The state is then `RecoveryRequired`.
- **Requirements:**
  - a **valid license for this PC**: if the hardware changed substantially, a reissue comes first (LICENSE-REISSUE-POLICY);
  - one maximum throttle wait (the old guard key cannot be opened either);
  - the owner recovery as in §3, plus a transactional **re-binding**:
    1. Write a new device secret as `device.pnds.new`, and a new owner envelope bound to it.
    2. In one database transaction:
       - move the owner to the new envelope;
       - mark **every other account** as "no envelope, must change password": their old envelopes are bound to the old device secret and cannot work;
       - increment `device_generation`;
       - write the `installation.device_rebind` and `recovery.owner` audit events.
    3. Replace `device.pnds` with the new secret, and delete the old envelopes.
    4. Issue a pending recovery key (§2). The transaction of step 2 already set `recovery_confirmed = 0`.
- **Crash before the transaction:** the old state is intact and recovery can be repeated with the same key. A leftover `device.pnds.new` is discarded, because re-binding is decided by the primary `device.pnds` only.
- **Crash after the transaction:** the next sign-in also accepts the pending `device.pnds.new` and promotes it (tested at each step).
- **Afterwards (tested):** delegates keep their permissions, but the owner must give them new temporary passwords. Their old passwords no longer work.

## 5. Rotation

- **Who:** owner only, from Workspace → امنیت → «ساخت کلید بازیابی تازه». Rotation is also required after every recovery.
- **What happens:**
  1. A pending envelope (revision + 1) is written. The database is unchanged.
  2. The code is shown once.
  3. The owner confirms (§2): one transaction switches to the new envelope, and the old envelope is deleted. From then on, the old key stops working (tested).
- **Not confirmed** (logout, lock, crash): the pending envelope is discarded and the old key stays valid (tested).

## 5a. Crash-safety summary (child-process kill tests)

| Interrupted after | Owner password | Valid recovery key | Next owner sign-in |
|---|---|---|---|
| Setup: before publish | — (nothing published; setup can be repeated) | — | Setup |
| Setup: after publish, before the key was shown | Set | The setup key (never seen) | Must create and confirm a new key |
| Recovery: new envelope written, before commit | Old | Old | Normal |
| Recovery: after the password commit, before the key was shown | New | Old (used) | Must create and confirm a new key |
| Recovery-key confirmation: before commit | New | Old | Must create and confirm a new key |
| Recovery-key confirmation: after commit | New | New | Normal |
| Voluntary rotation: before confirmation commit | Unchanged | Old | Normal |
| Device re-binding: before commit | Old envelopes unusable on the new Windows | Old | Repeat recovery |
| Device re-binding: after commit | New (pending device secret promoted) | Old (used) | Must create and confirm a new key |

This is crash safety for interrupted operations. It does **not** protect against a malicious full-folder rollback by an administrator, which restores an older but consistent state (THREAT-MODEL T-05).

## 6. Publisher assistance

OAR NOVA can **reissue a license**. It can never decrypt school data, reset a password, or recover an account. There is no hidden account, universal recovery password, publisher-wide decryption key or support backdoor (tested: the issuer has no such capability; isolation check).

## 7. Single Owner and ownership transfer (owner decision O-MULTIOWNER, 2026-11-30)

**Rule now in force.** Each initialized installation has exactly one active Owner. Delegated administrators may be many. `SetRole` never turns a delegate into an Owner, and a disabled Owner record cannot be re-enabled while an Owner is active (`OwnershipTransferRequiredException`, tested). The last active Owner cannot be disabled, deleted or demoted.

**Ownership transfer: required properties, deferred behind gate G-OWNER-TRANSFER.** The workflow could not be designed and crash-safety-qualified inside this closure. It is therefore **not available**, and general promotion is disabled. A future transfer must:

1. require the current Owner to re-authenticate (password + device) immediately before the transfer;
2. establish the new Owner's credentials (a new PNKE v2 envelope bound to the new Owner's account id and username);
3. issue a new recovery key as a **pending** envelope and let the new Owner confirm it, using the same pending/confirmed protocol as §2. The current recovery envelope stays the only active one until the confirmation transaction commits;
4. switch roles (new Owner up, old Owner down to Delegate or Disabled), the recovery envelope id and revision, and `recovery_confirmed = 1` in **one database transaction**, so exactly one active Owner exists before and after it;
5. end every session (increment the generation; other processes are already excluded by the data-root lock);
6. write one privacy-minimized audit event (actor id, target id, outcome; no names, no codes);
7. be tested with the child-process kill harness at every step, like §5a.

Until then, a departing Owner hands over the password and recovery key in person, or the new Owner uses the recovery key with the owner username (§3). Neither path creates a second Owner.
