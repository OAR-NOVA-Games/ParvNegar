# Phase 3A detailed design: LMK generations, rotation, ownership transfer, audit generations and license revision floor

Status: **Approved by the owner on 2026-12-04, with mandatory corrections** (D-3A-01 to D-3A-10, design-approval prompt). The corrections are in **§18 (amendment)**, which supersedes any contradicting text in §1–§17. Superseded passages are marked inline.

- Date: 2026-12-04
- Baseline: `main` at `9cc5a1ce10c21fbab876718ed4f49c9fb0f53330`
- Branch: `feat/phase-03a`

This document supersedes the step table in LMK-ROTATION-PLAN §3. It satisfies the nine properties in LMK-ROTATION-PLAN §10 (see the trace in §12). It also covers the design-gate deliverables requested in prompt §7:
- state-transition table;
- key hierarchy and lifecycle;
- threat-model update;
- storage and migration;
- recovery and restart matrix;
- ownership-transfer sequence;
- license revision floor;
- audit history;
- test and qualification plan.

Decisions that need the owner are marked **[OWNER]** and listed in §15.

## 1. What the current code does (inspected, not assumed)

| Area | Current behaviour (source) | Consequence for Phase 3A |
|---|---|---|
| File layout | Fixed paths: `installation/data/parvnegar.db`, `installation/accounts/<id>.pnke`, `installation/recovery/<id>.pnke`, `installation/device.pnds`, `installation/installation.json` (`InstallationLayout`, `Infrastructure.cs`) | Two generations cannot coexist in the current layout without name collisions, including the SQLite `-wal`/`-shm` sidecars |
| Authority | Pre-unlock files only locate an envelope. After unlock, `installation_info` and `account` decide envelope id and revision (`OpenAndValidate`) | The authoritative record already lives in the encrypted database. Phase 3A keeps this rule |
| Envelope binding | PNKE v2 binds install id, account id, envelope id, revision and username hash. The LMK is the payload | An envelope of generation G cannot open generation G′, because G′ uses a different LMK. Phase 3A also checks the generation in the database |
| Rekey | `EncryptedDatabase.Rekey`: `journal_mode=DELETE`, `PRAGMA hexrekey`, back to WAL. It is never called in production | Must be qualified on the pinned SQLite3MC 2.7.1 (§6.3) |
| Audit | One HMAC chain under `HKDF(LMK, "ParvNegar/v1/key/audit")`, with an anchor for pruning (`AuditLog.cs`) | Rotating the LMK changes the audit key. Historical verification needs a new mechanism (§8) |
| Recovery key | Pending envelope, then a confirmation transaction; the previous key stays valid until then (ADR-P2-06) | Rotation reuses the pending/confirm protocol, but across generations (§5) |
| License floor | `security/license-binding.json` (guard-key HMAC) holds `max_revision`. The database holds only `license_id` | A schema-3 column makes the floor authoritative (§9) |
| Crash tests | `FaultPoints` (`[ThreadStatic]` internal hook) and a `ParvNegar.FaultHost` child process that kills itself at a named point | Phase 3A adds named points at every durable transition (§12, §14) |
| Atomic files | `AtomicFile.Write`: write-through temp file, then `File.Replace` or `File.Move` | One file can be replaced atomically. Several replacements are **not** a transaction (prompt §7) |

## 2. Coordinated commit mechanism: options and recommendation

Rotation must switch three things together: the database, the envelopes and the generation. NTFS gives exactly one primitive that is atomic across a crash: renaming one file over another (`MoveFileEx` with `MOVEFILE_REPLACE_EXISTING`). Replacing a database file and then several envelope files is not atomic.

| Option | How it commits | Assessment |
|---|---|---|
| A. Replace individual active files (LMK-ROTATION-PLAN §3 draft) | `File.Replace` of `parvnegar.db`, then the envelopes one by one | **Rejected.** Every crash between replacements leaves a mixed state: a new database with old envelopes, or the reverse. SQLite sidecars of the old file can pair with the new file. This violates §10.5 and §10.6 |
| B. Rename a whole directory over the live directory | Prepare `installation.next/`, rename `installation/` aside, rename `installation.next/` into place | **Rejected.** That is two renames, not one. Between them there is no live directory, so the recovery logic needs extra rules. A directory rename also fails while any file inside it is open (antivirus, indexer) |
| **C. Generation directories plus one commit pointer (recommended)** | Each generation is complete in its own directory `installation/generations/<generation-id>/`. The marker `installation/installation.json` names the active generation. **The commit is one atomic replace of the marker** | Only one file changes at the commit point. Old and new generations have different paths, so their sidecar files can never mix. Before the commit, the old generation is untouched and authoritative. After it, the new one is. Older builds cannot read the new marker format and fail closed (downgrade protection, §10.3). Crash-safe by construction |
| D. A manifest file listing every active file with its hash | Replace the manifest atomically; readers follow it | Equivalent to C, but with per-file paths and hashes to keep in sync. C names one directory instead, which is simpler and needs no hash bookkeeping |

**Recommendation: option C.** The marker is the **selector**, not the authority:
- It is plaintext and could be edited by a local administrator.
- After unlock, every selection is re-checked against the encrypted database: install id, generation id, generation number and envelope binding (§4.4).
- A marker that disagrees with the database fails closed with a Persian recovery message.

## 3. Key hierarchy and lifecycle

### 3.1 Hierarchy (labels unchanged, no new primitive)

```
LMK_g  (256 random bits per generation g; never derived from LMK_{g-1})
 ├─ HKDF "ParvNegar/v1/key/database"    → DBK_g   (SQLite3MC key of generation g)
 ├─ HKDF "ParvNegar/v1/key/attachments" → AK_g    (Phase 5)
 └─ HKDF "ParvNegar/v1/key/audit"       → AUK_g   (audit chain of generation g)

LMK_g is wrapped by:
  PNKE v2 kind 1 (password + device) per account, in generations/<g>/accounts/
  PNKE v2 kind 2 (recovery key), one active, in generations/<g>/recovery/
  PNBK backup key entry keys/lmk (backups made while g was active)
deviceSecret (device.pnds): shared by all generations; changes only on device re-binding
```

- The labels stay `v1`. The generation is not mixed into the HKDF info, because each LMK is fresh random. Two generations never share an LMK, so their derived keys are independent.
- No old LMK is retained under the new LMK (prompt §8). Historical audit verification uses keyless commitments instead (§8).

### 3.2 Lifecycle per rotation

| Key | Created | Retired (deleted from disk) | Never |
|---|---|---|---|
| LMK_{g+1} | Rotation preparation, in memory only | — | Written unwrapped; derived from LMK_g |
| Envelopes of g | Earlier | Retirement step R6 (§4.2), after the commit | Deleted before the new recovery key is confirmed and the commit is durable |
| Recovery envelope of g | Earlier | R6 | Retired while it is the only confirmed recovery path |
| Envelopes of g+1 | P3 (owner), on re-enrolment (delegates) | Next rotation | Created for disabled or deleted accounts |
| Recovery key of g+1 | P4, shown once | Next rotation, recovery or transfer | Persisted in plaintext, logged, put on the clipboard |
| AUK_g | Derived while unlocked | Discarded from memory after its chain is sealed (§8) | Stored |

## 4. Durable layout and state machine

### 4.1 Layout (schema 3, marker V2)

```
installation/
  installation.json          marker V1 (legacy, generation 1 in place) or V2 (selects a generation)
  device.pnds  [device.pnds.new]
  data/ accounts/ recovery/  legacy generation-1 files (V1 marker only; retired by the first rotation)
  generations/
    <gen-id>/                complete generation: data/parvnegar.db(+-wal,-shm), accounts/, recovery/
    <gen-id>.staging/        a generation being prepared; never selected by any marker
```

Marker V2 (canonical JSON, exact keys):

```
{ "created_at", "format": "PARVNEGAR-INSTALLATION-V2", "generation_id", "generation_number", "install_id" }
```

- **Readers:**
  - Phase 3A reads V1 (legacy layout, generation 1) and V2.
  - Phase 2 builds accept only V1 with exact keys. They report `InvalidInstallation` and touch nothing, so they fail closed.
- **The first rotation replaces V1 with V2.** That replacement is the commit point.
- **Staging directories** end in `.staging`. A marker can never name one, because the reader rejects any generation id that contains a dot.

### 4.2 Rotation steps and durable states

Notation: G is the active generation, G′ the staging generation and op the operation id (random GUID). "OLD-DB" is G's database and "NEW-DB" is G′'s.

| # | Step | Durable state after the step |
|---|---|---|
| P0 | Preconditions (§4.3); owner re-authenticates (password + device); `rotation.begin` audit event | S0 Idle (nothing durable changed except the audit event) |
| P1 | In OLD-DB, one transaction: insert `rotation_operation(op, role='source', state='preparing', old=G, new=G′, kind)` and the audit event. From now on OLD-DB is **frozen** (§4.5) | **S1 Preparing** |
| P2 | `wal_checkpoint(TRUNCATE)` on OLD-DB; close every connection; check free space; copy the main database file (ciphertext) to `G′.staging/data/parvnegar.db.rekeying`; open it with DBK_G in DELETE journal mode; `PRAGMA hexrekey` to DBK_G′; close; verify (§6.4); rename to `parvnegar.db` inside the staging directory | S1, plus a verified staging database |
| P3 | Inside NEW-DB, one transaction:<br>• `installation_info`: generation id G′, number n+1, `recovery_confirmed=0`;<br>• insert `rotation_operation(op, role='target', state='prepared')`;<br>• owner gets a new envelope id and revision;<br>• every other account: `envelope_id=NULL`, `must_change_password=1` (re-enrolment); disabled and deleted accounts get no envelope;<br>• seal the audit chain of G and start the chain of G′ (§8).<br>Then write the owner envelope for G′ into `G′.staging/accounts/` (write-through) | S1, plus a complete staging generation that is not yet confirmed |
| P4 | Generate the recovery key RK′ and write its pending envelope into `G′.staging/recovery/`. NEW-DB references it as pending: id and revision stored, `recovery_confirmed=0`. **Show RK′ once** | **S2 Awaiting confirmation** |
| P5 | Owner types the last group. Inside NEW-DB, one transaction: `recovery_confirmed=1`, `rotation_operation(target).state='confirmed'`, `recovery.key_confirmed` audit event | **S3 Confirmed, not committed** |
| P6 | Rename `G′.staging` to `G′` (one directory rename; nothing inside is open) | S3′ (same rules as S3) |
| **P7** | **Commit:** write marker V2 naming G′ (n+1) to a temp file with write-through; `MoveFileEx(REPLACE_EXISTING \| WRITE_THROUGH)` over `installation.json` | **S4 Committed.** G′ is authoritative |
| P8 | Open NEW-DB with LMK_G′ and verify that the marker equals `installation_info`. Then, in one transaction: `rotation_operation(target).state='retiring'` and `lmk.rotation.complete` audit event (outcome `committed`). End the session. **Only now** does the UI report success | **S5 Retiring** |
| R6 | Delete G (the directory, or the legacy `data/`, `accounts/`, `recovery/`) under the control of the authenticated `retiring` row in NEW-DB. Delete the stale sidecars of G | S5 (idempotent) |
| R7 | In NEW-DB: `state='complete'` | **S6 Complete** (= S0 for the next rotation) |

### 4.3 Preconditions (all checked at P0, and again at P1 inside the transaction)

- The caller is the single active Owner, re-authenticated within the last 2 minutes **[OWNER: window]**.
- The installed license is valid and matches `license_id` and the revision floor (§9).
- `recovery_confirmed = 1` for G. A rotation never starts while the current recovery key is unconfirmed. Otherwise no established recovery path would exist.
- No other `rotation_operation` row is open in OLD-DB.
- No pending `device.pnds.new`, no pending license import and no restore staging exist.
- The exclusive data-root guard is held (always, for the SessionManager lifetime). There is exactly one session: the owner's own. Delegates cannot be signed in, because the application is single-session per process and the guard excludes other processes.
- Free space ≥ 2 × (database + WAL) + 64 MiB on the data volume (§6.2).

### 4.4 Verification after unlock (every sign-in)

> **Superseded in part by §18.1:** the marker is a locator only. Freshness comes from the generation witness and the authenticated target row.

Sign-in follows the marker, then requires all of the following. Any mismatch → `GenerationMismatch`: fail closed, Persian message, audit event in the pre-unlock journal.

- `installation_info.install_id` = marker install id;
- `installation_info.generation_id` = marker generation id;
- `generation_number` = marker number;
- the envelope binding equals the account row (existing rule).

### 4.5 Frozen source database

While OLD-DB holds an open `source` row:
- only the Owner can sign in, and only into the **maintenance state** (`AppState.SecurityMaintenance`);
- delegates are refused with a Persian maintenance message, and nothing is written;
- `Run`/`Demand` refuse every business permission.

This keeps the snapshot copied at P2 equal to the source for the whole operation, including across restarts.

### 4.6 State table (prompt §7 columns)

> **Superseded by §18.3.** That section is the authoritative state table. This table is kept as the reviewed draft: it relied on the source row after the commit, and it let delegates resume at S5.

| State | Authoritative DB | Authoritative envelopes | Valid owner credential | Established recovery | Journal authentication | Permitted operations | Restart rule | Cancel | Lock or sign-out |
|---|---|---|---|---|---|---|---|---|---|
| S0 Idle | G | G | Owner password + device (G) | RK_G (confirmed) | — | All (per role) | — | — | Normal |
| S1 Preparing | G (frozen) | G | Owner (G) | RK_G | `source` row inside OLD-DB (AEAD under DBK_G) | Owner: resume or cancel only. Delegates: refused | **Roll back** at the next owner sign-in: delete `G′.staging`, delete the `source` row (audit `lmk.rotation.failed`, outcome `rolled-back`) | Same as restart | Same as restart (lock cancels at the next safe point) |
| S2 Awaiting confirmation | G (frozen) | G | Owner (G) | RK_G (RK′ shown, not yet valid) | `source` in OLD-DB; `target` (prepared) in NEW-DB (AEAD under DBK_G′) | Owner: confirm or cancel | **Roll back.** RK′ is no longer on screen and was never valid; the owner keeps RK_G | Roll back | Roll back |
| S3 / S3′ Confirmed, not committed | G (frozen) | G | Owner (G) | RK_G (RK′ confirmed in staging only) | Both rows; `target` = confirmed | None. P6–P7 run immediately without user interaction | **Roll back** **[OWNER: or roll forward, §4.7]**. The UI has not reported success. The restart screen states that RK_G stays valid and RK′ must be destroyed | — | — |
| S4 Committed | **G′** | G′ (owner only; delegates pending re-enrolment) | Owner password + device (G′) | **RK′ (confirmed before commit)** | `target` row in NEW-DB (G′) | Owner: P8 then normal. Delegates: refused until P8 completes | **Roll forward:** at the next owner sign-in, run P8, R6 and R7 | Not offered | Finishes P8 at the next sign-in |
| S5 Retiring | G′ | G′ | Owner (G′) | RK′ | `retiring` row in NEW-DB | All (per role); re-enrolled delegates | **Roll forward:** repeat R6 (idempotent) and R7 at the next sign-in by any account | — | Normal |
| S6 Complete | G′ | G′ | Owner (G′) | RK′ | `complete` row | All | — | — | Normal |

**Failure and tamper handling, in every state:**
- An unparseable marker, an unknown generation id, a generation directory that does not exist, a database whose generation id differs from the marker, two open `source` rows, a `target` row without a matching `source` row, or an op id mismatch → **fail closed**:
  - `AppState.InvalidInstallation` plus a Persian recovery message;
  - nothing is deleted;
  - no empty database is created (`EncryptedDatabase.Open` already refuses a missing file).
- Cleanup runs only from an authenticated row:
  - `G′.staging` is deleted only when OLD-DB (authenticated) holds the `source` row for that op;
  - G is deleted only when NEW-DB (authenticated) holds `retiring` or `complete` for that op and the marker names G′.
- Unknown directories under `generations/` are never deleted automatically. They are reported (`security.failure`).

### 4.7 Roll back or roll forward at S3 **[OWNER]**

> **Decided (D-3A-02): roll back** before the marker commit, including S3 and S3′. Roll forward after it. See §18.3.
>
> **Amended (D-3A-11, 2026-12-10):** in S3′ without a verifiable witness the rollback is not safe and is never chosen. Only explicit dual-key forward completion is allowed. See §18.13 and ADR-P3A-05.

- **Recommended: roll back.** The commit point is the marker replace (P7), and that is the only rule.
  - S3 lasts one directory rename and one file replace with no user interaction, so the window is very short.
  - Rolling back is always safe: RK_G is still valid, and the UI never showed success.
- **Alternative: roll forward when NEW-DB records `confirmed`.**
  - Verifying that record needs LMK_G′, which only the staging owner envelope opens.
  - For an ownership transfer, that is the *recipient's* password, so the outgoing owner could not complete it.
  - This adds a second unlock path and a pre-unlock dependency on staging files. Not recommended.

### 4.8 Cancellation and locks during rotation

> **Superseded by §18.4** (commit admission is the linearization point; no step proceeds after an invalidation that wins the admission race).

- **Cancel** is available in S1 and S2. It rolls back immediately, with the same code path as a restart.
- **Inactivity, Windows lock or suspend:**
  - The UI hides at once, as it does today.
  - The worker stops at the next safe point (between steps) and rolls back.
  - The longest indivisible step is the native `hexrekey`. Its duration is measured in the performance plan (§14).
  - A lock in S3 does not interrupt P6–P7. These are quick, and rolling back would discard a confirmed key; the restart rule still applies if the process dies.
- **No success message before P8.** P8 means the marker is replaced, NEW-DB is re-opened from the marker path and verified, and the `retiring` row is committed.

## 5. Recovery-key transition across generations

- RK′ is 256 random bits, shown as the existing 55-character typed code (LICENSE-FORMAT §6). It wraps LMK_G′ only.
- **Before P7, RK′ cannot open anything authoritative,** because its envelope lives in staging. RK_G stays the established path (property §10.1).
- **Confirmation is bound to the session and op id:**
  - the expected last group is held in memory by the rotation session, never by the UI;
  - the transaction checks the `target` row (op id, state `prepared`) and the pending envelope id and revision.
- **A restart before P5 loses RK′.** The rotation rolls back, and the owner starts again. RK_G is never invalidated silently.
- **Recovery with RK_G after S4 fails.** It opens only the retired G, and `RecoverOwner` follows the marker to G′. If G still exists (before R6), RK_G opens G's recovery envelope, but G's database is not the marker's generation, so the attempt is refused (`GenerationMismatch`). Tested.
- **Fresh backup offer.** At S5 the success screen offers a fresh encrypted backup.
  - Phase 3A offers it through the existing `BackupArchive` with a minimal owner-only dialog: passphrase twice, target folder, progress.
  - The full backup and restore UI remains Phase 6. **[OWNER: confirm the minimal dialog, or text guidance only]**
  - R6 runs after the offer is accepted or declined (property §10.8).

## 6. Encrypted database rekeying

### 6.1 Snapshot

1. P1 freezes OLD-DB.
2. The session connection is the only connection (pooling off). P2 runs `wal_checkpoint(TRUNCATE)`, then closes it.
3. Only the main file is copied, after the checkpoint succeeds with `busy = 0` (checked). This prevents mixing with `-wal`/`-shm`: the copy has no sidecars, and the rekeying copy lives in another directory.

### 6.2 Disk space and I/O failures

- **Free-space check:** `DriveInfo.AvailableFreeSpace` before P2. Disk-full, access-denied and sharing violations at any step are handled as follows:
  - the step fails;
  - the in-memory state goes to roll back;
  - the staging directory is removed;
  - the Persian message names the cause class (space, access or busy) without paths or exception text.
- **Cleanup failure:** if a staging file cannot be deleted, it stays under `.staging`. It is never selected, and the next sign-in retries the deletion.

### 6.3 Provider behaviour to verify (spike before implementation, results recorded)

- On the pinned SQLite3MC 2.7.1 with the chacha20 profile, `PRAGMA hexrekey`:
  - rewrites every page;
  - in DELETE journal mode, writes its rollback journal encrypted.
  - **Test:** scan the `-journal` and every staging file for synthetic canaries and key bytes.
- After the rekey, `PRAGMA cipher`, `kdf_iter` and `legacy` still read back the profile values.
- After the rekey, DBK_G fails with `DatabaseKeyException` and DBK_G′ opens.
- A process kill during `hexrekey` leaves a staging file that is discarded. OLD-DB is untouched, because the source is never rekeyed in place.
- **Alternative evaluated: `VACUUM INTO` a keyed target.**
  - It produces a compact copy in one pass.
  - How SQLite3MC applies the target key needs URI parameters, and that behaviour is less documented.
  - **Recommendation:** use copy-then-rekey, the existing qualified API, and record the `VACUUM INTO` result from the spike only as evidence.

### 6.4 Verification of the new database (before P3 commits anything)

- Opens with DBK_G′; the old key is refused.
- `PRAGMA integrity_check` returns `ok`; `PRAGMA foreign_key_check` returns empty.
- `schema_migrations` rows and checksums are identical to the source.
- Row counts per table equal the counts read from OLD-DB before P2. The audit head sequence and MAC are equal.
- Synthetic canary rows (tests only) read back unchanged.
- The header is not the plain SQLite header (existing check).

### 6.5 Migration (schema 3, `0003_generations_and_license_floor.sql`; migrations 1–2 unchanged)

> **Superseded in part by §18.6.** The legacy generation id is the literal `legacy`, not derived from a hash, and there are additional tables.

| Change | Purpose |
|---|---|
| `installation_info` + `generation_id TEXT NOT NULL DEFAULT ''`, `generation_number INTEGER NOT NULL DEFAULT 1`, `license_max_revision INTEGER NOT NULL DEFAULT 0`, `license_payload_sha256 BLOB NULL` | Generation identity (§4.4) and revision floor (§9). Empty `generation_id` is filled at the first schema-3 sign-in (`legacy-` + install id hash prefix, deterministic) |
| `rotation_operation(op_id PK, kind, role, install_id, old_generation_id, new_generation_id, old_number, new_number, state, initiator_id, recipient_id NULL, created_utc, updated_utc)` with CHECK constraints | Authenticated rotation and transfer journal (§4.6) |
| `audit_event` + `generation INTEGER NOT NULL DEFAULT 1` | Segment membership (§8) |
| `audit_segment(generation PK, first_seq, last_seq, anchor_seq, anchor_hash, final_hash, sealed_head_mac, sealed_utc, op_id)` | Keyless historical commitments (§8) |

- **Compatibility:**
  - SQLite `ALTER TABLE ADD COLUMN` with defaults works on STRICT tables. It needs no table rebuild and is transactional with the migration runner.
  - Phase 2 builds refuse schema 3 ("newer than the app"). A downgrade fails closed, before and after the first rotation (§10.3).
  - The format documents get updated: STORAGE-FORMAT (marker V2, layout), STORAGE-CONTRACT-CHANGES (schema 3).

## 7. Accounts: owner envelope, delegate re-enrolment and revocation

- **Owner:** P0 re-authentication supplies the password bytes. P3 wraps LMK_G′ in a new envelope with the same password and device. The envelope is verified by unwrapping it and opening NEW-DB before P4. The password bytes are wiped after P3.
- **Delegates, active:** `envelope_id = NULL`, `must_change_password = 1`, permissions and `authz_version` unchanged (re-enrolment).
  - The owner later uses the existing reviewed `ResetDelegatePassword`: a temporary password and a mandatory change at first sign-in.
  - No plaintext temporary password is stored. An account without an envelope cannot sign in.
  - **[OWNER: confirm re-enrolment after rotation, rather than entering temporary passwords during the rotation itself]**
- **Disabled and deleted accounts:** no envelope in G′ on any path (P3 is the only writer of G′ envelopes). Their G envelopes are deleted with G at R6. Before R6, a G envelope opens only the retired G, which the marker no longer selects.
- **Owner cannot re-authenticate:** rotation cannot start. The owner uses owner recovery (RECOVERY-POLICY §3) first, then rotates.
- **Delegate unavailable:** the account stays "re-enrolment pending" and is shown on the Security page. Nothing expires automatically.
- **No publisher-controlled credential recovery** (unchanged).

## 8. Audit history across generations

**Requirement.** Keep historical events verifiable without keeping the old LMK, and state plainly what old HMAC keys would allow.

| Option | Mechanism | Assessment |
|---|---|---|
| H1. Keep old audit keys | Store AUK_G inside NEW-DB; verify G's chain later | Works. But AUK_G can also forge G-events, so anyone who later obtains NEW-DB's key could rewrite history *with valid MACs*. It also keeps old-generation key material alive indefinitely |
| **H2. Keyless sealed segments (recommended)** | At P3, verify G's chain under AUK_G (both LMKs are in memory). Then compute a **keyless SHA-256 chain** over G's events. Store the final hash in `audit_segment` inside NEW-DB and commit to it in G′'s first event (`audit.generation_transition`, MAC'd under AUK_G′). Discard AUK_G | No old key is kept. Historical events verify by recomputing SHA-256 from the segment anchor; no key is needed. The commitment is protected by NEW-DB's AEAD and by G′'s HMAC chain |
| H3. Old chain's final MAC only | Carry G's last MAC into G′ | **Insufficient** (prompt §14): it cannot re-verify the earlier events |

### 8.1 H2 definition

> **Superseded by §18.7:** one global sequence, a binary canonical encoding, an authenticated catalog and bounded descriptor retention.

```
h_0     = SHA-256("ParvNegar/v1/audit-segment" ‖ install_id ‖ generation_id ‖ anchor_mac_G)
h_i     = SHA-256(h_{i-1} ‖ U32BE(len(row_i)) ‖ row_i)      row_i = the canonical body of the HMAC chain (§2 of AUDIT-LOG-FORMAT) ‖ mac_i
segment = (generation, first_seq, last_seq, anchor_seq, anchor_hash = h_0 or the pruned anchor, final_hash = h_last, sealed_head_mac = head_mac_G, op_id)
transition event (G′ seq 1 after the seal): kind audit.generation_transition, detail = hex(final_hash) ‖ old/new generation ids ‖ op_id
```

- **Verify:**
  - the current generation's HMAC chain, as today;
  - for each sealed segment, recompute the SHA-256 chain from `anchor_hash` over the remaining rows of that generation, compare it with `final_hash`, and check that the transition event in the next generation names this `final_hash`.
- **Detects:**
  - a modified, missing, reordered or inserted historical event;
  - a segment moved to another installation or generation (install and generation ids are in `h_0` and in the transition);
  - a wrong transition commitment.
- **Pruning (bounded at 50,000 events in total, oldest first):** deleting the oldest rows of a sealed segment moves its `anchor_seq` and `anchor_hash` to the hash at the deleted point, in the same transaction. A fully pruned segment keeps only its row.
- **Seq numbering continues across generations.** `audit_event.generation` tags each row.
- **Not claimed:**
  - Non-repudiation, immutability, or resistance to anyone who holds the current LMK: they can rewrite rows, segments and the current chain consistently.
  - Detection of a full database rollback.
- **New events:**
  - `lmk.rotation.begin`, `lmk.rotation.complete`, `lmk.rotation.failed` (outcomes `rolled-back`, `io`, `verify`);
  - `lmk.rotation.recovered` (restart action);
  - `audit.generation_transition`;
  - `ownership.transfer` (actor id, recipient id, outcome);
  - `license.floor` (revision only).
- **Privacy:** identifiers and outcome codes only, as today. A test scans for the owner password, both recovery codes and canary values.

## 9. Durable license revision floor

> **Superseded in part by §18.8:** compare-and-set without `<=`, an unknown payload identity after migration, and a restricted repair path.

- **Authoritative floor:** `installation_info.license_max_revision` and `license_payload_sha256` (SHA-256 of the signed payload bytes at that revision). It lives in the encrypted database and never decreases: every update is `UPDATE … WHERE license_max_revision <= $new`.
- **Sign-in rule (after the credential check, before any session work):**

| Installed license vs database | Result |
|---|---|
| `license_id` ≠ the database's | `LicenseInvalid` (unchanged); the anchor is restored from the database |
| Revision < floor | **License repair state** (`AppState.LicenseRepairRequired`): the Owner may only import a license; delegates are refused; no data opens beyond `installation_info` |
| Revision = floor, payload hash ≠ stored | **Conflict:** license repair state; audit `license.floor` outcome `conflict`. The publisher must issue a higher revision **[OWNER: confirm fail-closed for same-revision conflicts]** |
| Revision = floor, same hash | Normal |
| Revision > floor | Normal. The floor and hash advance in the sign-in transaction |

- **Import while signed in (or in repair state):**
  1. Verify the license.
  2. Write `license/license.pnlic.pending` (write-through).
  3. In one database transaction, advance the floor and hash.
  4. Replace `license.pnlic` with the pending file.
  - **Crash between steps 3 and 4:** the next sign-in finds a pending file whose revision and hash equal the floor, and promotes it. A pending file that does not match is deleted.
- **Import before sign-in:** unchanged (anchor rules). The database check at the next sign-in is authoritative.
- **Pre-unlock anchor:** rebuilt from `license_max_revision` at every sign-in. Losing `license-binding.json` no longer lowers the floor.
- **Schema-2 migration:**
  - At the first schema-3 sign-in, `license_max_revision = max(installed valid revision for this license_id, anchor max_revision if its MAC verifies)`, and the hash of the installed payload.
  - **A revision that was lost before migration cannot be reconstructed.** If the anchor was already lost and an older revision is installed, that older revision becomes the floor.
- **Not claimed:** resistance to a full-folder rollback.
- **Replacement PC and device re-binding:** a reissued license keeps `license_id` with a higher revision. It is accepted and advances the floor (tested).

## 10. Ownership transfer

### 10.1 Proposed policies (prompt §5, **[OWNER] approval with this design**)

1. Exactly one active Owner at every authoritative state.
2. The current Owner re-authenticates.
3. Every transfer is a rotation: fresh LMK and fresh recovery key.
4. The recipient sets their own password and confirms their own recovery key.
5. The outgoing Owner is **disabled**: `envelope_id = NULL`, status disabled.
6. Retained delegates keep their permissions and are re-enrolled.
7. The license and school identity are unchanged.
8. No publisher involvement.
9. No ordinary role change creates an Owner. `SetRole` is unchanged.

### 10.2 Sequence (states as in §4; differences only)

| # | Step |
|---|---|
| T0 | Precondition checks as in §4.3. The outgoing Owner re-authenticates and selects the recipient: an **existing active delegate**, or a **new account** (username and display name). The outgoing Owner never types the recipient's password |
| T1 | = P1, with `kind = 'transfer'` and `recipient_id` |
| T2 | = P2 |
| T3 | **The recipient takes the keyboard:**<br>• for an existing delegate, they authenticate with their **current password** **[OWNER: required or not]**;<br>• they enter the new password twice, under the policy |
| T4 | = P3, with these changes inside NEW-DB, in one transaction:<br>• recipient `role = 1`, new envelope, `must_change_password = 0`;<br>• outgoing Owner `status = 2`, `envelope_id = NULL`;<br>• other delegates re-enrolled.<br>Owner count stays exactly 1 (checked in the transaction) |
| T5 | = P4: RK′ is shown **to the recipient** |
| T6 | = P5: the recipient confirms |
| T7 | = P6–P7: commit |
| T8 | = P8, with audit `ownership.transfer` (actor = outgoing id, subject = recipient id). The session ends; the **new Owner signs in fresh** |
| R | = R6–R7 |

**Guarantees:**
- After S4, the outgoing Owner's password opens only G's envelope, and G is retired. The outgoing Owner gets no G′ envelope.
- RK_G cannot open G′.
- Every earlier session ended at P8, which bumps the session generation.
- A cancel or interruption before P7 rolls back to G with the outgoing Owner intact.

**Not guaranteed:** a local administrator, a person who watched the new credentials being typed, or a person who copied data or the LMK earlier keeps whatever they already had.

## 11. Persian security workspace (UI scope)

The existing Security page (`SecurityViewModel`) gets sections, with no redesign elsewhere:
- security status: generation number, last rotation date, recovery-key status, re-enrolment list, license revision and floor status;
- owner re-authentication dialog;
- rotation: consequences and prerequisites, progress, recovery-key presentation and confirmation, result;
- interrupted-operation recovery screen;
- ownership transfer wizard (outgoing → recipient handover);
- license repair.

**Rules:**
- Strings stay in `Strings` (Persian, RTL). Ids, codes and paths are shown in LTR runs.
- Work runs on a background task, and progress shows real steps.
- No raw exception text. Success appears only after P8.
- Light and Dark screenshots use synthetic roots.

## 12. Trace to LMK-ROTATION-PLAN §10

| § | Property | Where satisfied |
|---|---|---|
| 1 | A recovery path is always established | RK_G is valid until P7. RK′ is confirmed (P5) before P7. The state table §4.6 shows the "established recovery" column in every state |
| 2 | Confirm before retiring | P5 comes before P7 and R6. Nothing of G is deleted before S5 |
| 3 | Restart rule for each transition | §4.6 restart column. Each boundary has a fault point (§14) |
| 4 | Journal verification across the key change | The journal is the `source` row (authenticated by G's AEAD) and the `target` row (G′'s AEAD). The pre-commit rules read only `source`; the post-commit rules read only `target`. The re-authentication is the recorded transition at P3. No old audit key is needed after the commit |
| 5 | Coordinated switch | One marker replace selects the database and the envelopes together (§2, option C) |
| 6 | No mixed SQLite files | Separate directories; checkpoint, close and copy only the main file; rekey happens in staging (§6.1) |
| 7 | Meaningful audit history | Keyless sealed segments (§8, H2) |
| 8 | Cleanup never destroys the only recoverable copy | R6 runs only after P8 (the new database is verified from the marker path), P5 (the key is confirmed) and the backup offer |
| 9 | Revoked accounts get nothing | P3/T4 is the only writer of G′ envelopes and skips disabled and deleted accounts. Roll back never writes G′ envelopes |

## 13. Backup concurrency test correction (prompt §6, implemented)

- **Original failure mechanism:** the test started `BackupArchive.Create` on a thread-pool task and immediately looped on a writer `FileStream` open. If the writer's open ran before Create opened its sources, Create's own `FileShare.Read` open failed with a sharing violation. That is correct fail-closed production behaviour, and it made the test flaky (once, net10 x86, PHASE-02 TEST-EVIDENCE §8).
- **Fix:**
  - An internal overload, `Create(..., Action<BackupCreateStage>)`, calls the callback synchronously at two points: `SourcesOpened` (every source handle is open) and `PartialWritten` (the archive is flushed and the sources are still open).
  - The public `Create` passes `null`. The overload is reachable only from `ParvNegar.Storage.Tests` (`InternalsVisibleTo`); no configuration, file or command-line option reaches it.
  - The test runs the competing writers *inside* the callback, so the handles are guaranteed to be held. It asserts a sharing violation (`ERROR_SHARING_VIOLATION` = 32) for every source at both stages, then:
    - the handles are released after Create;
    - the archive restores with identical SHA-256 per source;
    - the manifest hashes match.
- **New theory test** (4 cases): failure and cancellation (`OperationCanceledException`) at each stage leave no archive and no `.partial`, and release every source. A retry then succeeds and restores. `Create` has no `CancellationToken`, so a cancellation surfaces as an exception at a stage.
- **Unchanged:** `Source_held_open_for_writing_is_refused_and_leaves_nothing`. No sleeps, retries, exclusions, weaker assertions or KDF changes. The test now uses the fast KDF instead of the maximum one.
- **Evidence:** docs/phase-03a/TEST-EVIDENCE.md §1.

## 14. Test and qualification plan

**Fault points (FaultHost kill tests; each asserts the recoverable state after restart, not just the absence of an exception):**

| Group | Fault points |
|---|---|
| Rotation | `rotation.after-begin` (S1), `rotation.after-copy`, `rotation.during-rekey` (staging journal present), `rotation.after-rekey-verified`, `rotation.after-staging-commit` (P3), `rotation.after-owner-envelope`, `rotation.after-pending-recovery` (S2), `rotation.after-confirm` (S3), `rotation.after-staging-rename` (S3′), `rotation.after-marker` (S4), `rotation.after-retiring` (S5), `rotation.during-retire` (part of G deleted), `rotation.after-complete` |
| Transfer | The same points, plus `transfer.after-recipient-credentials` |
| License | `license.after-pending-file`, `license.after-floor-commit` |

**After each kill, the test checks:**
- which password opens what;
- which recovery key works (and that the other does not);
- the owner count is exactly 1;
- delegate state;
- marker and database agreement;
- no `.staging` is ever selected;
- the audit chain and segments verify.

**Deterministic unit and integration tests:** the lists in prompt §18 (rotation, transfer, license, audit), each mapped to a test name in TEST-EVIDENCE when implemented. In addition:
- marker tampering (unknown id, dotted id, wrong number);
- a generation directory missing;
- two open `source` rows;
- a `target` row without a `source` row;
- an unknown directory under `generations/`;
- a scan for plaintext canaries, key bytes and recovery codes over every file under the root (including `-journal`, `.staging`, `.pending`) at every fault point.

**Cross-edition (`Run-CrossEdition.ps1` extension):**
- each of the 4 builds creates, then rotates with another build;
- all 4 builds unlock;
- 3 consecutive generations;
- audit verification in every build;
- transfer by one build, sign-in by another;
- schema-2 → 3 migration in each build;
- the Phase 2 producer data sets still open (16 Phase 1 and the Phase 2 sets);
- downgrade: a Phase 2 binary on schema 3 or marker V2 refuses without writing (recorded).

**Performance (synthetic, `PERFORMANCE-REPORT.md`):**
- database sizes: 1 MB, 50 MB, 500 MB;
- rotation duration per step, including `hexrekey`;
- peak private bytes (x86 and x64);
- temporary disk use;
- sign-in time before and after;
- audit verification time at 50,000 events across 3 segments.

**Not claimed:** physical power-loss durability (kill tests are not power cuts); Windows 7, 8.1 and 10 runtime evidence until the compatibility kit is run there.

## 15. Owner decisions requested at this gate

| ID | Question | Recommendation |
|---|---|---|
| D-3A-01 | Commit mechanism | Option C: generation directories plus an atomic marker replace (§2) |
| D-3A-02 | S3 restart rule (confirmed, not committed) | Roll back (§4.7) |
| D-3A-03 | Audit history design | H2, keyless sealed segments; no old audit keys retained (§8) |
| D-3A-04 | Delegates after rotation or transfer | Re-enrolment through the existing reset path, not temporary passwords entered during the rotation (§7) |
| D-3A-05 | Same-revision license with different signed content | Fail closed into license repair (§9) |
| D-3A-06 | Ownership-transfer policies in prompt §5 | Approve as listed (§10.1) |
| D-3A-07 | An existing-delegate recipient also proves their current password | Yes (§10.2 T3) |
| D-3A-08 | Re-authentication freshness window for rotation and transfer | 2 minutes |
| D-3A-09 | Backup offer after rotation | A minimal owner-only backup dialog through the existing `BackupArchive`; the full UI stays Phase 6 |
| D-3A-10 | Retirement timing | Delete G at R6, right after the success screen and backup offer; no extended retention of old-generation ciphertext |

## 16. Threat-model delta (proposed T-28 to T-33)

| ID | Threat | Mitigation | Residual |
|---|---|---|---|
| T-28 | A crash leaves mixed generations | One marker commit; separate directories; restart table §4.6; kill tests | Physical power loss with lying disk caches |
| T-29 | Marker edited to select a retired or staging generation | Staging ids cannot be selected. The database must match the marker after unlock. G is deleted at R6 | An administrator restoring an entire older folder (T-05) |
| T-30 | Old-generation envelope, recovery key or password used after rotation or transfer | Different LMK; database generation check; G deleted at R6 | Copies of G taken before R6 |
| T-31 | Historical audit rows edited after rotation | Sealed keyless segments committed under the current generation | A holder of the current LMK |
| T-32 | License downgrade after anchor loss | Revision floor in the encrypted database | Full-folder rollback; a revision lost before migration |
| T-33 | Delegate operations during rotation corrupt the snapshot | Frozen source database; maintenance state; data-root guard | — |

T-07 (a former insider with an extracted LMK) becomes **mitigated for data on this installation** after a rotation. Copies taken earlier (backups, files, disk images) are unaffected, and this is stated in the UI.

## 17. Phase 5 and Phase 6 carry-forward (not implemented in Phase 3A)

- **Phase 5:**
  - Attachments get a step between P3 and P4: rewrap the DEKs under AK_G′, with progress kept in NEW-DB.
  - The compromise-response mode re-encrypts each document under a **fresh** DEK; rewrapping alone does not revoke extracted DEKs.
- **Phase 6:**
  - restore validates the generation and warns about historical generations;
  - license entitlement and revision reconciliation on restore;
  - an offered rotation after any restore.
- **Never claimed:** secure physical deletion of old ciphertext or keys from SSDs, backups, the page file or snapshots.

## 18. Amendment: approved corrections (2026-12-04)

The owner approved D-3A-01 to D-3A-10 with the corrections in the design-approval prompt §§3–8. This section is normative. It supersedes contradicting text above. No new policy is introduced here.

### 18.1 Generation selection: locator, witness and authority

**Three pieces of evidence, each with a different strength:**

| Evidence | Where | Protected by | Proves |
|---|---|---|---|
| Marker `installation.json` (V1 or V2) | `installation/` | Nothing: plaintext | Which directory to try (locator only) |
| Generation witness `generation-witness.json` | `installation/` | HMAC under a guard-key subkey (DPAPI LocalMachine, label `ParvNegar/v1/guard/generation-witness`) | The highest generation number this Windows installation has committed. No secret, no key material, unlocks nothing |
| `installation_info` and `rotation_operation` rows | Inside each generation's encrypted database | ChaCha20-Poly1305 page AEAD under that generation's DBK | Install id, generation id and number; operation identity and state |

**Witness format:** canonical JSON with exact keys:
- `format`: `PARVNEGAR-GENERATION-WITNESS-V1`;
- `install_id`;
- `generation_id`;
- `generation_number`;
- `op_id` (empty for generation 1);
- `mac`: hex HMAC-SHA256 over the canonical body without `mac`.

**Selection algorithm (pre-unlock; `GenerationResolver`):**
1. Read the marker.
   - V1 (exact keys, as in Phase 2) selects the **legacy** layout: generation id `legacy`, number 1. The V1 marker never needs V2 fields.
   - V2 selects `generations/<id>`, where id is 32 lowercase hex characters (no dots, separators or `legacy`) and number ≥ 2.
   - Anything else fails closed (`InvalidInstallation`).
2. Validate the selected directory:
   - it must exist;
   - it and every path component below `installation/` must be real directories, not reparse points;
   - it must not end in `.staging`.
3. Read the witness. Treat it as **absent** if it is missing, unparseable, has the wrong install id, or fails the MAC (including when the guard key was re-created after a Windows reinstall).
4. Compare:

| Witness vs marker | Action |
|---|---|
| Absent | Use the marker. After unlock, write the witness from the database (it only ever goes up). Audit `security.failure` (`generation-witness-missing`), except for a legacy generation-1 installation that has never rotated |
| `W.number > M.number` | **Stale marker.** If `generations/<W.id>` exists and validates (step 2), republish the marker V2 = W (roll forward, never fall back), then continue with W. Otherwise fail closed (`GenerationStale`). Never delete anything |
| `W.number == M.number` and the ids differ | Fail closed (`GenerationConflict`) |
| `W.number < M.number` | The marker is ahead (crash between P7 and the witness write). Use the marker; the witness is updated after unlock and verification |
| Equal | Use the marker |

**After unlock (always), require all of the following; otherwise fail closed with nothing deleted:**
- `installation_info.install_id` = marker install id;
- `generation_id` = M.id;
- `generation_number` = M.number;
- `generation_number` ≥ W.number when W is present.

**What an attacker can and cannot do (stated, not hidden):**
- A user with write access to `installation/` but no code running as an administrator or as a member of the data group, which is DPAPI-capable:
  - can restore an old marker. If the witness is intact, this is detected and repaired by rolling forward.
  - can delete the witness. Selection then falls back to the marker. That is **indistinguishable from rollback of trusted local state**.
- A local administrator, or any process able to call DPAPI LocalMachine and write the folder, can forge the witness. **The witness is not tamper-proof.**
- Holding the old LMK opens only the old generation's files, and only while they still exist.
- **Residual threat:** within the window between the commit (P7) and the completion of retirement (R6), a writer who reverts the marker *and* removes or forges the witness can make the application select the retired generation again. Mitigations:
  1. Business operations stay disabled for the whole window (§18.3), so no data diverges.
  2. The window is bounded by the owner's next sign-in and the backup-offer resolution (D-3A-10). Retirement is the first post-commit action after the offer.
  3. After R6 the old generation is gone, and a reverted marker fails closed.
  - A full-folder or disk-image rollback is not detectable (T-05).
- **Device re-binding after a Windows reinstall:** the guard key is re-created, so the witness reads as absent. Selection follows the marker, recovery and re-binding run against the marker's generation, and the witness is rewritten from the database after the successful recovery. The witness never participates in unlocking.

### 18.2 Commit, durability and filesystem rules

- **Commit point:** P7 publishes marker V2. The new content is written to `installation/.installation.json.<rand>.tmp` with `FileOptions.WriteThrough`, then `Flush(true)` and close. Then `MoveFileExW(tmp, installation.json, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH)` through kernel32 P/Invoke. This is the same call on net48 and net10 and is available on Windows 7. It is not a new native dependency.
- **Ambiguous outcome:** if `MoveFileExW` returns an error, the marker is **re-read**.
  - It names G′: the commit happened.
  - It names G: not committed, and the temp file is removed.
  - It is unreadable or unparseable: fail closed. Nothing is deleted, and a retry re-reads it.
  - A blind rollback after an uncertain commit never happens.
- **Same volume:** staging and final generation directories are created under `installation/generations/`, so every rename stays within one directory tree on one volume. A path outside `installation/` is refused.
- **Order of durable writes:**
  1. P2 writes the staging database (SQLite `synchronous=FULL`, closed).
  2. P3 writes the envelopes (write-through and flush).
  3. P4 writes the pending recovery envelope (write-through).
  4. P5 is a database transaction.
  5. P6 is a directory rename `<id>.staging` → `<id>`, using `Directory.Move` (MoveFileEx without write-through). It is followed by `FlushFileBuffers` on a handle to `generations/` opened with `FILE_FLAG_BACKUP_SEMANTICS` (best effort; documented).
  6. P7 is the marker replace (write-through).
  7. P7a writes the witness: temp file, write-through, MoveFileExW with write-through.
  8. P8 is a database transaction in G′.
- **Not claimed:** atomic visibility and process-crash consistency are tested with kill tests. **Physical power-loss durability is not** (disk caches; a VM hard-reset test is a release gate).

### 18.3 Authoritative state table (replaces §4.6)

Rows:
- `source` row in G: `op_id`, `kind`, `install_id`, `source_generation_id`/`number`, `target_generation_id`/`number`, `initiator_id`, `recipient_id`, `state = preparing`.
- `target` row in G′: the same identity columns, `state ∈ {prepared, confirmed, committed, retiring, complete}`, `backup_offer ∈ {pending, accepted, declined, failed}`, and the **source seal**: G's audit head seq and MAC, and the segment final hash. The target row is self-sufficient: after the commit, nothing needs to decrypt G.
- Agreement of source and target (every identity column) is checked in memory **before** P6, while both databases are open. A mismatch aborts and rolls back.

| State | Marker | Witness | Authoritative | Owner credential | Established recovery | Rows needed | Permitted | Restart rule |
|---|---|---|---|---|---|---|---|---|
| S0 | G | G | G | Owner (G) | RK_G | — | All (per role) | — |
| S1 Preparing (P1–P3) | G | G | G (frozen) | Owner (G) | RK_G | source (G) | Owner sign-in → automatic rollback. Delegates refused | **Roll back:** delete `<G′>.staging` and `<G′>` (exact names from the authenticated source row, validated per §18.5), then the source row |
| S2 Awaiting confirmation (P4) | G | G | G (frozen) | Owner (G) | RK_G | source | Same | Roll back. The Persian message says the newly shown key is **not valid** and the previously confirmed key stays valid |
| S3 Confirmed (P5), S3′ (P6 done) | G | G | G (frozen) | Owner (G) | RK_G | source | Same | Roll back (D-3A-02). Same message, shown to the owner or recipient |
| S4a Committed, witness not yet written (P7 done) | **G′** | G | **G′** | Owner (G′): rotation owner or transfer recipient | **RK′** | target (G′) = confirmed | Owner (G′): maintenance only. Everyone else refused | **Roll forward:** at the next owner sign-in, write the witness and run P8 (`committed`) |
| S4b P8 done | G′ | G′ | G′ | Owner (G′) | RK′ | target = committed | Owner: maintenance (backup offer). Others refused | Roll forward: offer the backup again (the decision is persisted only once taken) |
| S5 Retiring (offer resolved) | G′ | G′ | G′ | Owner (G′) | RK′ | target = retiring | Owner: maintenance (retire, retry). Others refused | Roll forward: retire again (idempotent) |
| S6 Complete | G′ | G′ | G′ | Owner (G′) | RK′ | target = complete | All | — |

- **Recovery in S4–S6:** `RecoverOwner` follows the marker to G′, uses the G′ recovery envelope and lands in the same maintenance state. Recovery with RK_G fails, because G is not selected and is never searched. This holds even when DPAPI is unavailable: recovery plus re-binding work against G′ (§18.1).
- **Maintenance precedence (no circular prerequisite):** license validity (§18.8, repair allowed) → device re-binding (if needed) → recovery-key confirmation (if `recovery_confirmed = 0`) → post-commit steps (P8, backup offer, retirement) → normal. Each step is reachable from a fresh sign-in by the Owner of the selected generation.
- **Unknown state** (target row in an unknown state, two target rows, a target whose identity mismatches `installation_info`, a source row without a target directory name): fail closed, nothing deleted.

### 18.4 Lock and commit linearization

- **Admission:** `AdmitCommit(op)` runs under the SessionManager `_gate`. It checks all of:
  - the session object is the same and the session generation is unchanged;
  - `_lockRequested == 0`;
  - the operation id equals the active operation;
  - the Owner is still the active Owner of G;
  - the license is valid;
  - P5 is recorded.

  If all hold, it sets `op.Admitted = true` in the same critical section. **This is the linearization point.**
- **Lock before admission:** admission fails, and the operation rolls back (S3, then S0).
- **Lock after admission:** the UI hides immediately. The bounded transition P6 → P7 → P7a → P8-verify finishes with no data exposure, because nothing is shown or returned. The session then ends, and a fresh sign-in is required (P8 always ends the session).
- Queued UI commands carry the operation id and session token. Any command after invalidation fails `Demand`. `Lock()` never undoes a committed marker.
- **During native rekey:** cancellation is observed at the next safe point after `hexrekey` returns, and the sensitive UI is hidden at once.
- **Re-authentication ticket:** single use, bound to (session generation, install id, account id, intent: rotation or transfer, monotonic start). It must be at most 2 minutes old when the operation starts (D-3A-08). It is never persisted. The destructive boundary rechecks session generation, privileges, license and operation id (above). Password and key buffers are wiped on every exit path where practical.

### 18.5 Destructive cleanup rules

A delete happens only with all of the following:
1. An authenticated row authorizes it:
   - the source row in the selected G, for rollback of G′;
   - a target row in the selected G′ with state `retiring`, for retirement of G.
2. The exact path is derived from that row's generation id:
   - `legacy` → `installation/{data,accounts,recovery}`;
   - otherwise → `installation/generations/<id>` or `<id>.staging`.
3. Every component is a real directory (`FileAttributes.ReparsePoint` absent, checked on each level before descent), and the canonical full path stays under `installation/`.
4. Only expected entries are deleted:
   - `data/` may hold `parvnegar.db`, plus `-wal`, `-shm` and `-journal`, plus `parvnegar.db.rekeying` with the same sidecars;
   - `accounts/` and `recovery/` may hold `<guid>.pnke` and our `.tmp` files;
   - nothing else.

**Unknown entries are left in place.** Retirement is then reported **incomplete**: the state stays `retiring`, the owner sees a Persian message, and a retry is possible. Complete is recorded only after a re-scan proves the directory is gone.

### 18.6 Schema 3 (migration `0003_generations_and_license_floor.sql`)

- **`installation_info` additions:**
  - `generation_id TEXT NOT NULL DEFAULT 'legacy'`;
  - `generation_number INTEGER NOT NULL DEFAULT 1 CHECK (>= 1)`;
  - `license_max_revision INTEGER NOT NULL DEFAULT 0`;
  - `license_payload_sha256 BLOB NULL` (32 bytes when present);
  - `license_floor_state INTEGER NOT NULL DEFAULT 0`: 0 = not yet initialized, 1 = established, 2 = payload identity unknown.
- **`rotation_operation`** as in §18.3, with CHECK constraints on `kind`, `role`, `state` and `backup_offer`.
- **`audit_event.generation INTEGER NOT NULL DEFAULT 1`.**
- **`audit_segment`** and **`audit_catalog`** (§18.7).
- **Setup** still creates the legacy layout with a V1 marker; the schema becomes 3 through the migration runner. Uninitialized, initialized, malformed and Phase 2 schema-2 installations are covered by tests.
- **Downgrade:**
  - Phase 2 binaries refuse schema 3 ("newer than the app") and fail to parse marker V2 (exact keys), so they fail closed before any protected mutation.
  - A Phase 2 binary with a **restored V1 marker** while `data/` of a retired legacy generation still exists would open that old generation. This is the same residual as §18.1 and is bounded by retirement. It is recorded as a test of what actually happens with real Phase 2 binaries (cross-edition downgrade matrix).

### 18.7 Sealed audit segments (H2, corrected)

- **One global sequence.** `audit_event.seq` stays strictly increasing across generations. `generation` tags each row. The current HMAC chain covers `seq > audit_state.anchor_seq`, exactly as today. Historical rows have `seq ≤ anchor_seq` and keep their stored MACs.
- **Existing HMAC encoding unchanged** (`␟`-separated, U+0000 for null). To remove ambiguity for new rows, `Append` replaces U+0000 and U+001F inside field values with U+FFFD. Existing rows still verify under their historical encoding.
- **Keyless canonical encoding `PNAS1`** (big-endian):
  - `str` = `u32 len ‖ UTF-8`; a null is `u32 0xFFFFFFFF`;
  - `row` = `"PNAS1" ‖ u64 seq ‖ u64 generation ‖ str utc ‖ str kind ‖ str actor ‖ str subject ‖ str outcome ‖ str detail ‖ str source ‖ u32 32 ‖ mac`;
  - `h_0` = `SHA-256("ParvNegar/v1/audit-segment/h0" ‖ str install_id ‖ str generation_id ‖ u64 generation_number ‖ str op_id ‖ u64 first_seq)`;
  - `h_i` = `SHA-256(h_{i-1} ‖ row_i)`.
- **Sealing (inside P3, in G′):**
  1. Verify G's current HMAC chain under AUK_G. **If it fails, the rotation stops before P3 and rolls back**: corrupt history is never sealed.
  2. Insert `audit_segment(generation, generation_id, op_id, first_seq, last_seq, final_hash, sealed_head_mac, anchor_seq, anchor_hash)`, where the immutable part is everything except `anchor_*`.
  3. Set `audit_state.anchor_seq = last_seq` and `anchor_mac = SHA-256("ParvNegar/v1/audit-transition" ‖ descriptor_immutable)`.
  4. Append `audit.generation_transition` as the first event of G′, under AUK_G′, with detail `final_hash ‖ source and target ids ‖ op_id`.
- **Authenticated catalog (`audit_catalog`, single row):**
  - `base_hash` is a running SHA-256 fold of every descriptor ever dropped; `dropped_count` counts them.
  - `state_mac` = `HMAC(AUK_current, "ParvNegar/v1/audit-catalog" ‖ install_id ‖ current generation id and number ‖ audit_state.anchor_seq ‖ anchor_mac ‖ base_hash ‖ dropped_count ‖ for each retained segment ordered by generation: immutable descriptor ‖ anchor_seq ‖ anchor_hash)`.
  - It is recomputed in every transaction that seals, prunes or drops. This detects a missing whole segment, changed descriptors, changed pruning anchors and cross-generation substitution, by anyone without the current LMK.
- **Pruning (bounded):**
  - At most 50,000 retained events in total, oldest first.
  - Deleting rows of a historical segment moves its `anchor_seq` and `anchor_hash` (the keyless hash at the deleted point) in the same transaction.
  - At most **16 retained segment descriptors**. When a 17th would be added, the oldest descriptor's remaining events are pruned and its descriptor is folded into `base_hash`.
  - Metadata is therefore bounded: 16 descriptors plus one catalog row.
- **Verification reports:**
  - current chain: intact or first bad seq;
  - each retained segment: rows verified, or first bad seq;
  - catalog intact;
  - counts of pruned events and dropped segments.

  Pruned or dropped history is reported as pruned, **never as verified**.
- **Limits (stated):**
  - A holder of the current LMK can rewrite everything consistently.
  - A holder of an old audit key could forge old events **before** that generation was sealed.
  - A seal attests that the chain verified at sealing time; it is not a re-verification of the original HMACs.
  - A full rollback is not detected.
  - No non-repudiation.

### 18.8 License revision floor and repair (corrected)

- **Identity:** `payload_sha256` = SHA-256 of the signed artifact's **canonical payload bytes** (`SignedArtifact` payload), not the signature encoding.
- **Compare-and-set** (one statement, inside a transaction): set `license_max_revision = $rev`, `license_payload_sha256 = $hash`, `license_floor_state = 1` when:
  - `$rev > license_max_revision`, or
  - `$rev = license_max_revision` and `license_floor_state = 1` and `license_payload_sha256 = $hash` (no change).

  Same revision with a different hash leaves the row unchanged and returns **conflict**. With state 2 (unknown), the same revision cannot establish identity; only a higher revision repairs it.
- **Migration** at the first schema-3 sign-in (`license_floor_state = 0`):
  - `rev_inst` = the installed license's revision, if it verifies (signature, product, edition, hardware) and has the database `license_id`;
  - `rev_anchor` = the anchor's `max_revision`, if the MAC verifies and its `license_id` matches.
  - `floor = max(rev_inst, rev_anchor)`.
  - If `rev_inst == floor`, store `(floor, hash(installed), state 1)`. Otherwise store `(floor, NULL, state 2)`, which means **repair is required**.
  - Never pair a revision with another revision's hash. An invalid signature, wrong entitlement or untrusted anchor counts as no proof. A floor lost before migration cannot be reconstructed.
- **Gate at sign-in** (after credentials, before any business work):
  - foreign entitlement → `LicenseInvalid` (unchanged);
  - floor state 2, or revision < floor, or same revision with a different hash → **LicenseRepairRequired**;
  - revision > floor → advance the floor in the sign-in transaction.
- **Staging** (`license/license.pnlic.pending`):
  - Pre-unlock imports into an **initialized** installation are **staged**: the pending file is written; the valid installed file is never overwritten before the database floor accepts the candidate.
  - Signed-in imports also go through pending, then the CAS transaction, then the replace.
  - The pending candidate must verify (signature, product, edition, hardware) and match the database entitlement. Otherwise it is deleted and audited.
- **Sign-in gate exception (narrow):** Login is allowed when the installed license is missing, invalid, superseded or wrong-device, **if a pending candidate verifies for this hardware and product**. After the credential check:
  - the Owner lands in `LicenseRepairRequired`, unless the candidate passes the CAS, in which case it is promoted and sign-in continues;
  - a delegate is refused unless the candidate passes the CAS and is promoted (normal advancement, not repair).
- **`LicenseRepairRequired` permits only:** importing a license (CAS, publish), reading the license and floor status, and signing out. No `Run`, no business permission and no arbitrary SQL.
- **Recovery:** `RecoverOwner` also accepts the pending-candidate exception, so a reinstall with a reissued license works: re-binding, then the repair state, then promotion. Recovery does not bypass licensing; it lands in the same gate.
- **Restart after the CAS but before the replace:** at the next sign-in, a pending file whose revision and hash equal the floor is promoted. A pending file that does not match is deleted, and the installed file stays.

### 18.9 Backup offer and retirement (corrected)

- P8 ends the session. The offer runs only after a **fresh sign-in** to G′ by G′'s Owner: the rotation owner, or the transfer recipient. The outgoing owner has no G′ envelope.
- **Decision persisted** in the target row: `pending`, `accepted` (archive created and verified by test restore), `declined` (explicit), or `failed` (with an explicit continue). Retirement starts only after the decision is persisted.
- **Persian texts:**
  - Declining states that the Owner then relies on the confirmed recovery key and on existing backups, and that old backups contain the previous generation's data and key.
  - A failure says so; it never says "backup created".
- **Archive layout v2** (PNBK v1 wire format unchanged):
  - `meta/layout.json`: canonical JSON with `format` `PARVNEGAR-BACKUP-LAYOUT-V2`, `install_id`, `generation_id`, `generation_number`, `schema_version`, `created_at`. It is a non-secret entry supplied from memory through a new `BackupEntrySource.FromBytes`.
  - `database/parvnegar.db`: the active generation's database after `wal_checkpoint(TRUNCATE)`, with the session connection closed for the copy.
  - `keys/lmk`: memory-only key entry.
  - **Excluded:** licenses, device secrets, envelopes, retired or staging generations, rotation journals, temp files.
- **The minimal dialog verifies the archive** before reporting success: it restores to a temporary staging folder, opens the database with the restored key, and checks the generation identity and content digest. The staging folder is deleted afterwards.
- **A backup failure never rolls back the commit,** and never deletes the active generation.

### 18.10 Ownership transfer (corrected, D-3A-06/07)

- The recipient is an existing **active delegate** or a **new account**. The recipient may not be:
  - the outgoing Owner;
  - disabled, deleted or unknown;
  - a duplicate username.
- An existing delegate proves their current password through the normal envelope unwrap. This is throttled with the same keys as Login, and checked against the current active account record. There is no privileged bypass.
- **In G′:**
  - the recipient becomes Owner with a new envelope;
  - the outgoing Owner is disabled with no envelope;
  - other active delegates are re-enrolled (no envelope, must change password, permissions kept);
  - the owner count is checked to be exactly 1 inside the transaction.

  A migration or restart never produces 0 or 2 active Owners: G keeps exactly one before the commit, and G′ exactly one after it.
- The same coordinator and commit protocol as rotation, with `kind = transfer`. There is no second protocol.

### 18.11 Snapshot freeze

P1 freezes G. Until rollback or retirement, only these may mutate G:
- the P1 transaction itself;
- the rollback transaction that deletes the source row;
- the audit events of the frozen-sign-in path that the rollback writes.

Frozen means all of these are refused or deferred:
- license import into the database (`LicenseRepairRequired` is unavailable in a frozen G until rollback completes);
- pre-unlock journal import (deferred to after rollback);
- migrations (G is already schema 3);
- account changes, recovery-key rotation and any `Run`.

The audit head used for sealing is read after P1 commits, so the `rotation.begin` event is inside the sealed segment. Exactly one begin event is written.

### 18.12 Implementation status

Implemented in the commits after this amendment. The test mapping is in TEST-EVIDENCE §3 and later sections.

### 18.13 Ambiguous S3′: dual-key forward completion (D-3A-11, 2026-12-10)

Narrow amendment to D-3A-02 and §18.3. Full rationale, trust analysis and state table: `adr/ADR-P3A-05-ambiguous-generation-completion.md`.

- **Exact state:** the marker selects G; no witness verifies (missing, unparseable, wrong install id, failed MAC, or a re-created guard key); exactly one final-name directory G′ exists besides G under a real (non-reparse) `generations/` folder with at most 64 entries and no staging leftover. Sign-in and recovery return `GenerationAmbiguous` and write nothing (§18.11 freeze). Every other unresolved case keeps `GenerationInvalid`.
- **Never:** automatic selection by order, timestamps, marker text, a flag, the largest number or an old key; rollback on RK_G alone; an arbitrary selector; retaining the old LMK.
- **Coordinator (`SessionManager.AmbiguousGeneration.cs`):** available only without a session and only in the exact state.
  - A1 `ValidateInterruptedGeneration(RK_G, successor, RK′)`: throttle (`recovery` key), both envelopes authenticated, mutual lineage (§ADR), integrity, schema, single Owner, audit, digest, license id, floor and entitlement checks. No writes. On success the context keeps only the target LMK in memory, bound to the lock epoch and the inactivity timeout.
  - A2 `CompleteInterruptedGeneration(newPassword)`: password policy, then admission under the gate (same candidate, same marker, target unchanged).
  - A3 marker replace with the P7 protocol (read-back on an I/O error; `CommitFailed` if not committed).
  - A4 witness write (P7a).
  - A5 standard recovery for the successor (`RecoverOwnerCore`), which re-binds the device and issues a replacement recovery key. RK′ stays valid until it is confirmed. Failure after A3 returns `CommittedRecoveryPending`; standard recovery with RK′ finishes it.
  - A6 maintenance after a fresh successor session: P8 roll forward, backup offer, retirement.
- **Fault points:** `ambiguous.after-admission`, `ambiguous.after-marker`, `ambiguous.after-witness` (crash theory in `AmbiguousGenerationTests`).
- **Commit result split:** `RotationResult.CommittedPendingMaintenance` is returned when the marker shows the commit happened but P8 did not finish in the same call; it is never reported as `Success`.
- **No format change.**
