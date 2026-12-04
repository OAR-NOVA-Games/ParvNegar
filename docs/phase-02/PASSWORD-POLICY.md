# Password policy

Owner-approved. Source: `Security/PasswordPolicy.cs`; tested in `PasswordPolicyTests` and the application flows.

## 1. Rules

| Rule | Value |
|---|---|
| Minimum length | 15 characters |
| Maximum length | 128 characters. Longer input is **rejected, never truncated** |
| Characters | Any Unicode: Persian, English, digits in any script, spaces, symbols, emoji |
| Rejected characters | Control characters (Unicode category Cc, including Tab and newline) and unpaired surrogates |
| Composition rules | None (no forced upper/lower/digit/symbol) |
| Paste | Allowed (standard WPF PasswordBox) |
| Common passwords | Offline blocklist plus rules (§4) |
| Initial password | Must be changed: the bootstrap code at setup; the temporary password of a delegate at first sign-in |
| Periodic change | Not forced |
| Storage | Never stored. Only the Argon2id-derived KEK protects the envelope; nothing is remembered |

## 2. Unicode handling

- **Normalization:** **NFC only**, so composed and decomposed forms of the same text are equal (tested).
- **No other transformation:** no case folding, no trimming, and **no Persian/Arabic letter unification**. «ک» U+06A9 and «ك» U+0643 are different characters in a password (tested). The student-name search normalization (`PersianText.SearchKey`) is never applied to passwords.
- **Counting:** length is counted in Unicode scalar values (code points) after NFC. An emoji counts as 1 character, not 2 UTF-16 units (tested).
- **KDF input:** the UTF-8 bytes of the NFC string.
- **Keyboard layouts:** users typing on different layouts must type the same characters. The setup and password-change screens say this indirectly by allowing a phrase; the UI-UX report records it as a user-education item.

## 3. KDF and memory

- **Argon2id parameters:** unchanged from Phase 1: default m = 64 MiB, t = 3, p = 1; bounds 19–64 MiB, t 2–10, p 1–4.
- **Measured on the Windows 11 host** (i7-12700H), through the compatibility kit:
  - Modern x64: 630 ms;
  - Modern x86: 950 ms;
  - Legacy x64: 334 ms;
  - Legacy x86: 838 ms.
- **Peak private bytes during the check:** 80–95 MB.
- **Low-resource PCs:** at most one Argon2id runs at a time per process, so a 32-bit process on a 2 GB PC never needs more than one 64 MiB block for password hashing. **Not measured** on a 2 GB machine (PLATFORM-MATRIX).

## 4. Common-password protection

Owner decision O-PWLIST (2026-11-30): a **versioned, internally maintained** offline blocklist.

- **Blocklist file:** `Security/common-passwords.txt`, embedded in the assembly, header `# version: 2` (checked against `PasswordPolicy.BlocklistVersion` at load; tested). Provenance: written by the engineering team from widely known patterns; **no third-party dataset is copied**.
  - **Exact entries** (164 lines): generic long English passwords and phrases, Persian phrases in Persian script, Finglish phrases, product, publisher and school words, keyboard walks. Compared case-insensitively after NFC, with and without spaces, `- _ .` and ZWNJ (Persian half-space).
  - **Stems** (`~word`, 133): predictable words in English, Finglish and Persian script (password words, admin words, school and education words, product and publisher names, greetings and religious phrases, cities, common given names). A password is refused when, after removing digits in any script and symbols, it is only the stem or the stem repeated: `Parvnegar1403!`, `password password 2026`, «مدرسه۱۴۰۳مدرسه۱۴۰۳», «رمز عبور ۱۴۰۳…». Also after `@ $ 0 1 3` substitutions (`P@ssw0rd2026…`).
  - **Wrong keyboard layout:** the text is also checked as if Persian letters had been typed on Latin keys (ISIRI 9147 layout, «حشسسصخقی» = `password`) and as if Latin keys had been pressed while Persian was meant (`lnvsi` = «مدرسه»).
  - A passphrase that only *contains* a listed word is accepted («کتابخانه مدرسه ما همیشه شلوغ است», tested).
- **Rule checks:**
  - at most 3 distinct characters;
  - a short unit repeated (`abcabcabc…`);
  - a run of consecutive characters (`123456789012345`, `abcdefghijklmno`), also in Persian and Arabic-Indic digits («۱۲۳۴۵۶۷۸۹۰…», tested);
  - a walk along a Latin or Persian keyboard row («ضصثقفغعهخحجچشسیبل», tested);
  - passwords built from the username (fewer than 8 characters left after removing it).
- **Lookup and memory:** two hash sets built once, lazily, from the embedded file (a few hundred strings, well under 100 KB of managed memory on Legacy x86); each check is a handful of O(1) lookups plus transliterations of at most 128 characters. No network access, ever. Passwords and rejected values are never logged or written anywhere.
- **Honest limits:**
  - This is a **curated list, not a breached-password corpus**. It does not claim comprehensive coverage of leaked passwords; a long password that appears in a breach but follows no listed pattern is accepted.
  - The stem rule only catches a stem with digits and symbols added. A stem combined with another common word («password school 2026») is not caught unless listed.
  - Persian-script variants with Arabic Kaf/Yeh are covered only through the layout mapping, not by letter unification (which the policy forbids for the password itself).
  - Updates arrive only with application updates: raise the version line and `BlocklistVersion` on every change.
- **Unchanged:** 15–128 code points, NFC only, paste allowed, no composition rules, Argon2id bounds, persistent progressive throttling.

### 4a. Larger blocklist: evaluation (review follow-up, 2026-11-29; no dataset added; superseded by the owner decision above)

| Candidate | Provenance | Redistribution licence | Fit for 15+ characters | Verdict |
|---|---|---|---|---|
| HIBP Pwned Passwords (SHA-1/NTLM hash ranges, about 1 billion entries) | Breach corpora, plus FBI/NCA feeds | **Unclear for the bulk download.** The public HIBP *API* moved to CC BY 4.0; the licence of the downloadable hash sets could not be confirmed from a primary source | Hashes only, so it cannot be filtered by length without cracking. Tens of GB | Not usable without a written licence check and heavy preprocessing |
| zxcvbn bundled frequency lists (about 30k passwords from Mark Burnett / Xato, Wiktionary word lists) | Leaked-password statistics; Wiktionary | zxcvbn **code** is MIT. The licence of the bundled **word lists** is not stated separately (Xato lists, Wiktionary CC BY-SA) | Very few entries reach 15 characters | Little value; licence ambiguity |
| SecLists / "10-million-password-list" and similar compilations | Breach dumps | Compilation under MIT, but derived from breached data | Small 15+ subset | Not recommended (provenance) |
| **In-house generated list (recommended)** | Generated by a deterministic, reviewable script in this repository | Our own work | Designed for 15+ | **Recommended** |

**Recommendation for owner approval (O-PWLIST):** build the larger list ourselves.
- **What it combines:**
  - the existing curated entries;
  - generated long patterns: repeated words, keyboard walks on the Latin **and Persian standard layouts**, digit and date runs in Latin, Persian and Arabic-Indic digits, "password" in several languages with year suffixes 1390–1420 and 2010–2040;
  - Finglish and Persian phrases common in school settings: school, student, class and grade words, the school, product and publisher names, Persian proverbs and greetings;
  - all transliterated variants: Persian script, Finglish, and Persian typed on an English keyboard ("wrong-layout" strings).
- **Inclusion rule:** 15–128 characters after NFC; at most 100,000 entries.
- **Storage:** a lowercase, separator-stripped SHA-256 truncated to 8 bytes, in a sorted array embedded as a resource. About 100k × 8 B = **800 KB** in the binary.
- **Lookup:** binary search, O(log n), roughly 17 comparisons. Below 1 ms on 32-bit .NET Framework. Loaded lazily once (≈ 0.8 MB managed memory).
- **Updates:** offline only, shipped with application updates. **No network check** of any kind. Rejected passwords are never logged (unchanged).
- **Unchanged:** length 15–128, NFC, Argon2id parameters.

If the owner prefers an external dataset, its licence must be confirmed in writing first, and the provenance must be recorded here.

## 5. Throttling

Failed sign-ins are slowed progressively and persistently. There is never a permanent lockout: SESSION-SECURITY §4.
