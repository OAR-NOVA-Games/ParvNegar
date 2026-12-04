# Phase 3A UI report

**Evidence run (final source `3cc4783`):** `tools/Run-UiSmoke.ps1`, Modern net10 x64 and Legacy net48 x86, both **PASS** (31 steps, every screen captured in Light and Dark).
- Reports: `screenshots/ui-flow-net10-x64.tsv`, `screenshots/ui-flow-net48-x86.tsv`.
- Screenshots: `screenshots/21…29-*-{light,dark}.png`, from the Legacy x86 run.
- Synthetic installation; the recovery key on screen is replaced by a labelled non-functional sample.

| Step | Screen | Notes |
|---|---|---|
| 21 | Security status | Generation number, recovery-key status, recorded license revision, accounts awaiting a temporary password. The rotation and transfer cards are below on the same page |
| 22 | Rotation: consequences and re-authentication | Persian consequences list; password box (code-behind; cleared after use) |
| 23 | New recovery key and confirmation | The key in an LTR code box (sample); clipboard warning; the commit happens only after the last group is typed |
| 24 | After the commit | The session ends; the success message appears only after P8 verification |
| 25 | Post-commit maintenance: fresh-backup offer | Passphrase twice; "decline" warning states the dependency on the confirmed key and existing backups |
| 26 | After the decline | Previous generation retired; back to the workspace |
| 27 | Interrupted-operation notice | A real rollback (lock before commit), then Owner sign-in; the workspace banner tells the Owner that the new key is invalid and the previous one valid |
| 28 | Ownership transfer | Recipient choice (existing delegate or new account), handover warning, recipient passwords |
| 29 | License repair (real state) | **End to end:**<br>1. revision 2 (reissue, same license id) is accepted;<br>2. sign-out;<br>3. the anchor is deleted and revision 1 is copied back by hand;<br>4. the Owner signs in through the Login page and lands in `LicenseRepairRequired`;<br>5. the flow checks that `Run(student.view)` is refused (`check … protected access refused=True`). |
| 30 | Repaired | Revision 2 imported on the repair page; back to the workspace |

**Defects found and fixed in this run:**
1. The workspace had no message banner, so the rollback notice was invisible. A banner was added.
2. The backup passphrase repeat field reused the "repeat new password" label. It now has its own label.

**Known issues (not fixed in this phase):**
- In the Dark theme, the Security page scroll bar uses the light system style. This is cosmetic and pre-existing.
- In the repair state, the license status line reuses the Phase 2 "superseded" text ("a newer revision of this license is installed"). It refers to the recorded floor, not to the installed file. This is wording only.

**Rules kept:**
- Persian RTL strings live in `Strings.cs`; codes, ids and paths are shown in LTR runs.
- Raw exception text is never shown; every `RotationResult` and `AuthResult` maps to a Persian message.
- Long operations run on background tasks with real stage text.
- Branding, the school title, Vazirmatn and both themes are unchanged.
