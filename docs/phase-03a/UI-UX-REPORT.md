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
- ~~In the repair state, the license status line reused the Phase 2 "superseded" text.~~ **Fixed 2026-12-10:** the line now says that the recorded revision floor is newer than the installed license.

**Rules kept:**
- Persian RTL strings live in `Strings.cs`; codes, ids and paths are shown in LTR runs.
- Raw exception text is never shown; every `RotationResult` and `AuthResult` maps to a Persian message.
- Long operations run on background tasks with real stage text.
- Branding, the school title, Vazirmatn and both themes are unchanged.

## 8. Ambiguous interrupted operation (D-3A-11, ADR-P3A-05), added 2026-12-10

`tools/Run-UiSmoke.ps1` now continues after step 31:
1. `ParvNegar.DevTool gen-interrupt-commit` signs in, prepares a real rotation, confirms the new key and kills its own process right after P6. The product binary has no fault hook.
2. The script removes the witness file (no other change).
3. `ParvNegar.exe --smoke <out> --flow-ambiguous` drives steps 33–41 in Light and Dark. Report: `ui-flow-ambiguous.tsv`.

| Step | Screen | Notes |
|---|---|---|
| 33 | Sign-in refused, completion page opened | `GenerationAmbiguous`; no session (checked). The login and recovery pages show the entry "تکمیل عملیات امنیتی نیمه‌کاره" only when the pre-unlock hint is true |
| 34 | Swapped keys | Refused with a Persian message; nothing written |
| 35 | Both keys verified | Non-sensitive summary only: operation kind, generation numbers (Persian digits), successor username (LTR) |
| 36 | Weak password | Password policy message; the verified summary is kept |
| 37 | Replacement recovery key | Explicit acknowledgement checkbox; the key is shown redacted in evidence |
| 38 | Maintenance | P8 roll forward and the backup offer after the replacement key is confirmed |
| 39 | Workspace | Previous generation retired after the decline |
| 40 | Old keys refused | The previous source key returns `InvalidCredentials`; the successor signs in with the new password |
| 41 | Sign-out | No session after lock |

**Layout rules:** both recovery-key fields are masked `PasswordBox` controls with LTR flow and the code font; they are cleared after each attempt and never copied to the clipboard. The page explains in Persian why both keys are needed, that the completion goes forward only, that the old key alone never rolls back, and what happens if a key is lost. One message banner sits under the introduction, so every result is visible without scrolling.

**Results:**

| Build | Steps 01–31 | Steps 33–41 |
|---|---|---|
| Modern net10 x64 | PASS (exit 0) | PASS (exit 0) |
| Legacy net48 x86 | PASS (exit 0) | PASS (exit 0) |

Both final runs used the locked build after the banner and Persian digit adjustments. The smoke reports identify the x64 and x86 processes and include the actual interruption and recovery. The first Legacy x86 attempt returned exit 3 after file I/O failed while preparing rotation in a longer synthetic output directory. The same binary passed with the shorter `artifacts/q3a-l86` output directory. Use a short synthetic output path on Legacy. Local logs: `artifacts/logs/phase-03a-closure-ui-net10-x64.log`, `phase-03a-closure-ui-net48-x86.log` (first attempt), and `phase-03a-closure-ui-net48-x86-retry.log`.
