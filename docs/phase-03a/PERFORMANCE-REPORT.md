# Phase 3A performance report

- **Command:** `powershell -NoProfile -File tools/Run-Performance.ps1` (`RotationPerformanceTests`, synthetic rows of about 2 KB).
- **Date:** 2026-12-04.
- **Source identity:** measured on the commits before `35a211e`. The later changes (`87a47d8`: an error branch in recovery; `90b56f1`: a comment that replaced an empty method; `3cc4783`: the UI smoke) do not touch the measured rotation, sign-in or recovery paths, so the measurements were not repeated.
- **Machine:** the development workstation, Windows 11 x64. **This does not qualify the 2 GB / dual-core target.**
- **Production Argon2id profile** (64 MiB, t = 3) for envelopes, re-authentication, sign-in and recovery.
- **Times:** milliseconds from the start of `BeginRotation`.

## Modern (net10.0-windows, x64)

| Database (data + WAL bytes) | Copy → rekey starts | Rekey → verify starts | Verify → envelopes start | Envelopes → key shown | Prepare total | Commit (P5–P8) | Retire | Sign-in | Recovery | Temporary storage at S2 (bytes) |
|---|---|---|---|---|---|---|---|---|---|---|
| 1 MB (1,243,432) | 69 | 113 | 91 | 654 | 927 | 176 | 4 | 371 | 409 | 1,173,564 |
| 50 MB (96,095,864) | 427 | 764 | 637 | 617 | 2,445 | 138 | 28 | 358 | 381 | 10,392,300 |
| 500 MB (586,273,080) | 19,598 | 21,154 | 8,707 | 593 | 50,052 | 135 | 74 | 368 | 381 | 477,794,348 |

Peak working set of the test process: 228–231 MB. This is per process and includes xUnit and test-host overhead; it is not the application's private bytes.

## Legacy (net48, x86)

| Database | Copy → rekey starts | Rekey → verify starts | Verify → envelopes start | Envelopes → key shown | Prepare total | Commit | Retire | Sign-in | Recovery | Temporary storage |
|---|---|---|---|---|---|---|---|---|---|---|
| 1 MB (1,239,312) | 117 | 270 | 138 | 1,849 | 2,374 | 194 | 5 | 909 | 954 | 1,169,492 |
| 50 MB (96,042,568) | 671 | 6,009 | 1,115 | 1,778 | 9,573 | 246 | 26 | 902 | 981 | 10,355,484 |
| 500 MB (586,334,544) | 6,308 | 8,658 | 12,950 | 1,775 | 29,691 | 150 | 74 | 886 | 944 | 477,847,572 |

Peak working set 180 MB; peak page-file use 148 MB (32-bit process).

## Reading the numbers

- **Columns:**
  - "Copy → rekey starts" covers the checkpoint and the copy.
  - "Rekey → verify starts" is the native `hexrekey`.
  - "Verify → envelopes start" covers the integrity check, the foreign-key check, the migration checksums and the full logical digest.
  - "Envelopes → key shown" is dominated by the Argon2id wrap and the unwrap verification of the Owner envelope.
- **Temporary storage** is the growth of the installation folder at S2. The source WAL is checkpointed into the main file at P2, so for databases with a large uncommitted WAL the growth is smaller than the database. The worst case is one full copy of the checkpointed database plus its rollback journal during the rekey. The pre-check requires 2 × (db + WAL) + 64 MiB free.
- **Memory:** managed memory stays bounded. Digests stream row by row, and the rekey and copy run in native or stream code. The peak is the same process-wide value for all three sizes, because the three cases ran in one test process. A peak of 180 MB at 500 MB data on the 32-bit build shows that no database is loaded into managed memory.
- **Audit verification** at 50,000 retained events across two generations: 213 ms (net10 x64, AUDIT-GENERATIONS). Inside the rotations above the audit holds a few dozen events (below 1 ms).
- **Variance:** the x64 and x86 rekey times differ in both directions between runs. Disk cache state dominates, so the numbers are single-run measurements, not benchmarks.

**Not measured:** a 2 GB / dual-core PC, HDD storage, antivirus scanning, Windows 7, 8.1 and 10.
