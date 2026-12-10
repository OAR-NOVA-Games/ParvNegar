# ADR-P3A-03: Durable license revision floor and restricted repair

- **Status:** Accepted, 2026-12-04 (D-3A-05, with corrections).
- **Decision:**
  - The encrypted database holds `license_max_revision`, the SHA-256 of the canonical signed payload, and a floor state (established or unknown).
  - Updates are compare-and-set.
  - Same revision with a different payload means conflict and restricted repair.
  - Migration never pairs a revision with another revision's hash; an anchor-only floor leaves the identity unknown, so repair is required.
  - Imports into an initialized installation are staged in `license.pnlic.pending` and promoted only after the database accepts them.
  - A narrow sign-in exception lets an authenticated Owner reach `LicenseRepairRequired` when a pending candidate verifies for this hardware.
- **Consequences:**
  - A lost anchor no longer lowers the floor.
  - A floor lost before migration cannot be reconstructed.
  - A full-folder rollback is not detected.
