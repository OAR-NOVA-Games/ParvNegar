# Rotation and transfer state machine

**Consolidated document.** The authoritative table is PHASE-03A-DESIGN §18.3. It supersedes the draft in §4.6.

## Durable states and who acts

| State | Detected by | Next action | Actor |
|---|---|---|---|
| S0 / S6 | no open row, or target `complete` | none | — |
| S1–S3′ | `source` row in the selected generation | `RollbackIfFrozen`: the exact target staging and final directories are deleted (only with a witness that names G when a final-name target exists), then the source row | Owner sign-in or recovery; delegates get `MaintenanceInProgress` |
| S4a | target `confirmed` in the selected G′ | `EvaluateMaintenance`: set `committed` (roll forward); the witness is rewritten | Owner sign-in or recovery |
| S4b | target `committed` | backup offer (`CreateFreshBackup`, `DeclineFreshBackup`) | Owner |
| S5 | target `retiring` | `TryRetire` (automatic at sign-in; `RetryRetirement` when blocked) | Owner |

**Locks and cancellation:**
- `CancelOperation` works before admission.
- A lock in S1–S3 abandons the operation: staging is removed at once, and the source row is removed at the next Owner sign-in.
- After admission, a lock cannot undo the commit.
