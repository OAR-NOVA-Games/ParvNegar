# LMK rotation architecture

**Consolidated document.** The normative text is PHASE-03A-DESIGN §3 (key hierarchy), §4.2 (steps), §6 (rekeying), §18.2–§18.4 (commit, durability, admission) and §18.11 (freeze). The superseded draft sequence is in `docs/phase-02/LMK-ROTATION-PLAN.md` §3; its corrections are §10 there, and §11 there points here.

## 1. Sequence as implemented (`SessionManager.Rotation.cs`)

| Step | Code | Durable effect |
|---|---|---|
| P0 | `BeginOperation`, under the gate | none: preconditions, single-use ticket, audit chain verified, free space ≥ 2 × (db + wal) + 64 MiB |
| P1 | same | `source` row and `lmk.rotation.begin` in G (one transaction); G frozen |
| P2 | same, under the gate | `wal_checkpoint(TRUNCATE)` with busy = 0; session connection closed; main file copied to `generations/<id>.staging/data/parvnegar.db.rekeying` |
| P2b | outside the gate | `EncryptedDatabase.Rekey` on the copy (DELETE journal, `PRAGMA hexrekey`) |
| verify | `VerifyRekeyed` | old key refused; integrity, foreign keys, migration checksums; `DatabaseDigest` equal to the source snapshot |
| P3 | `PrepareTarget` | one transaction in G′: generation identity, accounts, sealed audit, `target` row; then the Owner envelope, verified by unwrapping it against G′ |
| P4 | same | pending recovery envelope, verified by unwrapping it with RK′; the code is returned once |
| P5 | `ConfirmOperationRecoveryKey` | in G′: `recovery_confirmed = 1`, target `confirmed`; source and target rows compared |
| admission | same, under the gate | the linearization point (§18.4) |
| P6 | `Commit` | `generations/<id>.staging` renamed to `generations/<id>` |
| P7 | same | marker V2 replaced with `MoveFileExW(REPLACE_EXISTING \| WRITE_THROUGH)`; a failure is followed by a read-back |
| P7a | same | witness written |
| P8 | same | G′ opened from the marker path and verified; target `committed`, backup offer `pending`; session ended |
| offer | `CreateFreshBackup` / `DeclineFreshBackup` | the decision is persisted |
| R6–R7 | `TryRetire` | G deleted (§18.5); target `complete` |

## 2. Provider facts used (spike, `tests/ParvNegar.Storage.Tests/ProviderRekeyTests.cs`, 4/4 combinations)

- Copy-then-rekey preserves every row: the content digest is equal.
- The rekeyed copy refuses the old key and opens with the new one.
- The source file is unchanged and still refuses the new key.
- The cipher profile (`chacha20`) is preserved.
- A rollback journal with spilled pages contains no plaintext canary.
- A wrong old key changes nothing.
- A timed kill during the native rekey of a synthetic database with 150,000 student rows left a hot `-journal`: observed 3 of 3 times. That journal contained no plaintext, and the next Owner sign-in rolled back (`GenerationCrashTests.Kill_while_the_copy_is_being_rekeyed_…`). This is a timed kill, **not** a deterministic native fault point.
