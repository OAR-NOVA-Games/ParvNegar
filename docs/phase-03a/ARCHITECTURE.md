# Phase 3A architecture (as implemented)

**Normative design:** PHASE-03A-DESIGN.md, especially the §18 amendment. This document maps the design to the source code. Phase 1 and Phase 2 architecture documents still apply, except where stated here.

## 1. Components

| Concern | Source | Design |
|---|---|---|
| Generation layout, marker V1/V2, path checks, durable replace, witness, pre-unlock selection | `src/ParvNegar.Application/Security/Generations.cs` (`GenerationLayout`, `SafePaths`, `DurableFile`, `GenerationWitness`, `GenerationResolver.Resolve`); `Infrastructure.cs` (`InstallationMarker`) | §4.1, §18.1, §18.2 |
| Generation identity and license-floor columns, rotation rows, compare-and-set | `GenerationStore.cs` | §18.3, §18.6, §18.8 |
| Schema 3 | `src/ParvNegar.Storage/Migrations/0003_generations_and_license_floor.sql` | §18.6 |
| Post-unlock authority, rollback of an uncommitted operation, license gate, maintenance, safe delete | `SessionManager.Generation.cs` (`VerifySelectedGeneration`, `FinishSignIn`, `RollbackIfFrozen`, `LicenseGate`, `EvaluateMaintenance`, `ImportLicenseSignedIn`, `SafeDelete`) | §18.1, §18.3, §18.5, §18.8 |
| Re-authentication ticket, rotation and transfer coordinator, commit, abort, backup offer, retirement | `SessionManager.Rotation.cs` (`Reauthenticate`, `BeginOperation`, `PrepareTarget`, `ConfirmOperationRecoveryKey`, `Commit`, `Abort`, `AbandonRotation`, `CreateFreshBackup`, `DeclineFreshBackup`, `TryRetire`, `WriteVerifiedBackup`) | §4.2, §18.3, §18.4, §18.9, §18.10 |
| Sealed audit segments and catalog | `AuditLog.cs` (`SealAndTransition`, `Verify`, `Prune`, PNAS1 encoding) | §18.7 |
| Sign-in and recovery along the selected generation | `SessionManager.Auth.cs` (`Login`, `OpenAndValidate`), `SessionManager.Recovery.cs` (`RecoverOwner`, `RebindDevice`) | §18.3 |
| Signed payload identity, `Conflict` status | `src/ParvNegar.Licensing/Artifacts.cs` (`LicenseCheck.PayloadSha256`, `Staged`) | §18.8 |
| Logical database equality, in-memory backup entries | `src/ParvNegar.Storage/EncryptedDatabase.cs` (`DatabaseDigest`), `BackupArchive.cs` (`FromBytes`, `FromMasterKey`, stage hook) | §6.4, §18.9, §13 |
| Persian UI | `src/ParvNegar.App/ViewModels/SecurityPages.cs`, `Views/Pages/RotationView.xaml`, `MaintenanceView.xaml`, `LicenseRepairView.xaml`, `SecurityView.xaml`, `Strings.cs` | §11 |
| Ambiguous S3′ dual-key completion (D-3A-11) | `SessionManager.AmbiguousGeneration.cs` (`FindAmbiguousCandidate`, `ValidateInterruptedGeneration`, `ProveLineage`, `CompleteInterruptedGeneration`), `RecoverOwnerCore` in `SessionManager.Recovery.cs`; UI `InterruptedOperationPageViewModel`, `Views/Pages/InterruptedOperationView.xaml` | §18.13, ADR-P3A-05 |
| Crash points | `DataRootGuard.cs` (`FaultPoints`), `tests/ParvNegar.FaultHost` | §14 |

## 2. States

`AppState` gains two restricted states:
- `SecurityMaintenance`: an Owner-only post-commit flow; also shown while a rotation runs in the session.
- `LicenseRepairRequired`: Owner only; only a license import is allowed.

`SessionMode` (`Normal`, `Maintenance`, `LicenseRepair`) is enforced in `Demand`. Every business permission is refused unless the mode is `Normal` and no operation is running or frozen.

## 3. Deviations from the design text (recorded, not hidden)

- **§18.2, directory flush:** the design mentions a best-effort `FlushFileBuffers` on the `generations` directory after P6. It is **not implemented**. The empty `FlushDirectory` method was removed in `90b56f1`, and the call site documents the omission. Before P6, every file in the staging generation is closed:
  - the database is written by SQLite with `synchronous=FULL` and the connection disposed, with pools cleared;
  - the envelopes are written by `AtomicFile` (write-through, `Flush(true)`).

  P6 is `Directory.Move`, which is MoveFileEx without write-through. Under the tested **process-crash** model, the rename is atomic (NTFS metadata journaling), and a failed rename is rolled back by `Abort`. P7 is `MoveFileExW(REPLACE_EXISTING | WRITE_THROUGH)`, and an error is followed by a read-back of the marker. **Physical power-loss durability is not claimed:** a VM hard reset on disposable synthetic installations, plus real filesystem and device durability qualification, are mandatory pre-release gates.
- **Reported commit with P8 incomplete:** if the marker read-back proves the commit but the P8 database update fails, `Commit` returns `CommittedPendingMaintenance` (changed 2026-12-10; it previously reported `Success`). The commit is durable, the new recovery key is valid, and the next Owner sign-in finishes P8 (roll forward, S4a). The UI says so in Persian and never claims completion.
- **§18.1, witness at setup:** setup writes the generation-1 witness immediately after publishing the installation. Installations created before Phase 3A get it at their first schema-3 sign-in. That is the normal case, and no `security.failure` is recorded for it.
- **§18.8, setup floor:** setup records the verified license's revision and payload hash in the encrypted floor (state 1). The migration path (state 0) applies only to Phase 2 installations.
- **§18.8, revision-1 anchor:** an anchor whose `max_revision` is 1 counts as no ordering evidence, because revision 1 is the minimum of every license. It is also the placeholder that the Phase 2 anchor restore wrote. Without this rule, a Phase 2 placeholder would have forced a reissue for a legitimate revision-1 license.
