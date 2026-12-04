# Authorization matrix

Source: `Application/Security/Infrastructure.cs` (`Permissions`) and `SessionManager.Demand`. Identifiers are stored in the database and **must never be renamed**.

## 1. Roles

- **Owner:** the primary school administrator. Has every grantable permission and every owner-only operation.
  - **Exactly one active Owner** per initialized installation (owner decision O-MULTIOWNER, 2026-11-30).
  - A role change never creates an Owner: `SetRole(…, Owner)` on a delegate, and re-enabling a disabled Owner record while an Owner is active, are refused with `OwnershipTransferRequiredException` (tested).
  - The last active Owner cannot be disabled, deleted or demoted (`LastOwnerException`, tested).
  - Ownership moves only through the dedicated transfer operation (RECOVERY-POLICY §7). It is deferred behind gate G-OWNER-TRANSFER, so no Owner can be added in Phase 2.
  - ~~A second Owner created by the old unrestricted promotion (development databases only) keeps working…~~ **Superseded 2026-12-01:** an initialized installation whose database has **zero or several active Owners** is inconsistent. Sign-in (every account) and owner recovery fail closed with `OwnerInvariantViolation` and a privacy-minimized audit event. No Owner is chosen, demoted, disabled or deleted automatically, and no privilege is granted (tested). Wrong credentials still return the ordinary failure. Development databases with two Owners are recreated (synthetic data only). Controlled repair belongs to the ownership-transfer workflow (G-OWNER-TRANSFER), not to this closure.
- **Delegated administrator:** created by an owner. Any number may exist. **All permissions are denied by default** (tested for every permission). Must change the temporary password before any protected access (tested).

## 2. Grantable permissions (delegates: only when granted)

| ID | Persian label | Module (phase) |
|---|---|---|
| `student.view` | مشاهده پرونده دانش‌آموزان | Students (3) |
| `student.create` | ثبت دانش‌آموز جدید | Students (3) |
| `student.edit` | ویرایش اطلاعات دانش‌آموز | Students (3) |
| `student.delete_restore` | حذف و بازگردانی دانش‌آموز | Students (3) |
| `record.educational` | مدیریت سوابق آموزشی | Records (4) |
| `record.pastoral` | مدیریت سوابق پرورشی | Records (4) |
| `document.manage` | مدیریت مدارک | Documents (5) |
| `print` | چاپ | Reports (6) |
| `export.pdf` | خروجی PDF | Reports (6) |
| `year.promote` | انتقال به سال تحصیلی بعد | Years (3) |
| `year.manage` | مدیریت سال تحصیلی | Years (3) |

**Reserved (identifiers fixed now; not grantable until the module exists):** `report.view`, `assessment.manage`, `data.import`, `attendance.manage`.

**Not grantable any more:** `backup.create` moved to the owner-only list (§3). A full portable backup carries every record, whatever a delegate may view. Permission-scoped exports for delegates will be designed separately and will get their own identifier. The permission screen lists only grantable permissions, so it no longer offers backup.

## 3. Owner-only operations (never grantable)

| ID | Operation | Phase 2 service |
|---|---|---|
| `owner.accounts` | Create, list, disable, enable, delete accounts; change role | `CreateDelegate`, `ListAccounts`, `SetAccountStatus`, `SetRole` |
| `owner.permissions` | Assign permissions | `SetPermissions` |
| `owner.password_reset` | Reset a **delegate's** password to a temporary one | `ResetDelegatePassword` (an owner's password is reset only through recovery) |
| `owner.recovery` | Recovery-key rotation | `RotateRecoveryKey` |
| `backup.create` | **Full-dataset portable backup creation** (identifier kept from the grantable list; owner decision O-BACKUP-PERM, 2026-11-30) | Phase 6. A legacy grant row for a delegate is ignored by `Demand` (tested) |
| `owner.backup_restore` | Backup restore and recovery from a backup | Phase 6 |
| `owner.license` | License management | License import is also allowed before login (activation) |
| `owner.school_identity` | School identity configuration | Phase 3 |
| `owner.audit` | Read and verify the audit log | `ReadAudit`, `VerifyAudit` |

## 4. Enforcement

- **In the services, not only in the UI.** Every protected call goes through `SessionManager.Run(token, permission, work)` or an explicit `Demand`. It re-reads the account from the database **inside the transaction**: status, role, envelope and permissions. Hidden or disabled UI controls are convenience only. Direct service calls are tested for every owner-only operation and every grantable permission.
- **Escalation is refused:**
  - a delegate cannot grant permissions, change its own role, reset the owner's password, rotate the recovery key, read the audit log or create accounts;
  - an owner cannot grant owner-only or reserved identifiers, including `backup.create` (tested);
  - no call creates a second active Owner (tested).
- **Live changes:**
  - a removed permission is refused on the very next call;
  - an account disabled or reset while signed in ends its session at the next protected call (`SessionExpiredException`), and the UI shows the lock screen (tested).
- **Session invalidation:** lock, logout and account changes increment the session generation. Old tokens and queued operations fail, and a transaction whose session was locked mid-way does not commit (tested).
- **Cryptographic note:** every signed-in account can technically reach the installation LMK. Deleting an account's envelope does not revoke key material or data that the account extracted earlier. Real revocation of a hostile former insider needs LMK rotation (THREAT-MODEL T-07).
