# ADR-P3A-01: Key generations, marker commit and generation witness

- **Status:** Accepted, 2026-12-04 (owner decisions D-3A-01 and D-3A-02, with corrections).
- **Context:** an LMK rotation must switch the database, the envelopes and the generation together. NTFS offers one crash-atomic primitive: replacing one file by rename. A plaintext marker proves no freshness.
- **Decision:**
  - Each generation is a complete directory: legacy generation 1 in place, later ones under `installation/generations/<id>`.
  - The commit point is the atomic replace of `installation.json` (marker V2) with `MoveFileExW(REPLACE_EXISTING | WRITE_THROUGH)`.
  - A guard-key HMAC witness records the highest committed generation number. It detects a stale marker unless the witness itself is removed or forged.
  - The authority after unlock is the encrypted database of the selected generation (`installation_info`, `rotation_operation`).
  - Before the commit, a restart rolls back. After it, the process rolls forward.
- **Consequences:**
  - Phase 2 binaries cannot read marker V2 or schema 3, and fail closed.
  - Between the commit and retirement, a writer who can remove or forge the witness can revert the selection. Business operations are disabled in that window, and the window is bounded by retirement.
  - A full-folder rollback stays undetectable (T-05).
  - Power-loss durability is not claimed without VM qualification.
- **Alternatives rejected:**
  - replacing individual files (not atomic);
  - a directory swap (two renames);
  - a manifest with per-file hashes (equivalent, more bookkeeping).
