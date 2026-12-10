# ADR-P3A-05: Explicit forward completion of an ambiguous interrupted generation (dual recovery key)

- **Status:** Accepted, 2026-12-10 (owner decision D-3A-11, a narrow amendment to D-3A-02).
- **Closes:** PHASE-03A-REPORT §8 (the S3′ plus Windows reinstall recovery blocker).

## Context

The exceptional state is:
- the marker selects the source generation G;
- a final-name target directory `generations/<G′>` exists (P6 happened);
- the generation witness is absent or unverifiable (for example, the guard key was re-created after a Windows reinstall).

The application cannot prove whether P7 never happened (crash between P6 and P7) or whether P7 happened and the marker was reverted afterwards. D-3A-02 rolls back only with a witness that still names G, so this state fails closed (`GenerationInvalid`), keeps both generations and deletes nothing. A legitimate school had no way out.

## Trust analysis (reviewed source `3cc4783`)

What each piece of evidence proves:

| Evidence | Protected by | What it proves | What it does not prove |
|---|---|---|---|
| Marker | nothing (plaintext) | which directory to try | anything about authority |
| Witness | guard key (DPAPI LocalMachine) | the last generation this Windows installation committed | nothing once the guard key is re-created; forgeable by an administrator |
| `generations/<G′>` directory name and layout | nothing | that a directory exists | anything about where it came from |
| Recovery envelope of G′ opened with RK′ | AES-GCM under a key derived from RK′ | possession of a credential for this candidate | that the candidate descends from G: whoever made the candidate chose RK′ |
| Target row, `installation_info`, sealed audit segment, copied audit rows in G′ | page AEAD under DBK_G′ (from LMK_G′) | that the holder of LMK_G′ wrote them | anything independent: a fake candidate built with its own LMK can contain any of these, including a copy of the installed (public, signed) license |
| Source row in G (`rotation_operation`, role `source`, state `preparing`) | page AEAD under DBK_G (from LMK_G) | that the holder of LMK_G, the genuine Owner of G, started this exact operation (op id, kind, source and target id and number, initiator, recipient) | — |
| G's audit head (seq, HMAC under AUK_G) | HMAC under a key derived from LMK_G | the exact frozen state of G's history | — |

**Finding:** the current storage format has **no independently trusted evidence that RK′ alone can check.** Every statement in G′ that names G is authenticated only under LMK_G′, which the candidate's creator controls. The sealed head MAC that G′ copied from G can only be checked with AUK_G. A target-key-only completion would therefore let a "self-authenticating fake candidate" (a directory built by anyone with write access to `installation/`, with a recovery key they know) take over the installation and later authorize retirement of the genuine G. A secure single-key mechanism would need a new trust anchor or protocol (for example, a source-signed lineage record written before P6), which is out of scope for this amendment and is not introduced.

## Decision

**Conservative dual-key forward completion**, offered only in the exact ambiguous state:

1. **Both recovery keys are authenticated.**
   - RK_G opens G's current recovery envelope (installation, envelope id and revision must equal G's `installation_info`).
   - RK′ opens the candidate's current recovery envelope (same binding rules; `recovery_confirmed = 1`).
2. **RK_G establishes source provenance only.**
   - It opens G inside a dedicated recovery coordinator (`SessionManager.AmbiguousGeneration.cs`), never a session.
   - It never grants a session, never selects G, never opens G′ and is never stored. LMK_G is wiped as soon as the comparison ends.
3. **Lineage is the mutual agreement of two independently keyed records.**
   - G's authenticated source row (under DBK_G) and G′'s authenticated target row (under DBK_G′) must agree on every identity column: op id, kind, installation, source and target id and number, initiator and recipient.
   - The target row's sealed head (seq and MAC) must equal G's actual audit head. The source row binds the exact target id, so a second or different candidate cannot borrow G's authority.
4. **Content and authority checks on both generations:**
   - page integrity, foreign keys and current schema;
   - audit chains verify (current chain, sealed segments, catalog);
   - exactly one active Owner in each;
   - G's Owner is the initiator; G′'s Owner is the initiator (rotation) or the recipient (transfer), and the outgoing Owner of a transfer is disabled without an envelope in G′;
   - the business tables (school profile, academic years, classes, students, enrolments) have an identical logical digest in G and G′;
   - the same license entitlement, and a G′ revision floor not lower than G's;
   - the installed license, or a valid pending reissue, matches the entitlement.
5. **The successor confirms explicitly.** The successor is the Owner of G′, who presents RK′ and sets a new password under the normal password policy. Validation never commits by itself; failed sign-ins never trigger it.
6. **The commit reuses the reviewed protocol.** P7 (marker replace with read-back), then P7a (witness under the current guard key). From that point on the installation is an ordinary S4a, and ordinary rules apply.
7. **Fresh authentication as the successor.** The coordinator wipes its keys, then runs the standard Owner recovery against the now-selected G′. That recovery re-authenticates RK′ independently, re-binds the device if needed, issues a pending replacement recovery key (RK′ stays valid until it is confirmed), and lands in the normal maintenance sequence (P8 roll forward, backup offer, retirement of G).

**Still not allowed:**
- choosing a generation by directory order, time stamps, marker text, a plaintext flag, the largest number or an old recovery key;
- any arbitrary generation selector;
- rolling back to G on RK_G alone: RK_G presented to sign-in or recovery in this state returns `GenerationAmbiguous` and changes nothing;
- completion without RK_G when the witness is lost;
- keeping LMK_G under LMK_G′, exporting or persisting it.

**Unchanged:** proven pre-commit interruption rolls back; committed interruption rolls forward; stable and committed recovery need only the current recovery key; a completed transfer leaves the recipient as the sole active Owner and never requires the outgoing Owner afterwards.

## Availability trade-off (stated to the user)

- The exceptional path needs **both** keys. For an interrupted **transfer**, RK_G belongs to the outgoing Owner, so their cooperation is needed. They type it separately; it is never shown to the recipient.
- **If either key is lost,** the installation stays fail-closed with both generations preserved. Nobody, including the publisher, can decrypt it, and no support backdoor exists.
- If G was already partly retired (possible only after tampering with a committed installation), its database is missing, the source cannot be authenticated, and the state stays fail-closed.

## State-transition table

| Step | Durable change | Interrupted after it | Credential needed next |
|---|---|---|---|
| A0 detect (pre-unlock: marker valid, witness absent, exactly one real final-name candidate, no staging directory) | none | unchanged | — |
| A1 validate (both keys, lineage, content, license) | failure throttle and pre-unlock journal only | unchanged ambiguous state | RK_G and RK′ |
| A2 explicit confirmation; admission under the gate (context current, not expired, no lock since, structure unchanged, G′ re-checked) | journal record | unchanged | RK_G and RK′ |
| A3 marker V2 = G′ (P7 protocol, read-back on error) | marker | S4a without witness: ordinary recovery or sign-in of G′ follows the marker | RK′ only (or the G′ password where the device secret still works) |
| A4 witness = G′ (op id) | witness | S4a | RK′ only |
| A5 standard recovery of the successor on G′ (re-binding, new password, pending replacement key) | existing recovery transitions | existing recovery restart rules (tested) | RK′ until the replacement is confirmed |
| A6 maintenance in the successor session that A5 opened with a fresh RK′ authentication (or at the next successor sign-in): P8 `committed`, backup offer, retirement of G | existing maintenance transitions | existing maintenance restart rules | successor password |

Cancellation, a lock, or the 15-minute context expiry before A3 wipes the context and changes nothing. After A3 the commit is never undone.

## Consequences and limits

- A fake candidate with its own known key cannot authorize anything without RK_G, because the authenticated source row in G names the exact operation and target.
- **Residual (documented):** an attacker who holds LMK_G (for example, a former Owner after a completed transfer, before retirement), has write access to `installation/` and can remove the witness, could edit G's source row and build a matching candidate with their own key. That is a forged history by a holder of a key for that generation (outside the guarantees, like T-31) and needs file-system control. It is bounded by retirement (R6) and is visible in the audit trail. A local administrator and a full-folder rollback stay outside the guarantees (T-05).
- No new cryptographic primitive or construction, no format change: the coordinator only reads existing authenticated records and reuses the P7/P7a writes.
