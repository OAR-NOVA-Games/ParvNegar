# Platform matrix (Phase 3A)

Unchanged targets (`docs/phase-02/PLATFORM-MATRIX.md`): Windows 7 SP1 and 8.1 Update (Legacy), Windows 10 1607+ (per the runtime matrix), Windows 11 (Modern and Legacy).

| Evidence | Status |
|---|---|
| Windows 11 x64 (development machine): all four combinations, process architecture asserted | **PASS on Windows 11 only**, source `3cc4783` (BUILD-EVIDENCE §2, TEST-EVIDENCE §3) |
| `MoveFileExW` with `WRITE_THROUGH` on net48 and net10 | PASS on Windows 11 only |
| Windows 7 SP1, 8.1, 10 runtime | **NOT RUN** |
| A genuine 32-bit Windows | **NOT RUN** (WOW64 on Windows 11 does not qualify it) |
| 2 GB / dual-core PC | **NOT RUN**; PERFORMANCE-REPORT measures this machine only |
| Physical power loss (VM hard reset during a rotation) | **NOT RUN**; release gate |
| Real Windows lock, suspend and user switch during a rotation | **NOT RUN** on real OS events; the lock and commit ordering is tested deterministically in process |
| Physical DPI, screen reader, multiple Windows accounts | **NOT RUN** |

No new native dependency: kernel32 `MoveFileExW` only, which is present on every target.
