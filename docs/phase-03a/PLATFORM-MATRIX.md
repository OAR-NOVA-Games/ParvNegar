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
| Long data paths | **NOT RUN** as a platform check. The first Legacy x86 UI smoke failed with a long synthetic output path and passed with a shorter one (UI-UX-REPORT §8) |
| Final merged source `f35d7d7` (merge `502586b`) | Hosted run 48538275298: locked build and 1,778 unfiltered tests on the four targets on a hosted Windows Server 2025 (10.0.26100) runner (BUILD-EVIDENCE §5). Not evidence for Windows 7, 8.1 or 10. Local runtime evidence remains Windows 11 only |

No new native dependency: kernel32 `MoveFileExW` only, which is present on every target.
