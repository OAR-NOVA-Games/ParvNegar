# ADR-P2-06: Pending recovery key and installation-wide data-root guard

- **Status:** Accepted by engineering (Phase 2 review follow-up, 2026-11-29). Owner review pending.
- **Supersedes:** the rotation order in RECOVERY-POLICY §3.5/§5 (Phase 2) and the mutex-based single instance in SESSION-SECURITY §6 (Phase 2).

## Context

1. In Phase 2, `RotateRecoveryKeyCore` committed the new recovery envelope **before** the new key had been shown. It then deleted the old envelope at once. Two crash windows followed:
   - a crash between that commit and the moment the new code reached the screen left the installation with **no usable recovery key**;
   - the same crash right after setup left an active key that nobody had seen.
2. Single-instance protection was a named mutex, `Global\…`, with a fall-back to `Local\…`. A `Local\` mutex is per Windows session. Two Windows sessions (fast user switching, Remote Desktop) could therefore open the same installation at once.

## Decision

1. **Pending / confirmed recovery key.**
   - A new recovery key is written as a *pending* envelope. The database does not reference it.
   - Its code is shown once. The session keeps only the envelope id, the revision and the last group of the code.
   - The database switches to the new envelope in **one transaction**, and only when the owner re-types that last group.
   - The previous envelope is deleted afterwards.
   - **Recovery:**
     - the transaction that makes the new password authoritative also sets `recovery_confirmed = 0`;
     - the used key stays valid until a new key is confirmed;
     - any owner sign-in while `recovery_confirmed = 0` is restricted to the recovery-key workflow.
   - **Setup:** the first key is active but unconfirmed (`recovery_confirmed = 0`), with the same rule.
   - The UI no longer supplies the expected value for confirmation; the session does.
2. **Exclusive data-root guard.**
   - `SessionManager` opens `<root>\parvnegar.lock` with `FileShare.None` before it reads or writes anything else.
   - It holds the handle for its whole lifetime.
   - The kernel enforces the share mode across all processes, accounts and sessions.
   - The OS releases the handle when the process ends, so an abandoned guard needs no clean-up.
   - Reparse-point roots are refused.
   - There is no weaker fallback: failure means fail closed, with a Persian message.
   - The mutex stays only as a fast, advisory "already open" message within one session. Its `Local\` fallback was removed.
3. **Deterministic fault points** (`FaultPoints`, internal, `[ThreadStatic]`, null in product builds):
   - placed at every step boundary of setup, envelope replacement, device re-binding, recovery and recovery-key confirmation;
   - a test-only child process (`tests/ParvNegar.FaultHost`) kills itself at a chosen point.

## Consequences

- **Format:** no schema or file-format change. `recovery_confirmed` keeps its type. Its meaning is now "the active recovery key is confirmed and unused". Old installations with `recovery_confirmed = 1` behave as before (STORAGE-CONTRACT-CHANGES §5).
- **Key exposure:** a recovery key that was used remains valid for a short, owner-controlled interval, until the next confirmation. This is the price of never having zero valid keys.
- **Shown but never confirmed:** a code that was shown but never confirmed is not valid. The UI says so: «تا وقتی این کلید را تأیید نکنید، کلید بازیابی قبلی معتبر می‌ماند.»
- **File lock:** the lock file is visible in the data root. It is empty and contains no data.
- **Not covered:** none of this protects against a malicious **full-disk rollback**, meaning an administrator who restores an older copy of the whole data folder. That restores older but internally consistent state. Crash-safety means only that every interrupted operation leaves a state with a documented, safe path forward.
