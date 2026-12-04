# ADR-P3A-02: Keyless sealed audit segments

- **Status:** Accepted, 2026-12-04 (D-3A-03, with corrections).
- **Context:** rotation changes the audit HMAC key. Keeping old keys would let anyone who later holds them forge old events, and keeping old LMKs defeats rotation.
- **Decision:**
  - At rotation, verify the old chain with its key, then seal it as a keyless SHA-256 chain (`PNAS1` canonical encoding).
  - Record an immutable segment descriptor and authenticate all descriptors, pruning anchors and catalog state with an HMAC under the current audit key (`audit_catalog.state_mac`).
  - One global sequence. At most 50,000 retained events and at most 16 retained segment descriptors; older ones are folded into a running base hash.
- **Consequences:**
  - Historical verification needs no old key.
  - A seal attests to verification at sealing time.
  - Holders of the current LMK can rewrite history. Pruned history is reported as pruned, never as verified.
