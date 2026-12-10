# Key lifecycle (Phase 3A update)

Extends `docs/phase-02/KEY-LIFECYCLE.md`; every Phase 1 and Phase 2 rule still applies. No new primitive: AES-GCM, ChaCha20-Poly1305 (SQLite3MC), HKDF-SHA256, Argon2id, HMAC-SHA256 and SHA-256 only.

| Key / secret | Created | Stored as | Retired |
|---|---|---|---|
| LMK_g | Setup (g = 1), each rotation or transfer (fresh 256 random bits; never derived from LMK_{g-1}) | PNKE v2 envelopes of generation g only; `keys/lmk` inside a fresh backup | At the next rotation, when generation g is deleted (R6). No old LMK is kept under the new one |
| DBK_g, AUK_g, AK_g | HKDF(LMK_g), labels unchanged (`ParvNegar/v1/key/...`) | Memory while unlocked | With LMK_g |
| Recovery key RK_g | Setup, recovery, rotation or transfer | Nowhere: shown once; the recovery envelope of generation g holds LMK_g under it | RK_g stops working when generation g+1 commits (the marker no longer selects g) and is deleted at R6. Before the commit, RK_g stays valid |
| Account envelopes of g | Setup, password change or reset, rotation (Owner or recipient only) | `generations/<g>/accounts` (or the legacy `accounts/`) | Delegates have none in g+1 until re-enrolment; disabled and deleted accounts never get one |
| Re-authentication ticket | `Reauthenticate` | Memory; single use; at most 2 minutes old at operation start | Consumed or wiped (lock, logout, next ticket) |
| Guard key | Phase 2 | DPAPI LocalMachine | Also signs the generation witness (HKDF label `ParvNegar/v1/guard/generation-witness`) and the license anchor |
| Completion context (ADR-P3A-05) | `ValidateInterruptedGeneration` | Memory only: the target LMK_g′, bound to the lock epoch and the inactivity timeout. The source LMK_g opened by RK_g is used for authentication only and wiped at once | Wiped on completion, cancel, lock, sign-in, expiry or dispose |
| Historical audit keys | — | **Not retained**: sealed segments are keyless SHA-256 commitments | — |

**Wiping:** password and key buffers are wiped on every exit path where practical: tickets, operation keys, the old DBK copy, the recovery key after encoding. Managed-memory erasure is not guaranteed (Phase 1 SECURITY-ARCHITECTURE §5).

**Not claimed:** secure physical deletion of old ciphertext or keys from SSDs, backups, the page file or snapshots.

## Ambiguous S3′ completion (D-3A-11, 2026-12-10)

- RK_g (the source key) is presented only to prove who started the interrupted operation. It never selects, restores or rolls back G.
- RK_g′ (the target key) opens G′. After the marker commit, standard recovery issues a replacement key RK_g′+; RK_g′ stays valid until RK_g′+ is confirmed, then stops working.
- LMK_g is never written, exported or wrapped under LMK_g′. It disappears with G at retirement (R6), after the backup decision.
