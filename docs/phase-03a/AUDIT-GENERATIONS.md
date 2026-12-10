# Audit history across key generations

- **Design:** PHASE-03A-DESIGN §18.7 (supersedes §8.1).
- **Decision:** D-3A-03.
- **Code:** `AuditLog.cs`.
- **Format:** this document extends `docs/phase-02/AUDIT-LOG-FORMAT.md`.

## Format

- **Current generation:** the HMAC chain, unchanged from Phase 2. It covers `seq > audit_state.anchor_seq`. New field values have U+0000 and U+001F replaced with U+FFFD, so the separator encoding cannot be ambiguous for new rows.
- **Historical generations:** `audit_segment` rows. The keyless SHA-256 chain `PNAS1` is computed over length-prefixed big-endian fields, with null distinct from empty.
  - `h_0` binds the install id, the generation id and number, the operation id, `first_seq` and the anchor MAC at sealing time.
- **Catalog:** `audit_catalog.state_mac` is an HMAC under the current audit key over:
  - install id, current generation, chain anchor;
  - the base hash and the count of dropped descriptors;
  - every retained descriptor with its mutable pruning anchor.
- **Transition:** the new chain's anchor is `SHA-256("ParvNegar/v1/audit-transition" ‖ descriptor)`. The first event `audit.generation_transition` names the sealed final hash.

## Limits

- **Retained events:** at most 50,000, across all generations.
- **Retained descriptors:** at most 16. Older descriptors are folded into `base_hash`, which bounds the metadata.
- **Verification** reports current-chain events, historical events re-hashed, retained segments and dropped segments. Pruned or dropped history is never reported as verified.
- **Measured:** 50,000 retained events across two generations verify in 213 ms (net10 x64, `AuditGenerationTests.Maximum_retained_events_…`). See PERFORMANCE-REPORT for sizes inside a rotation.

## Tests

- **`AuditGenerationTests`:**
  - 20 generations with 4 descriptors retained;
  - pruning into sealed segments, including fully pruned segments;
  - empty generations;
  - wrong key;
  - separator neutralisation;
  - Phase 2 rows;
  - maximum events.
- **`RotationTests.Each_kind_of_historical_audit_tampering_is_detected`** (10 cases):
  - an edited historical row;
  - a deleted or moved row;
  - a removed whole segment;
  - an edited final hash, anchor or generation id;
  - an edited catalog;
  - a re-tagged generation;
  - a forged transition detail.
- **`RotationTests.Rotation_stops_when_the_current_audit_chain_does_not_verify`:** a corrupt history is never sealed.

## Not claimed

- Non-repudiation.
- Protection against holders of the current LMK.
- Protection against forgery of old events before sealing by holders of the old key.
- Detection of a full rollback.
- A seal attests that the chain verified at sealing time; it does not re-verify the original MACs.
