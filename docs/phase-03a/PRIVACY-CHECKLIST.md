# Privacy checklist (Phase 3A)

| Item | Status | Evidence |
|---|---|---|
| Synthetic data only (tests, cross-edition, screenshots, performance) | Yes | Test sources; `Run-CrossEdition.ps1` and `Run-Performance.ps1` use generated names and random synthetic passwords |
| No plaintext password, recovery key or record canary on disk after any operation or crash, including staging, rekey journals and pending files | Tested | `Gen.AssertNoPlaintext` in RotationTests and GenerationCrashTests; `ProviderRekeyTests` journal scan |
| Recovery key shown once; never logged, stored or copied to the clipboard | Yes | `RotationPageViewModel` (code-behind only); screenshots show a labelled non-functional sample |
| Audit events: identifiers and outcome codes only | Yes | New kinds: `lmk.rotation.*`, `audit.generation_transition`, `ownership.transfer`, `license.floor`, `backup.create`, `generation.retired` |
| Backup contains no license, device secret or envelope | Tested | `RotationTests.Fresh_backup_is_verified_restorable_…` (entry list) |
| Real student data | Never used | — |
| Network | None (offline) | No network code added |
