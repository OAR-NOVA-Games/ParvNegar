# LMK rotation plan

Status: **Approved in principle for Phase 3A** by the owner on 2026-11-30 (O-LMK-ROT), subject to a detailed engineering review before Phase 3A starts (O-PHASE3A). Written 2026-11-29. **Nothing in this document is implemented in Phase 2.** ParvNegar never rotates the LMK of an existing installation automatically.

## 1. Why rotation is needed, and what it cannot do

- **The problem:** a person who once held a valid envelope and password, or the recovery key, could have extracted the LMK while authorized (threat T-07).
- **What deletion does not do:** deleting that person's envelope stops future *unlocks through the application*. It does **not** revoke an LMK that was already extracted. Such an LMK still opens:
  - the current database;
  - every attachment;
  - every audit chain;
  - every backup made under that LMK.
- **What only rotation does:** generate a new LMK, re-encrypt everything that the old LMK protects, and re-wrap the new LMK for the accounts that keep access. Data that was copied before the rotation stays readable to whoever copied it. That includes backups, database copies, and attachments exported earlier.

## 2. When rotation is triggered (owner-initiated only)

- An owner or delegate leaves on bad terms, or is suspected of having copied files.
- A recovery key may have been exposed.
- A device was stolen while unlocked.
- On demand, from the Security page, by an owner, after re-authentication.

The operation needs the owner's current password. It runs with the exclusive data-root guard held, and only while no other session exists (the guard already ensures that).

## 3. Steps (crash-safe; the same pattern as the Phase 2 follow-up recovery-key design)

> **Superseded in part (owner review, 2026-12-01).** Steps 5–6 below retire the previous recovery envelope and `parvnegar.db.pre-rotation` **before** the new recovery key is shown and confirmed. That order is not acceptable. The table is kept as the historical draft. §10 lists the required corrections, and the Phase 3A design must satisfy them before any implementation starts.

| # | Step | Durable state after the step | If the process dies here |
|---|---|---|---|
| 0 | Re-authenticate the owner. Write the `lmk.rotation.begin` audit event and a rotation journal `rotation.json`: new LMK id, old LMK id, phase. The journal is HMAC-ed with the **old** audit key. | Journal says `prepare` | Next start: delete the partial new files and the journal. The old LMK is still authoritative. |
| 1 | Generate LMK'. Write a **pending** recovery envelope under a newly generated recovery key, and new account envelopes for each account that keeps access. Owners get envelopes from their passwords at this step. Delegates have no password present, so their envelopes are removed and they must be reset (re-enrolment, as in device re-binding). | Pending files that the database does not reference | Same as step 0 |
| 2 | Copy the database to `parvnegar.db.rotating` and `PRAGMA rekey` the copy to DBK' = HKDF(LMK'). Verify that the copy opens under DBK' and passes `integrity_check`. | Old DB untouched; rotated copy complete | Delete the copy; restart from step 1 |
| 3 | Inside the rotated copy, in one transaction: switch `installation_info` and the `account` envelope ids/revisions to the step-1 files; set `lmk_generation` + 1; start a **new audit chain** under AuditKey'. The first event of the new chain carries the final MAC of the old chain (chain transition). | Rotated copy is self-consistent | Same as step 2 |
| 4 | Phase 5 onward: re-wrap every attachment DEK under AttachmentKey'. Attachment content is never re-encrypted. Progress is kept in the rotated copy. | Partial; resumable | Resume from the recorded progress, or discard the copy |
| 5 | **Commit point:** atomically replace `parvnegar.db` with the rotated copy (File.Replace, keeping `parvnegar.db.pre-rotation`). Then write journal phase `committed`. | New DB authoritative | Next start: journal `committed` or the new DB opens under the new envelopes; finish steps 6–7 |
| 6 | Delete the old envelopes, the old recovery envelope and `parvnegar.db.pre-rotation`. Show the new recovery key once. The owner must confirm it before any protected work (pending/confirmed, RECOVERY-POLICY §5). | Clean | Cleanup repeats at the next sign-in |
| 7 | Write the `lmk.rotation.complete` audit event (new chain). Recommend a fresh backup. | — | — |

**Invariant:** before the commit point, the old LMK, envelopes and recovery key are authoritative and unchanged. After it, only the new ones are. A rotation can therefore never leave the installation with no working owner password or no working recovery key.

## 4. Revoked accounts

An account that is disabled or deleted before the rotation gets no envelope for LMK'. Accounts that keep access but whose passwords are not available at that moment (delegates) are re-enrolled with temporary passwords. This is the same mechanism as device re-binding, and it is already tested.

## 5. Backups

- Backups made before the rotation stay encrypted under their own BAK and passphrase. They contain the **old** LMK material, so they remain a disclosure channel for anyone who holds a copy and the passphrase.
- Restoring an old backup restores the old LMK. The restore UI (Phase 6) must warn about this and must offer an immediate rotation after the restore.
- After a rotation, the owner should create a new backup and destroy the old ones physically. The application cannot do that.

## 6. Interaction with other mechanisms

- **Recovery key:** always rotated together with the LMK, through the pending → confirmed flow.
- **Device secret:** unchanged. A device re-binding and an LMK rotation are independent and must not run at the same time; the exclusive guard and the journal prevent this.
- **Audit:** the old chain stays verifiable only under the old audit key. The chain-transition event records the last old MAC, so continuity is provable while the old key is still known. After the commit point, the old chain is kept read-only as a historic record.

## 7. Scope and acceptance criteria

- **Phase that implements it:** **Phase 3A** (cryptographic lifecycle), before Phase 3B (school, year, classroom and student management) and before any real student record is accepted for operational use (PHASE-03-PLAN §0, §2). Attachment-DEK re-wrapping (step 4) and per-document keys are added and tested in **Phase 5**, together with attachments.
- **Acceptance criteria:**
  1. Child-process kill tests at every step boundary (the same fault-host pattern as `CrashSafetyTests`).
  2. After a completed rotation, the old LMK opens neither the database nor any re-wrapped attachment DEK.
  3. No plaintext LMK, recovery key or password on disk (file scan).
  4. Disabled or deleted accounts have no envelope.
  5. The cross-edition test: a rotated installation opens in all four builds.
  6. A format version bump and a STORAGE-FORMAT update for the new fields (`lmk_generation`, rotation journal).
- **Not claimed:** protection of data that was copied before the rotation, or protection against an administrator who restores a full-folder snapshot taken before it.

## 8. Rewrapping versus re-encryption (key-compromise response)

| Response | What changes | Revokes an extracted LMK? | When to use |
|---|---|---|---|
| **Rewrap** | New envelopes (new password, new device secret, new recovery key) around the **same** LMK | **No.** Anyone who copied the LMK, or the database plus the LMK, still reads everything | A password or recovery key may be known, but the LMK itself was never exposed (no unlocked session in hostile hands) |
| **Re-encrypt (rotation)** | New LMK; database rekeyed; every envelope and the recovery key replaced; later, attachment DEKs re-wrapped (Phase 5) | Yes, for data still on this installation. Never for copies taken before (backups, exported files, disk images) | A former insider, a stolen unlocked device, malware during a session, or any doubt |

Phase 2 already provides rewrapping (password change, delegate reset, recovery-key rotation, device re-binding). Phase 3A adds re-encryption.

## 9. Phase 3A qualification list

The detailed engineering review must confirm, and Phase 3A must test: encrypted database rekeying; account-envelope replacement; credential re-enrolment; recovery-envelope transitions; audit-chain continuity across the key change; revoked-account behaviour; interrupted-rotation recovery (child-process kill at every step); cross-edition compatibility; old-backup limitations. See PHASE-03-PLAN §2.

## 10. Required design corrections before Phase 3A (owner review, 2026-12-01)

Design review only. Nothing is implemented. The detailed Phase 3A implementation prompt follows separate owner approval.

**Defect in the §3 draft.** Step 6 deletes the old recovery envelope and `parvnegar.db.pre-rotation` before the new recovery key is presented and confirmed. If the process stops, or the owner never records the new key, between the commit point and the confirmation, the installation has no established recovery path. Its only full pre-rotation copy is also gone.

The redesigned sequence must have these properties:

1. **Recovery path always established.** At every durable state, the owner holds at least one usable recovery mechanism that was confirmed earlier: the old recovery key for the old generation, or the new key after confirmation.
2. **Confirm before retiring.** The new recovery key is shown and confirmed (pending → confirmed, RECOVERY-POLICY §5) **before** anything irreversibly retires the previous recovery path: the old recovery envelope, or the material that lets it open the installation.
3. **Restart rule per durable transition.** Every durable step has an explicit restart rule (roll back, roll forward, or wait for confirmation), written as a table like §3 and tested with child-process kills at each boundary.
4. **Journal verification across the key change.** The rotation journal is authenticated under the old audit key. It must stay verifiable at every stage where it is read, including after the commit point. Either the old key stays derivable until cleanup, or the journal is re-authenticated under the new key in a recorded transition.
5. **Coordinated switch.** Database replacement, envelope publication and the LMK generation switch are coordinated. No state may exist in which the authoritative database expects envelopes that are not yet published, or published envelopes reference a database that is not authoritative.
6. **No mixed SQLite files.** Old and new databases each have their own WAL and SHM files. A replace operation must never combine the old database with the new database's `-wal`/`-shm`, or the reverse: checkpoint and close before the replace, use distinct names, and delete stale sidecar files under the journal's control.
7. **Meaningful audit history.** The pre-rotation audit chain stays verifiable after the rotation. Example: the chain-transition event carries the old chain's final MAC, and the old audit key, or a verification commitment, is retained where the owner can still verify the old chain.
8. **Cleanup never destroys the only recoverable copy.** Old-key material and `parvnegar.db.pre-rotation` are removed only after the new generation is confirmed: new recovery key confirmed, new database verified, and a recommended fresh backup offered.
9. **Revoked accounts get nothing.** Disabled or deleted accounts never receive envelopes for the new LMK, including on any re-try or roll-forward path.

**Phase 5 (attachments).** Separate two operations:

- **Ordinary attachment-key rewrapping:** existing per-document DEKs are wrapped under the new AttachmentKey'. This is enough when only the wrapping key is in doubt.
- **Compromise-response re-encryption:** if the previous DEKs may have been extracted, rewrapping does not help. Each document is re-encrypted under a **fresh** DEK.

Neither operation revokes files, database copies or backups that were copied before the rotation. ParvNegar never claims that it does.

## 11. Phase 3A detailed design (2026-12-04)

The detailed redesign is `docs/phase-03a/PHASE-03A-DESIGN.md` (status: proposed, waiting for owner review). It replaces the §3 step table:
- generation directories and one atomic marker replace as the commit point;
- recovery-key confirmation before the commit;
- the authenticated rotation journal kept inside the old and new encrypted databases;
- keyless sealed audit segments.

Its §12 traces each property of §10 above to the design.
