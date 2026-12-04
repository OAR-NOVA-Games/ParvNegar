# Storage format changes in Phase 3A

Extends `docs/phase-01/STORAGE-FORMAT.md` and `docs/phase-02/STORAGE-CONTRACT-CHANGES.md`, which point here. Each change carries a version marker. Older readers refuse it (DOWNGRADE in CROSS-EDITION-EVIDENCE §3).

| Item | Version | Change |
|---|---|---|
| Database schema | **3** (`0003_generations_and_license_floor.sql`; migrations 1–2 unchanged and checksummed) | `installation_info`: `generation_id` (default `legacy`), `generation_number` (default 1), `license_max_revision`, `license_payload_sha256`, `license_floor_state`. New tables `rotation_operation`, `audit_segment`, `audit_catalog`. `audit_event.generation` (default 1) |
| Installation marker | **V2** `PARVNEGAR-INSTALLATION-V2` (exact keys `created_at`, `format`, `generation_id`, `generation_number`, `install_id`) | Written by the first rotation; it is the commit point. V1 stays valid for the legacy generation 1 |
| Generation directories | — | `installation/generations/<32 hex>/{data,accounts,recovery}`; staging `<id>.staging` (never selected) |
| Generation witness | **V1** `PARVNEGAR-GENERATION-WITNESS-V1` (`format`, `generation_id`, `generation_number`, `install_id`, `mac`, `op_id`) | `installation/generation-witness.json`, guard-key HMAC |
| Pending license | Same signed format | `license/license.pnlic.pending` (staged candidate) |
| Backup layout | **V2** `PARVNEGAR-BACKUP-LAYOUT-V2` (`meta/layout.json`); PNBK wire format **unchanged (v1)** | Entries `meta/layout.json`, `database/parvnegar.db`, `keys/lmk` (memory only). Excluded: licenses, device secrets, envelopes, other generations, journals, temp files |
| Audit segment encoding | `PNAS1`, `PNSD1` (keyless) | PHASE-03A-DESIGN §18.7 |

**Durability primitive:** `DurableFile.Replace` (write-through temp file, then `MoveFileExW(REPLACE_EXISTING | WRITE_THROUGH)` from kernel32; identical on net48 and net10, available on Windows 7). No new native dependency.
