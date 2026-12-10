# Phase 3A decision register

All earlier decisions stay in force: `docs/phase-01/DECISION-REGISTER.md` and `docs/phase-02/DECISION-REGISTER.md`. An Open or Proposed item is never treated as approved.

## Approved

| ID | Decision | Status | Source |
|---|---|---|---|
| P3A-SCOPE | Phase 3A scope: deterministic backup concurrency test, LMK rotation architecture, database rekeying, crash-safe generation switching, recovery-key lifecycle, account-envelope replacement and re-enrolment, revoked accounts, audit history across generations, durable license revision floor, dedicated ownership transfer, Persian security UI, cross-edition and crash-safety qualification | **Approved 2026-12-04** | Owner Phase 3A prompt §5 |
| P3A-GATE | No irreversible rotation or ownership-transfer operation is implemented before the owner approves the detailed design (PHASE-03A-DESIGN) | **Approved 2026-12-04** | Prompt §7 |
| P3A-BASE | Phase 3A baseline: `main` at `9cc5a1ce10c21fbab876718ed4f49c9fb0f53330` (merge of PR #3, parents `0c63d8f` and `ea2d931`) | **Recorded 2026-12-04** | Prompt §2 |
| P3A-BKTEST | Backup concurrency race is fixed with deterministic synchronization only; no sleeps, retries, exclusions, weaker assertions or KDF changes | **Approved 2026-12-04**; implemented (PHASE-03A-DESIGN §13) | Prompt §6 |
| CI-TARGET | Unchanged: target 200, warning 300 Linux-minute equivalents per month | Approved 2026-12-04 (Phase 2) | Prompt §21 |

## Design-gate decisions (approved 2026-12-04 by the owner's design-approval prompt, with the corrections in PHASE-03A-DESIGN §18)

| ID | Approved policy | Status |
|---|---|---|
| D-3A-01 | Generation directories and one atomic marker publication as the logical commit point (option C). The marker is a locator, plus a guard-key generation witness (§18.1) | **Approved 2026-12-04** |
| D-3A-02 | Before the marker commit, a restart rolls back (including S3 and S3′). After it, roll forward; never fall back to the old generation | **Approved 2026-12-04** |
| D-3A-03 | H2 keyless sealed audit segments; no historical LMK or HMAC key retained; canonical encoding, authenticated catalog and bounded retention (§18.7) | **Approved 2026-12-04** |
| D-3A-04 | Retained active delegates are re-enrolled through the existing reset, temporary-password and mandatory-change flow; permissions kept; old envelopes invalid | **Approved 2026-12-04** |
| D-3A-05 | The same license revision with different signed content fails closed into restricted license repair. A higher valid revision of the same entitlement is the normal repair | **Approved 2026-12-04** |
| D-3A-06 | Ownership transfer is authorized for Phase 3A with the policies of prompt §5 (§18.10) | **Approved 2026-12-04** |
| D-3A-07 | An existing-delegate recipient proves their current password and sets a new one. A new recipient sets credentials personally | **Approved 2026-12-04** |
| D-3A-08 | Re-authentication at most 2 minutes old at operation start, measured on the monotonic clock and bound to session, installation, operation and intent. It is not a deadline for the native rekey | **Approved 2026-12-04** |
| D-3A-09 | A minimal Owner-only encrypted backup dialog after a successful rotation or transfer; the full UI stays Phase 6 | **Approved 2026-12-04** |
| D-3A-10 | No extended retention: retire promptly after the verified commit and the fresh-backup offer (accepting is optional; a failed or declined backup is never shown as success) | **Approved 2026-12-04** |

## Recovery-gap amendment (approved 2026-12-10 by the owner's recovery-gap closure prompt)

| ID | Approved policy | Status |
|---|---|---|
| D-3A-11 | Narrow amendment to D-3A-02 for the ambiguous S3′ state (marker selects G, a final-name target G′ exists, the witness is absent or unverifiable). **Explicit forward completion only**, never automatic and never backwards. The current format offers no independent lineage proof for RK′ alone, so the approved conservative fallback applies: RK_G (source provenance only) and RK′ (successor authority) are both authenticated, the authenticated source and target rows must agree, both generations are checked, and the successor confirms. The commit reuses P7/P7a, then standard recovery of the successor. A missing key, a contradiction or unprovable authority stays fail-closed. Ordinary rollback, roll-forward and recovery are unchanged. ADR-P3A-05 | **Approved 2026-12-10** (policy); mechanism selected per the prompt's §3 decision rule |
| P3A-MERGE-HOLD | PR #4 is not authorized to merge on the earlier green CI; the old merge command for `687d7fa` is superseded | **Recorded 2026-12-10**; **released 2026-12-10** for head `f35d7d7` only (P3A-MERGE) |

## Merge and closure (2026-12-10)

| ID | Decision | Status | Source |
|---|---|---|---|
| P3A-MERGE | One controlled normal merge commit of PR #4 at head `f35d7d7754de2384cb07e17e464d43462927a47a` onto `main` `9cc5a1ce10c21fbab876718ed4f49c9fb0f53330`, after an exact-state preflight. Result: `502586b29e5538c60dc6e4fd1513fda23d2fa1fa`, tree identical to the qualified merge ref; post-merge run 48563250649 passed by evidence reuse | **Approved and executed 2026-12-10** | Owner merge-approval prompt |
| P3A-CLOSED | Phase 3A is accepted and closed **for continued development only**, not for commercial release. D-3A-11 stays in force: dual recovery keys, forward-only, never automatic. Loss of either key leaves the ambiguous installation closed; no support backdoor. The release gates in PHASE-03A-REPORT §10 stay open | **Recorded 2026-12-10** | Owner merge-approval prompt §5 |
| P3A-DOCS | One documentation-only follow-up PR records the merge and the final evidence; it is not merged without owner review | **Approved 2026-12-10** | Owner documentation-closure prompt |
| CI-TARGET | Unchanged: CI-2, all four build targets, target 200 and warning 300 Linux-minute equivalents per month. December 10 runs: 67 Windows and 14 Linux rounded minutes, 148 equivalents under the 2× planning convention (not verified billing) | **Reconfirmed 2026-12-10** | Owner merge-approval prompt §6 |
