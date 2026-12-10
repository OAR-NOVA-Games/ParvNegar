# Crash-safety evidence (Phase 3A)

**Harness:** `tests/ParvNegar.FaultHost` kills its own process (`Process.Kill`) at a named `FaultPoints` point. No `finally` block, `Dispose` or flush runs. The test then opens the installation with a fresh SessionManager. Every case runs on all four combinations in `test.ps1`; the architecture is asserted, and the child runs the same architecture as the test.

**Test class:** `tests/ParvNegar.Application.Tests/GenerationCrashTests.cs`, 30 scenarios. Each runs on 4 combinations in `test.ps1`: 120 executions on the final source.

| Group | Cases | Fault points | Asserted after restart |
|---|---|---|---|
| Rotation before the commit | 10 | after-begin, after-copy, before-rekey, after-rekey, after-rekey-verified, after-staging-commit, after-owner-envelope, after-pending-recovery, after-confirm, after-staging-rename | Marker still V1; `InterruptedOperationRolledBack`; no generation directory; records equal; audit intact; the shown key is invalid; the old key recovers; no plaintext |
| Rotation after the commit | 3 | after-marker, after-witness, after-commit-recorded | Marker V2; the old key is refused; roll forward through maintenance; records equal; audit intact; the witness equals the marker; the new key recovers |
| Retirement and offer decision | 4 | retire.after-retiring, retire.during, retire.after-complete, backup-offer.after-decision | The next sign-in finishes retirement; `Authenticated`; legacy files gone; records equal |
| Backup offer | 1 | backup-offer.after-archive | The offer is shown again; nothing retired |
| Rollback interrupted | 2 | rollback.before-delete, rollback.after-delete | The rollback is repeated; the old key recovers |
| No witness at S3′ | 1 | after-staging-rename, then the witness is deleted | `GenerationAmbiguous` (was `GenerationInvalid` before D-3A-11); no session; the marker still selects G; both generations kept; nothing deleted |
| S3′ then Windows reinstall | 1 | after-staging-rename, then the DPAPI machine key changes | Recovery with RK_G returns `GenerationAmbiguous` without an exception and writes nothing; RK′ alone returns `InvalidCredentials`; both generations kept |
| Transfer | 4 | after-staging-commit, after-confirm (rolled back); after-marker, after-commit-recorded (committed) | Exactly one active Owner; recipient role and credentials as expected; outgoing Owner refused after the commit |
| License import | 3 | after-pending-file, after-floor-commit, after-promote | The higher revision is installed; no pending file; the floor refuses revision 1 |
| Native rekey (timed) | 1 | `signal:rotation.before-rekey`, then the parent kills | No plaintext in any file, including the hot `-journal`; rolled back; records equal. A hot journal was present at the kill in 3 of 3 observed runs (150,000 rows). **Not a deterministic native fault point** |

**Not covered:**
- physical power loss (a VM hard reset is a release gate);
- kills inside other native calls;
- real Windows lock, suspend or user-switch events during a rotation (the ordering is tested in process: `RotationTests.Lock_racing_the_confirmation_…`, `Lock_after_commit_admission_…`).

## Ambiguous S3′ completion (D-3A-11, added 2026-12-10)

`AmbiguousGenerationTests.Completion_killed_at_each_durable_step_is_restartable_and_never_strands_recovery`: 8 cases per combination. Each case first kills a real child process (`lmk-rotate`) at `rotation.after-staging-rename`, changes the simulated DPAPI machine key (reinstall), then kills a second child process (`ambiguous-complete`) at the listed point.

| Fault point | Marker after restart | Asserted after restart |
|---|---|---|
| `ambiguous.after-admission` | G (legacy) | Nothing committed; completion is offered again and succeeds with both keys |
| `ambiguous.after-marker`, `ambiguous.after-witness` | G′ | Completion no longer offered; RK_G refused; standard recovery with RK′ succeeds |
| `rebind.after-pending-device`, `rebind.after-commit`, `rebind.after-device-replaced`, `recovery.after-password-commit`, `recovery-key.before-presentation` | G′ | The successor's standard recovery with RK′ resumes; RK_G refused |

Every case then confirms the replacement key, finishes maintenance (P8, backup decision, retirement), and checks: records equal to before the rotation, audit intact, exactly one active Owner, and no plaintext key, password or student name in any file.

Also: `Retirement_after_completion_killed_midway_finishes_at_the_next_sign_in` (child kill at `retire.during` after a completion).
