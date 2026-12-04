# Proposed Phase 3 scope (needs owner approval)

Updated 2026-11-30 (Phase 2 closure). The owner approved LMK rotation in principle for **Phase 3A**, subject to its detailed engineering review (O-LMK-ROT). Phase 3 is split into two sub-phases, each with its own review gate. **Neither has started.**

## 0. Product-use rule

No real student records may be accepted into operational use before the Phase 3A security lifecycle and the product-release gates (RELEASE-GATE) have passed. Phase 3B development and testing use synthetic fixtures only.

## 1. Entry gates

**Status 2026-12-04:** entry gate 1 is met. PR #2 was merged into `main` as `0c63d8f812d7d2439275e6481c15d12173dae544` (parents `853dc56` and `450f1a2`). This merge commit is the Phase 3A entry baseline. Phase 3A has not started.

1. Phase 2 review and an owner-approved merge of `feat/phase-02`, with the `ci` workflow green on the PR.
2. **Phase 3A:** detailed engineering review of LMK-ROTATION-PLAN approved by the owner (O-PHASE3A).
3. **Phase 3B:** Phase 3A merged; owner decisions O-07 and O-08 (required student fields, target-group options, «اولویت ایثارگری» values, subjects per grade, enforcement of the national-ID check digit, year closure, copy and purge rules).
4. Preferably the compatibility kit results from Windows 7 SP1 and 8.1, to close or redirect platform risks early.

## 2. Phase 3A: cryptographic lifecycle and crash-safe LMK rotation

Scope and acceptance criteria: LMK-ROTATION-PLAN §3–§8. Phase 3A must define and qualify:

| Item | What is qualified |
|---|---|
| Encrypted database rekeying | `EncryptedDatabase.Rekey` to the new database key, on a copy, verified before it replaces the live file; both editions read the result |
| Account-envelope replacement | Every active account gets a new PNKE v2 envelope for the new LMK; the database switches envelope ids and revisions in one transaction |
| Credential re-enrollment | Accounts whose envelope cannot be re-wrapped during rotation (no password available) are marked for re-enrollment: the Owner sets a temporary password, the user must change it |
| Recovery-envelope transitions | A new recovery key for the new LMK, pending until confirmed (same protocol as RECOVERY-POLICY §2); the old key stays valid for the old LMK until the switch commits |
| Audit-chain continuity | The chain continues across the key change: a rotation event signed under the old audit key, then a new chain head under the new key that references it |
| Revoked accounts | Disabled and deleted accounts get no new envelope; their old envelopes and an extracted old LMK no longer open the rekeyed database |
| Interrupted rotation recovery | Child-process kill at every step (FaultHost harness); restart always ends with exactly one usable LMK, one active Owner and one valid recovery key |
| Cross-edition compatibility | Modern and Legacy, x64 and x86, read and write a rotated installation (Run-CrossEdition) |
| Old-backup limitations | Backups made before rotation stay readable only with their own passphrase and contain the old data; rotation cannot revoke them (documented, shown in the UI) |

**Design corrections required before implementation (owner review, 2026-12-01).** The LMK-ROTATION-PLAN §3 draft retires the previous recovery envelope and the pre-rotation database before the new recovery key is shown and confirmed. The Phase 3A design must be redesigned to meet every property in LMK-ROTATION-PLAN §10:
- an established recovery path at all times;
- confirmation before retirement;
- a restart rule for each durable transition;
- journal verification under the old audit key at the right stages;
- a coordinated database, envelope and generation switch;
- no mixing of old and new SQLite WAL/SHM files;
- a meaningful pre-rotation audit history;
- cleanup that never destroys the only recoverable copy;
- no envelopes for revoked accounts.

Phase 3A does not start until this redesign is reviewed and the owner approves the implementation prompt.

**Key compromise:** Phase 3A must distinguish **rewrapping** (new envelopes around the same LMK: cheap, revokes nothing already extracted) from **re-encryption** (new LMK, database rekeyed: needed when the LMK itself may have been copied). Rotation in Phase 3A is re-encryption of the database. Phase 5 extends it to attachment encryption and per-document keys. There, ordinary attachment-key **rewrapping** is not enough after a compromise: if DEKs may have been extracted, documents are re-encrypted under **fresh** DEKs. No rotation revokes files or backups copied earlier.

Also in Phase 3A: the ownership-transfer workflow (gate G-OWNER-TRANSFER, RECOVERY-POLICY §7) may be scheduled here, because it shares the pending/confirm and crash-safety machinery. It needs separate owner approval.

## 3. Phase 3B: school, academic-year, classroom and student management

- **School identity in the database:** `school_profile` managed in the app, owner only (`owner.school_identity`). The exact HomeTitle stays byte-identical.
- **Academic years:** create, activate and close (`year.manage`); classrooms per grade 1–6.
- **Students** (`student.*`):
  - create, view, edit, soft delete and restore;
  - national-ID validation per O-07, masked display;
  - Persian search with `PersianText.SearchKey`.
- **Enrollment** per year with snapshots, transfer, and the promotion preview and apply (`year.promote`), using the Phase 1 domain.
- **Authorization:** every service goes through `SessionManager.Run` with the permissions in AUTHORIZATION-MATRIX. Audit events for student changes record identifiers only.
- **UI:** student list, detail and edit screens in RTL, Light and Dark, with the same layout matrix and UI evidence flow.

## 4. Deferred (later phases)

- Educational and pastoral records (Phase 4).
- Documents, attachment encryption and per-document keys, including their rotation (Phase 5).
- PDF and print, the backup/restore UI (Owner-only full backup, O-BACKUP-PERM), and permission-scoped exports as a separate design (Phase 6).
- The installer, including creation of the "ParvNegar Users" group and the data-folder ACL (Phase 7).
- Production signing-key ceremony and production licensing operations (commercial-release preparation, O-KEY-DEFER).

## 4a. Mandatory Phase 3A tasks (owner Phase 2 merge prompt §7, 2026-12-04)

Carried forward at the Phase 2 merge. None is implemented. Implementation waits for the separate Phase 3A prompt.

1. **First engineering task:** correct the known backup concurrency test `BackupArchiveTests.Sources_cannot_be_opened_for_writing_while_the_backup_is_written` (TEST-EVIDENCE §8). Replace the timing-dependent coordination with deterministic synchronization. Retries, longer sleeps, test exclusion and weaker assertions are not acceptable fixes.
2. Detailed redesign of the LMK rotation state machine (LMK-ROTATION-PLAN §10).
3. Confirmation of the new recovery mechanism before the old recovery path is irreversibly retired.
4. Crash-safe encrypted database generation switching.
5. Journal authentication across key generations.
6. SQLite WAL/SHM isolation, checkpointing and verified replacement.
7. Audit history verification across key rotation.
8. Credential re-enrollment for retained delegated accounts.
9. Rejection of revoked accounts.
10. A durable license revision floor inside the encrypted database, with a versioned migration.
11. A dedicated ownership-transfer design and qualification (G-OWNER-TRANSFER), only with the next phase's explicit authorization.
12. Cross-edition and child-process interruption tests.
13. Explicit, documented limitations for copied backups, extracted keys and full-disk rollback.
14. For Phase 5: the distinction between DEK rewrapping and compromise-response re-encryption under fresh keys (§2).

No real student records may be used.

## 5. Security work carried forward

| Item | Proposal |
|---|---|
| LMK rotation | Phase 3A (§2) |
| Ownership transfer | G-OWNER-TRANSFER; properties in RECOVERY-POLICY §7 |
| Blocklist growth | New versions of the in-house list (PASSWORD-POLICY §4); never a dataset of unclear licence |
| Production key ceremony and Production trust anchor | O-KEY-CER, O-PROD-ANCHOR. Only at commercial-release preparation |
| Real-event tests | Win+L, sleep and resume, user switching, two Windows accounts, an unauthorized account (compatibility-kit manual checks 1–11, with recorded results) |
| Power-loss durability | The kill tests end the process; they do not cut power. A power-loss qualification (VM hard reset during writes) is still open |

## 6. Qualification carried forward

- Kit runs on Windows 7 SP1, 8.1 and 10, and on a genuine 32-bit Windows.
- A 2 GB / dual-core PC measurement.
- Real DPI 100%, 150% and 200%.
- A Narrator/NVDA pass.

## 7. Phase 2 test gap closed

The Phase 2 gap "a process kill mid-recovery or mid-re-binding is not automated" is closed: `tests/ParvNegar.FaultHost` kills a real child process at every step of setup, recovery, re-binding, rotation, confirmation, password change and delegate reset (RECOVERY-POLICY §5a).
