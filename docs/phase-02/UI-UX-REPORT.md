# Phase 2 — UI/UX report

## 1. Screens delivered (Persian, RTL)

| Screen | View | Gate |
|---|---|---|
| Splash (2 s, OAR NOVA mark) | `SplashWindow` | — |
| Home (school logo, exact title, Start/About/Exit) | `MainWindow` | None (no data) |
| License status, activation request, license import | `LicenseView` | — |
| Provisioning import | `ProvisioningView` | Valid license |
| First-run owner setup (bootstrap code and new password) | `SetupView` | License + verified provisioning |
| Recovery key display and confirmation, new key | `RecoveryKeyView` | Session |
| Login / session lock (with reason) | `LoginView` | License + installation |
| Mandatory and voluntary password change | `ChangePasswordView`, `SecurityView` | Session |
| Owner recovery (same device / re-binding) | `RecoveryView` | License |
| Workspace navigation, account name and role, lock, logout | `WorkspaceView`, `DashboardView` | Session |
| Account management, delegate creation, permission assignment, disable/enable/delete, temporary password | `AccountsView` | Owner |
| Security: password, recovery-key rotation, audit log with integrity status | `SecurityView` | Session; audit and rotation for the owner |
| Settings: theme | `SettingsView` | Session |
| License info (inside the workspace) | `LicenseView` | Session |
| About (product, publisher mark, distribution, school, offline note, font licence) | `AboutWindow` | — |
| Invalid installation | `InvalidInstallationView` | — |

Technical exceptions are never shown. Every result maps to a Persian message in `ViewModels/Strings.cs`.

## 2. Terminology (consistent)

| Persian | Meaning |
|---|---|
| مجوز | License |
| فایل درخواست فعال‌سازی | Activation request |
| فایل راه‌اندازی | Provisioning file |
| کد یک‌بارمصرف | Bootstrap code |
| مالک | Owner |
| مدیر واگذارشده | Delegated administrator |
| دسترسی | Permission |
| کلید بازیابی | Recovery key |
| نشست قفل شد | Session locked |
| رمز عبور موقت | Temporary password |
| رویدادهای امنیتی | Security events |

## 3. Screenshots (`screenshots/`)

- **Content:** 40 PNGs, 20 states × Light and Dark, with synthetic data.
- **Source:** Modern x64 at 125% DPI on 1920×1080, window 1100×760 DIP. Captured from the real window by `tools/Run-UiSmoke.ps1`. Legacy x86 produced the same 40-screen set (not committed, to keep the repository small).
- **Naming:** `NN-<state>-<light|dark>.png`.

| # | State |
|---|---|
| 01 | Home |
| 02 | License required |
| 03 | License valid |
| 04 | Provisioning |
| 05 | Setup |
| 06 | Setup with a rejected common password (error message) |
| 07 | Recovery key shown once |
| 08 | Wrong confirmation (error) |
| 09 | Workspace |
| 10 | Accounts with a new delegate and permissions |
| 11 | Security and audit |
| 12 | Settings (theme) |
| 13 | License info |
| 14 | About window |
| 15 | Lock after inactivity (reason banner) |
| 16 | Failed login (generic error) |
| 17 | Delegate forced password change |
| 18 | Delegate workspace (no Accounts entry) |
| 19 | After logout |
| 20 | Owner recovery |

**Synthetic recovery keys (review follow-up, 2026-11-29):** in the committed screenshots 07 and 08, the code comes from a disposable synthetic installation. That installation was created inside the capture's temporary folder and deleted after the capture, so the code cannot open anything. From now on, `SmokeFlow` replaces the code on screen with a labelled non-functional sample, `SYNTHETIC SAMPLE - NOT A KEY` / `XXXXX-…`, before capture. The real confirmation flow underneath is unchanged. Regenerating 07/08 needs `tools/Run-UiSmoke.ps1`; see PHASE-02-REVIEW-FOLLOWUP §12.

## 4. Themes

- **Coverage:** Light and Dark cover every delivered screen and state: normal, disabled, focus and hover buttons; text and password boxes; error, success and warning banners; check boxes and radio buttons; lists; dialogs; logos.
- **Switching:** at runtime without a restart, on both editions. Verified by the UI flow, which switches theme for every capture on Modern and Legacy.
- **Dark title bar:** on Windows 10 1809+ and 11 only.
- **Logos:**
  - school logo: LightSurface variant on Light, DarkSurface variant on Dark;
  - publisher mark: white, always on navy (footer, About, splash);
  - product header: horizontal logo on Light; on Dark, the app icon and the name as text, because the brand kit has no dark product logo (O-DARKLOGO). No asset was recolored.
- **Contrast (measured 2026-11-29, WCAG 2.x relative luminance, computed from the theme tokens):**

| Pair | Light | Dark | Requirement |
|---|---|---|---|
| Primary text on background / surface | 14.60 / 15.70 | 16.10 / 13.99 | 4.5 |
| Secondary text on surface / background | 7.53 / 7.00 | 8.45 / 9.73 | 4.5 |
| Disabled text on surface | 3.78 | 4.92 | exempt (inactive control) |
| Primary button text, normal / hover | 15.70 / 11.87 | 8.70 / 10.54 | 4.5 |
| Error / success / warning banner text | 6.58 / 5.90 / 6.59 | 7.76 / 8.70 / 8.75 | 4.5 |
| Recovery-code text on code surface | 14.23 | 15.49 | 4.5 |
| Focus ring on surface / background | 5.02 / 4.67 | 9.87 / 11.37 | 3.0 (non-text) |
| Input border on input background | **2.95, fixed to 3.24** (`#8C97A8` → `#8490A1`) | 4.13 | 3.0 (non-text) |

  The card border (1.5–1.7) is decorative. Cards are also separated by a background difference, and inputs have their own border.

## 5. Accessibility, resolution and DPI

- **Layout:** the 12-profile DIP matrix passes for the shell. Page cards use a max width with stretching and scroll vertically. The workspace navigation and the account cards wrap.
- **Keyboard:**
  - every page focuses its first input on load;
  - the primary action is the default (Enter);
  - Escape returns home before a session exists, and never leaves a signed-in workspace;
  - the focus ring uses the theme focus colour on buttons and inputs.
  - Not tested: a full manual keyboard-only walkthrough of the new pages.
- **Screen readers:** `AutomationProperties.Name` and `AutomationId` are set on inputs, buttons, messages and logos. NOT tested with Narrator or NVDA.
- **Known UX items:**
  - The recovery-key text box is selectable, and the user is warned not to use the clipboard.
  - Password fields cannot show the password, a deliberate choice; this may be reconsidered for long phrases.
- **Review follow-up changes (2026-11-29):**
  - the recovery key is shown in lines of four whole groups, so a line break never splits a group (it used to wrap mid-group);
  - a new note tells the owner that the previous key stays valid until the new one is confirmed;
  - the light-theme input border was raised to 3.24:1;
  - three new fail-closed start-up messages, in Persian, for a data folder that is in use, unavailable, not secure, or a link.
- **Review follow-up findings left open (no change, recorded for Phase 3 UX):**
  - a password visibility toggle for long passphrases;
  - account management shows delegates as cards without grouping by status;
  - permission names are grouped by module only in the order of the list;
  - the error banner is not announced as a live region (needs a Narrator/NVDA test).
- **LTR islands (verified in XAML):** recovery codes, bootstrap codes, usernames, license id and customer reference, and audit outcomes use `FlowDirection=LeftToRight` inside the RTL layout.
- **Title bar:** the standard Windows title bar is used everywhere; the dark title bar applies only on Windows 10 1809+.
- **DIP simulation:** the 12-profile matrix is a layout simulation. It is not a real display-scaling qualification, which remains part of the compatibility kit on real monitors.
  - Users who type passwords on different Persian/Arabic keyboard layouts must type the same characters (PASSWORD-POLICY §2).
