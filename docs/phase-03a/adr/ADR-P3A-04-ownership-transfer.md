# ADR-P3A-04: Ownership transfer as a rotation

- **Status:** Accepted, 2026-12-04 (D-3A-06, D-3A-07).
- **Decision:**
  - A transfer uses the rotation coordinator and commit protocol with `kind = transfer`.
  - The recipient (an existing active delegate who proves the current password, or a new account) sets a password and confirms a fresh recovery key, which wraps a fresh LMK.
  - The outgoing Owner is disabled with no envelope, and other delegates are re-enrolled. Exactly one Owner before and after.
  - `SetRole` never creates an Owner.
- **Consequences:**
  - No publisher involvement.
  - The outgoing Owner's password and recovery key stop working at the commit.
  - Earlier copies of data or keys are unaffected (stated in the UI).
