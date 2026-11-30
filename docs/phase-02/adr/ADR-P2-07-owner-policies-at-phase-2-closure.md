# ADR-P2-07: Owner policies at Phase 2 closure

- **Status:** Accepted (owner decisions of 2026-11-30; implementation by engineering)
- **Context:** the Phase 2 review follow-up left five owner decisions open (O-MULTIOWNER, O-BACKUP-PERM, O-LIC-FOREIGN, O-ACL, O-PWLIST) and one plan (O-LMK-ROT). The owner decided them in the Phase 2 closure prompt.

## Decisions and how they are enforced

### 1. Single Owner
- Exactly one active Owner per initialized installation; any number of delegated administrators.
- `SetRole` never creates an Owner; re-enabling a disabled Owner record while an Owner is active is refused. Both raise `OwnershipTransferRequiredException`. The last-owner rule is unchanged.
- The dedicated ownership-transfer operation is **deferred** behind gate G-OWNER-TRANSFER. Its required properties (re-authentication, new credentials, pending → confirmed recovery key before the old one is invalidated, one transaction, sessions ended, privacy-minimized audit, kill tests) are in RECOVERY-POLICY §7.
- **Rejected alternative:** implementing transfer now. It needs the same crash-safety qualification as recovery-key rotation and could not be qualified inside the closure. Leaving unlimited promotion available was not allowed.

### 2. Owner-only full portable backup
- `backup.create` moves from the grantable list to the owner-only list. The stored identifier is unchanged, so an existing delegate grant row stays in the database but `Demand` ignores it (tested).
- Permission-scoped exports for delegates are a separate future design with their own identifier.

### 3. Entitlement binding
- `license_id` is already the stable entitlement identity (reissues keep it). It is preserved; **no license format change**.
- Authoritative binding: `installation_info.license_id` (encrypted database), checked at sign-in and recovery.
- Pre-unlock anchor: `security/license-binding.json` (`PARVNEGAR-LICENSE-BINDING-V1`), HMAC under an HKDF subkey of the existing DPAPI guard key. Missing or tampered: treated as absent and re-created at the next sign-in.
- New result `LicenseStatus.ForeignEntitlement`; `Superseded` now also uses the highest revision recorded in the anchor.
- **Rejected alternatives:**
  - a new signed lineage field in the license (breaking format change, not needed);
  - binding only through the installed license file (deleting the file would reset the binding);
  - storing the id in `installation.json` (strict exact-key format; changing it would break older readers).

### 4. "ParvNegar Users" group
- Protected DACL: SYSTEM and Administrators Full control, the local group Modify (by SID), the creating account Full control, explicit named entries kept, broad SIDs removed.
- The application resolves the group by name on the local machine, uses only a local-machine SID, never creates it and never changes membership. The administrator script does that (`-CreateGroup -AddMember`, `net.exe`, Windows 7 SP1+).
- Narrowing an existing root runs only while holding the installation-wide data-root lock (`AclOutcome.InUse` otherwise). The script refuses while `parvnegar.lock` is held.
- Tests use a synthetic SID (BUILTIN\Backup Operators as a stand-in) and never touch real Windows accounts or groups.

### 5. Versioned in-house blocklist
- `common-passwords.txt` version 2: exact entries plus `~stems`; Unicode-digit runs; ZWNJ-insensitive comparison; Persian ↔ Latin keyboard-layout transliteration. No third-party dataset, no network, no logging. Hash-set lookup, bounded by the embedded file.

### 6. LMK rotation
- Approved in principle for Phase 3A after a detailed engineering review; not implemented in Phase 2. Phase 3 splits into 3A (cryptographic lifecycle) and 3B (school data) (PHASE-03-PLAN).

## Consequences
- Development databases with a second Owner (from the old promotion) keep working; that Owner can be disabled or demoted and never re-enabled while another Owner is active.
- A foreign license can still be *copied* onto the disk, or imported before sign-in when an administrator deleted the anchor, but it can never unlock the installation.
- No new cryptographic primitive: HMAC-SHA256 and HKDF from `ParvNegar.Security`.
