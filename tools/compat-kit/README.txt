ParvNegar Phase 1 compatibility kit (follow-up build) (internal engineering build - NOT for customers)

What it contains
  legacy-x86, legacy-x64   .NET Framework 4.8 builds (Windows 7 SP1, 8.1, 10, 11)
  modern-x86, modern-x64   .NET 10 builds, framework-dependent (Windows 10 1607+ / 11).
                           Needs the .NET 10 Desktop Runtime installed; skip on Windows 7/8.1.
  Each folder: app\ParvNegar.exe (development shell) and devtool\ParvNegar.DevTool.exe (checks).

Before running
  Windows 7 SP1 / 8.1: install .NET Framework 4.8 (offline installer ndp48-x86-x64-allos-enu.exe).
  On 32-bit Windows only the x86 folders can run; x64 failures there are expected.
  No administrator rights and no internet connection are needed.

Run
  Double-click RUN-COMPAT.cmd. For each build the OAR NOVA splash appears for 2 seconds, then a
  ParvNegar window opens, resizes itself several times and closes by itself.
  Close or minimize other windows first and do not use the computer while it runs: screenshots are
  copied from the screen, so the shell refuses to save one when another window covers it
  (the result then shows a capture failure instead of a picture of your other windows).

Send back
  The folder results-<COMPUTERNAME>. It contains OS information, the hotfix list, check results,
  screenshots of the development shell and synthetic test data sets (scratch keys, no real data).
  The license-signals files show only whether each hardware signal could be read and short hash
  prefixes; they contain no serial numbers or other raw hardware identifiers.
  Please also note: Windows edition, RAM, screen resolution, and any error dialog you saw.

The interop folders let the engineering team open data created on this machine with the other
editions (cross-machine interoperability). They contain only invented test records.

Manual security checks (Phase 2 review follow-up) - about 15 minutes, synthetic data only
  These checks need a signed-in development installation with invented data. Engineering prepares
  it on the test PC (development license, synthetic owner account, development build only; it is
  never a real school installation and never real student data). Do not run them on a PC that
  holds a real ParvNegar installation.
  Write PASS or FAIL and the Windows version for each line in results-<COMPUTERNAME>\manual.txt.
   1. Second copy: while ParvNegar is open, start it again. Expected: "already open" message, no second window.
   2. Second Windows account (fast user switching): sign in as another Windows user, start ParvNegar
      on the same installation. Expected: a Persian message (folder in use, or folder not accessible
      for that account because of the protected ACL); it exits and nothing is opened.
   3. Win+L while signed in to ParvNegar, then unlock Windows. Expected: ParvNegar shows its lock screen.
   4. Sleep (Start > Power > Sleep), then wake. Expected: ParvNegar is locked.
   5. Switch user (Start > account > Switch user), come back. Expected: ParvNegar is locked.
   6. Sign out of Windows with ParvNegar open, sign in again, start ParvNegar. Expected: normal start
      (no "in use" message: the old process ended and released the folder).
   7. Leave ParvNegar signed in and untouched for 16 minutes. Expected: locked.
   8. End ParvNegar with Task Manager (End task) while signed in, start it again. Expected: normal start.
   9. Unauthorized Windows account: an administrator runs
        powershell -ExecutionPolicy Bypass -File Repair-DataFolderAcl.ps1 -CreateGroup -AddMember "PC\TestUserA"
      (from tools\admin, elevated, on the test PC only, with invented test accounts). Then sign in to
      Windows as a test account that is NOT in "ParvNegar Users" and start ParvNegar.
      Expected: "data folder not available" message; it exits; nothing is opened or changed.
  10. Authorized second account: add a second invented test account with -AddMember, sign in to Windows
      as that account while the first account still has ParvNegar open (fast user switching).
      Expected: "folder in use" message. Close ParvNegar in the first account; the second account
      can now start ParvNegar and sees the ParvNegar sign-in screen (ParvNegar sign-in is still required).
  11. Repair while running: with ParvNegar open, run Repair-DataFolderAcl.ps1.
      Expected: "ParvNegar is running ... Close ParvNegar" and exit code 4; no ACL change.
  Use only invented Windows test accounts created for this check; remove them afterwards.
  These are the real operating-system events; the automated tests only simulate them.
