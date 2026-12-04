# Durable recovery matrix

Every row is checked by a child-process kill test (`tests/ParvNegar.Application.Tests/GenerationCrashTests.cs`). After the kill, a fresh SessionManager checks:
- which password signs in and which recovery key works;
- that exactly one Owner exists;
- that the records are equal to before the operation;
- that the audit chain and sealed history verify;
- that no plaintext secret (passwords, both recovery codes, record canaries) is on disk.

| Interrupted after | Authoritative | Owner password | Valid recovery key | Next Owner sign-in |
|---|---|---|---|---|
| `rotation.after-begin` … `rotation.after-staging-rename` (10 points) | G | old (unchanged) | RK_G; the shown RK′ is invalid | `InterruptedOperationRolledBack`, then normal |
| native rekey (timed kill) | G | old | RK_G | rolled back |
| `rotation.after-marker`, `after-witness`, `after-commit-recorded` | G′ | same password (rotation) / recipient's (transfer) | RK′ only | maintenance, roll forward |
| `retire.after-retiring`, `retire.during`, `retire.after-complete`, `backup-offer.after-decision` | G′ | new | RK′ | retirement finishes at sign-in |
| `backup-offer.after-archive` | G′ | new | RK′ | the offer is shown again; nothing retired |
| `rollback.before-delete`, `rollback.after-delete` | G | old | RK_G | the rollback is repeated |
| `license.after-pending-file`, `after-floor-commit`, `after-promote` | — | — | — | the higher revision is installed; the floor is monotonic |
| transfer: before commit (2 points) | G | outgoing Owner | RK_G | the recipient is still a delegate |
| transfer: after commit (2 points) | G′ | recipient | RK′ | the outgoing Owner is refused |
| S3′ without a witness (tamper or Windows reinstall) | undecidable | old password still opens G; the device-bound G′ envelope is unusable after a reinstall | RK_G opens G; RK′ (confirmed in staging) opens only the unselected G′ | **fails closed** (`GenerationInvalid`), nothing deleted; **no Owner workflow resolves it yet** (PHASE-03A-REPORT §8) |
| Windows reinstall on a stable or maintenance generation | marker's generation | — | current RK | one maximum throttle wait, then recovery and re-binding work; the witness is rewritten (`RotationTests.Windows_reinstall_…`) |

**Not claimed:** physical power loss (a kill is not a power cut), and full-folder rollback.
