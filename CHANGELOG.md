# Changelog

All notable changes. Versions follow Semantic Versioning once releases begin. No release has been published.

## [Unreleased] — Phase 2 (feat/phase-02)

### Added
- Offline licensing: strict canonical JSON, ES256-P1363 signed licenses and owner provisioning files, activation requests, 2-of-3 hardware binding (SMBIOS UUID, system-disk serial, MachineGuid), build-profile trust anchors.
- Publisher-only issuer tool (`tools/ParvNegar.Issuer`): encrypted signing-key files, issuance, reissue, provisioning, verification, privacy-minimized records.
- First-run owner provisioning with a separately delivered bootstrap code; crash-safe staged setup.
- Authentication: PNKE v2 envelopes bound to envelope id, revision and username; database-authoritative account checks; password policy (15–128, NFC, blocklist); persistent progressive throttling.
- Sessions: state machine, 15-minute inactivity lock, Windows lock/switch/suspend locks, single instance, protected operations re-authorized in the transaction.
- Owner and delegated-administrator accounts with deny-by-default permissions; last-owner protection.
- Owner recovery key with confirmation and rotation; recovery with device re-binding after a Windows reinstall.
- Security audit log (HMAC chain, bounded) and pre-unlock journal; schema 2 migration.
- Persian RTL screens for licensing, setup, recovery key, login/lock, password change, recovery, accounts, permissions, security, settings; Light and Dark themes; school logos and publisher mark.
- Protected ACL for a newly created data folder.
- Selective GitHub Actions CI with tested path mapping; issuer isolation gate; Light/Dark UI evidence flow; licensing checks in the cross-edition matrix and the compatibility kit.

### Review follow-up (2026-11-29)
- Fixed: recovery-key rotation could leave no valid recovery key after a crash. New keys are now pending until the owner confirms them, and a used key must be replaced before protected work (ADR-P2-06).
- Installation-wide exclusive data-root guard across Windows sessions and accounts, fail closed. The `Local\` mutex fallback was removed.
- Existing data roots are validated at start: junctions refused, inheritance and broad access narrowed or fail closed. Admin repair script added.
- Inactivity enforced at the authorization boundary; non-blocking lock from Windows events; running work rolled back at lock.
- A lower license revision never replaces the installed one.
- Commercial release gate (MSBuild target and output checker); `--smoke` is compiled out of Production builds.
- Child-process crash-safety tests (`tests/ParvNegar.FaultHost`), guard, lock and ACL tests.
- LMK rotation plan, password-blocklist evaluation, release-gate document, compatibility-kit manual security checks.

### Phase 2 closure (2026-11-30, owner decisions)
- Single Owner: a role change never creates an Owner; a disabled Owner cannot be re-enabled while another is active. Ownership transfer is deferred behind gate G-OWNER-TRANSFER.
- Full portable backup (`backup.create`) is Owner-only; legacy delegate grants are ignored.
- License entitlement binding: an initialized installation accepts only revisions of its own `license_id` (`ForeignEntitlement`); sign-in and recovery check `installation_info.license_id`; MAC-protected pre-unlock anchor `security/license-binding.json`.
- Data-folder ACL: local group "ParvNegar Users" with Modify (by SID); narrowing only under the data-root lock; admin script creates the group and adds members, refuses while ParvNegar runs.
- Versioned in-house password blocklist (version 2): Persian, Finglish and English stems, Unicode digit runs, Persian/Latin keyboard-layout checks, ZWNJ-insensitive comparison.
- Phase 3 plan split into 3A (LMK rotation, cryptographic lifecycle) and 3B (school data). ADR-P2-07.

## Phase 1 (merged into main, 853dc56)

### Added
- Solution foundation: central package management with exact versions and lock files, SDK pin, sequential build and test scripts for net10.0-windows/net48 × x64/x86.
- Domain foundation: SchoolProfile, AcademicYear (Mehr–Khordad), GradeLevel, Classroom, Student, Enrollment, promotion planner with idempotency and conflict report, Persian search keys.
- Security library: HKDF-SHA256, bounded Argon2id, AES-256-GCM, chunked AEAD stream format, LMK key envelopes (password+device, recovery key), DPAPI LocalMachine device secret.
- Encrypted storage: SQLite3 Multiple Ciphers (ChaCha20-Poly1305) connection factory with provider verification, WAL, temp_store=MEMORY, foreign keys, transactional checksummed migrations, schema 1.
- Portable backup format PNBK v1 with authenticated header, encrypted manifest and staged restore.
- WPF development shell: Persian RTL, embedded Vazirmatn, approved brand assets, Start/About/Exit, smoke mode with screenshots, timing and memory.
- Tools: cross-edition interop matrix, isolated compatibility checks, compatibility kit, native PE import check, repository hygiene check.

### Not included (later phases)
- Licensing, authentication, student forms, attachments UI, PDF/print engine, document preview, installer.
