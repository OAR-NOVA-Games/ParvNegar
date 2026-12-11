# Storage contract changes in Phase 2

## 1. Database schema 2 (`0002_accounts_and_audit.sql`, new migration; migration 1 unchanged)

| Table | Purpose |
|---|---|
| `installation_info` (single row) | Installation ID, license ID, provisioning ID, recovery envelope ID and revision, recovery-confirmed flag, device generation |
| `account` | ID, unique canonical username, display name, role (1 owner, 2 delegate), status (1 active, 2 disabled, 3 deleted), envelope ID (nullable) and revision, must-change-password flag, `authz_version`, timestamps, creator |
| `account_permission` | (account ID, permission) grants, with grantor and time |
| `audit_event`, `audit_state` | Audit HMAC chain and its head and anchor (AUDIT-LOG-FORMAT) |

**Compatibility:**
- Phase 1 databases (schema 1) are migrated to 2 transactionally on open, with checksums verified.
- A database newer than the app is refused (Phase 1 rule).
- Cross-edition evidence:
  - the 16 Phase 1 data sets, all at schema 1, are opened and verified by every Phase 2 build;
  - Phase 2 producers write schema 2 data sets that every build reads (CROSS-EDITION-EVIDENCE).

## 2. PNKE v2 key envelope (178 bytes)

New format; v1 is unchanged and can still be read with the v1 reader. Layout in `Security/KeyEnvelopeV2.cs`.

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | `PNKE` |
| 4 | 1 | version = 2 |
| 5 | 1 | kind |
| 6 | 12 | memoryKiB, iterations, parallelism |
| 18 | 16 | salt |
| 34 | 16 | accountId |
| 50 | 16 | installId |
| 66 | 16 | envelopeId |
| 82 | 4 | revision |
| 86 | 32 | usernameHash |
| 118 | 12 | nonce |
| 130 | 48 | AES-256-GCM(LMK) and tag |

- **AAD:** bytes 0–117.
- **KEK derivations:** identical to v1.
- **The v2 reader rejects v1 envelopes** (tested). Phase 1 created no account envelopes in installations, so there is nothing to migrate. Future migration rule: unwrap v1, then re-wrap as v2 for the same account, in the password-change transaction.

## 3. PNBK v1 backup (Phase 1 follow-up)

The wire format is unchanged. Reader rules and writer behavior changed (`docs/phase-01/STORAGE-FORMAT.md` §4, PHASE-01-REVIEW-FOLLOWUP F-1 to F-5).

## 4. New non-database files

| File | Format | Section |
|---|---|---|
| `installation/installation.json` | Canonical JSON marker | PROVISIONING §3 |
| `license/license.pnlic` | Signed artifact | LICENSE-FORMAT §3 |
| `activation/pending-request.pnreq` | Canonical JSON | LICENSE-FORMAT §4 |
| `security/guard.key` | DPAPI blob | SESSION-SECURITY §4 |
| `security/throttle.pnth` | 32-byte HMAC, then canonical JSON | SESSION-SECURITY §4 |
| `security/journal.pnj` | MAC-chained lines | AUDIT-LOG-FORMAT §5 |
| `security/license-binding.json` | Canonical JSON `PARVNEGAR-LICENSE-BINDING-V1` with an HMAC (guard key); added 2026-11-30 | LICENSING-ARCHITECTURE §6a |
| `%LocalAppData%\…\settings.json` | Canonical JSON: theme and optional username only | SESSION-SECURITY §8 |

Each format has a format or version marker. Any future change follows the Phase 1 versioning rules.

## 5. Review follow-up (2026-11-29): no format change

- **Database schema:** unchanged (schema 2). The meaning of `installation_info.recovery_confirmed` is now exactly "the active recovery envelope has been confirmed by an owner and has not been used for a recovery since". The value is set to 0:
  - by setup;
  - in the same transaction that makes a recovered password authoritative;
  - by device re-binding.

  It is set to 1 only by the confirmation transaction. Installations written by the Phase 2 head (`9746f35`) already follow this meaning: there, rotation set it to 0 and confirmation set it to 1. No migration is needed.
- **Pending recovery envelope:** a PNKE v2 recovery envelope file in `installation/recovery/` that the database does not reference. Format unchanged. Readers already reject it, because the envelope id and revision must equal `installation_info`. It is deleted at lock or at the next sign-in.
- **New file `parvnegar.lock`** in the data root: always empty. It exists only to be held open with `FileShare.None` (SESSION-SECURITY §6). No version marker is needed, because its content is never read.
- **Cross-edition:** `tools/Run-CrossEdition.ps1` must still be run, because the recovery and lock code changed. Result in PHASE-02-REVIEW-FOLLOWUP §13.

## 6. Phase 2 closure (2026-11-30): one additive file, no breaking change

- **New file `security/license-binding.json`:** format marker `PARVNEGAR-LICENSE-BINDING-V1`, exact keys `format`, `install_id`, `license_id`, `mac`, `max_revision`. The MAC is HMAC-SHA256 under a key derived with HKDF from the existing guard key (label `ParvNegar/v1/guard/license-binding`); no new primitive. A missing, unknown or tampered file is treated as absent. Installations created before this change get the file at their next sign-in. Older builds ignore it.
- **Database schema:** unchanged (schema 2). `installation_info.license_id` (written at setup since Phase 2) is now also checked at sign-in and recovery.
- **License format:** unchanged. The new `LicenseStatus.ForeignEntitlement` is a result value, not a file field.
- **Permissions:** the stored identifier `backup.create` is unchanged; it moved from the grantable list to the owner-only list, so an existing grant row is ignored.
- **Password blocklist:** an embedded resource, not a stored format. Version line `# version: 2`.

## 7. Phase 3A (2026-12-04): schema 3, marker V2, witness, backup layout v2

Documented in `docs/phase-03a/STORAGE-FORMAT.md`:
- database schema 3 (migration `0003`);
- installation marker V2 and generation directories;
- the generation witness;
- the staged `license.pnlic.pending`;
- backup layout v2 (PNBK wire format unchanged).

Phase 2 builds refuse schema 3 and marker V2 (tested with real Phase 2 binaries).

## 8. Phase 3B (2026-12-10): database schema 4

Migration `0004_school_management.sql` adds the school catalogs, annual enrollment values, guardians, the promotion journal and the year-correction table. Backup layout V2 and PNBK v1 are unchanged; archives record schema 4. Phase 3A and Phase 2 builds refuse schema 4. Details: `docs/phase-03b/STORAGE-FORMAT.md`.

## 9. Phase 04 (2026-12-11): database schema 5

Migration `0005_student_records.sql` adds assessment, seasonal status, visit and talent records tied to annual enrollments. Backup layout V2 and PNBK v1 are unchanged. New archives record schema 5. See the [Phase 04 storage and source contract](../phase-04/SOURCE-MODEL-MAP.md).
