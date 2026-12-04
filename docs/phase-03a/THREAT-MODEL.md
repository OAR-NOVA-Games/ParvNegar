# Threat model (Phase 3A update)

Extends `docs/phase-02/THREAT-MODEL.md` (T-01 to T-27 still apply). This document replaces the proposed T-28 to T-33 in PHASE-03A-DESIGN §16.

| ID | Threat | Mitigation (implemented) | Residual risk |
|---|---|---|---|
| T-07 (updated) | A former insider kept an extracted LMK | LMK rotation re-encrypts the database under a fresh LMK; the old generation is deleted after the commit and the backup offer | Copies made before the rotation: backups, files, disk images. Before Phase 5 there are no attachments to re-key |
| T-28 | A crash leaves mixed generations | One marker commit; separate directories; restart rules (§18.3); 29 child-process kill tests | Physical power loss with lying disk caches (not qualified) |
| T-29 | Marker edited to select a retired or staging generation | Staging ids are never valid. The witness rolls a stale marker forward. The database must match the marker after unlock. G is deleted at R6. With a final-name target but no matching witness, the rollback fails closed | A writer who reverts the marker **and** removes or replays the witness inside the window from P7 to R6. No business data diverges in that window (business work disabled). A full-folder rollback (T-05) |
| T-30 | An old envelope, password or recovery key is used after a rotation or transfer | Different LMK; the database generation check; only the selected generation is searched; old files deleted at R6 | Copies of G taken before R6 |
| T-31 | Historical audit rows edited after a rotation | Sealed keyless segments plus an authenticated catalog | Holders of the current LMK |
| T-32 | License downgrade or conflict after anchor loss | Encrypted floor with payload identity, compare-and-set, repair state | Full-folder rollback; a floor lost before migration |
| T-33 | Snapshot corrupted by concurrent work during a rotation | Frozen source; `Demand` refuses all business work; data-root guard | — |
| T-34 | Lock or inactivity races the commit | Admission under the gate is the linearization point; lock before admission rolls back, after admission it cannot undo | — |
| T-35 | Cleanup deletes data outside the generation | Exact paths from authenticated rows; no reparse points; expected files only; unknown entries kept and reported | An administrator replacing directories between the check and the delete (a TOCTOU window under the installation guard) |
| T-36 | Old binary opens a newer installation | Phase 2 refuses schema 3 and marker V2 (tested with real Phase 2 binaries) | An administrator who restores a whole V1-era folder |
| T-37 | Backup leaks material or cannot restore | Allow-listed entries, LMK memory-only, restore verified before success is reported | Backups made earlier keep the previous generation's data and key (stated in the UI) |
