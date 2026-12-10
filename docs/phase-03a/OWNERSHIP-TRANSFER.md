# Ownership transfer

- **Policies:** D-3A-06 and D-3A-07, approved 2026-12-04.
- **Design:** PHASE-03A-DESIGN §10 and §18.10.
- **Code:** `SessionManager.BeginTransfer` → the shared coordinator (`BeginOperation`, `PrepareTarget`, `Commit`). There is no second commit protocol.

## Behaviour (tested)

| Property | Test |
|---|---|
| Exactly one active Owner before and after; the transaction checks the count | `TransferTests.Transfer_to_an_existing_delegate_…`, `GenerationCrashTests.Transfer_killed_keeps_exactly_one_owner_…` |
| Current Owner re-authenticates (ticket with intent `Transfer`) | `RotationTests.Tickets_are_single_use_…` |
| An existing-delegate recipient proves the current password, throttled like sign-in | `TransferTests.Invalid_recipients_and_wrong_recipient_password_…` |
| A new recipient sets credentials personally | `TransferTests.Transfer_to_a_new_account_…` |
| Refused: self, disabled, deleted, unknown or duplicate recipient | same |
| Fresh LMK and a fresh recovery key confirmed by the recipient | coordinator; `GenerationCrashTests` (transfer points) |
| Outgoing Owner disabled, no envelope; old password and old recovery key refused | `TransferTests.Transfer_to_an_existing_delegate_…` |
| Other delegates keep their permissions and are re-enrolled | same |
| Cancel or an interruption before the commit keeps the outgoing Owner | `TransferTests.Cancelled_transfer_…`, crash tests |
| `SetRole` never creates an Owner; a disabled former Owner cannot be re-enabled | `TransferTests.Invalid_recipients_…`, `…existing_delegate_…` |
| License and school data unchanged; no publisher involvement | records digest equal; floor test `LicenseFloorTests.Floor_survives_rotation_and_transfer` |
| Cross-edition: transfer by one build, sign-in by all four | `Run-CrossEdition.ps1` (GEN_TRANSFER, GEN_VERIFY) |
| Transfer interrupted after P6 with the witness lost: the outgoing Owner's RK_G plus the recipient's RK′ complete it forward for the recipient only (D-3A-11) | `AmbiguousGenerationTests` (existing delegate, new account, committed with reverted marker); `Run-CrossEdition.ps1` (GEN_INTERRUPT_COMMIT transfer, GEN_COMPLETE) |

## Not guaranteed (shown in the Persian UI)

- A local administrator keeps access.
- A person who watched the new credentials being typed knows them.
- A person who copied the data, a backup or the LMK earlier keeps that copy.

## Interrupted transfer without a verifiable witness (D-3A-11, 2026-12-10)

- Both keys are needed: the outgoing Owner's previous recovery key (provenance only) and the recipient's new recovery key. The successor named in the flow must be G′'s Owner, so the completion can only finish the transfer; it cannot hand the installation back to the outgoing Owner.
- The Persian screen asks the outgoing Owner to type the previous key personally and not to show it to the recipient.
- If the outgoing Owner is unavailable or refuses, the installation stays closed and both generations are kept. This is the stated availability trade-off.
