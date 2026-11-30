# License reissue policy

Owner-approved principle: substantial hardware changes or a replacement PC require a **publisher-approved reissue**. Commercial reissue is approved manually by OAR NOVA, case by case, with **no automatic numeric limit** at this stage (owner decision, 2026-11-30). The commercial rules are the owner's: who qualifies, how often, and whether a fee applies. This document covers only the technical workflow.

## 1. When a reissue is needed

- The app shows the Persian `DeviceMismatch` message: 2 or more signals changed (DEVICE-BINDING §3), or the license belongs to another PC.
- The customer moves the installation to a replacement PC.
- The edition or architecture rights change: for example a license issued for Legacy only must now cover Modern as well.

## 2. Workflow

1. The customer generates a new activation request on the target PC (License page, or Workspace → مجوز). They send the `.pnreq` file and read out the confirmation code.
2. The publisher:
   - verifies the customer's entitlement and that the request is for the same customer;
   - finds the original issuance record (`license_id`, `customer_ref`);
   - records the reason for the reissue.
3. The publisher runs:
   ```
   ParvNegar.Issuer issue --request new.pnreq --key <key.pnsk> --customer-ref <same ref> \
       --license-id <original license id> --revision <previous + 1> --out reissued.pnlic --records <dir>
   ```
   The record is written with kind `license-reissue`. The same `license_id` and a higher `license_revision` make the history traceable.
4. The customer imports the new license. An invalid file never replaces a valid installed license. An initialized installation accepts only a revision of its own `license_id` that is not older than the one it knows (LICENSING-ARCHITECTURE §6a).

## 2a. Moving an installation to a different entitlement (migration)

A reissue **must keep** the original `license_id`. A license with a new `license_id` is refused by an initialized installation (`ForeignEntitlement`). If the publisher ever needs to move a school to a new entitlement (for example merged contracts), the supported procedure is:
1. the publisher issues a reissue under the **original** `license_id` (preferred), or
2. the Owner makes a portable backup (Owner-only), sets up a fresh installation with the new license and restores the backup there (Phase 6 restore).

There is no import path that silently re-initializes an installation, and no license can decrypt or reset school data.

## 3. School data after a replacement PC

A license reissue **never** decrypts or moves school data. Moving data to a new PC uses the backup and restore path (Phase 6), or the owner recovery path with device re-binding when the data folder is moved as a whole (RECOVERY-POLICY §4).

## 4. Revocation limits

The old PC keeps its old license offline (LICENSING-ARCHITECTURE §6). The policy relies on the customer agreement. The issuance records show which licenses were superseded.

## 5. Records

`issuance-records.jsonl` holds one canonical JSON line per issuance:
- kind, `license_id`, revision, `customer_ref`, `request_id`, `kid`, `issued_at`, editions and architectures;
- the **hashed** device claims.

Provisioning records hold the provisioning ID, owner username and the first 8 hex digits of the commitment, **never** the bootstrap code. Records belong to the publisher's protected storage, never to Git.
