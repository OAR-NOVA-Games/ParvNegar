# Phase 3B plan (proposal; needs owner approval)

The scope is unchanged from `docs/phase-02/PHASE-03-PLAN.md` §3: school, academic year, classroom and student management, with synthetic fixtures only.

## Entry gates

1. ~~Phase 3A merged after owner review (PR #4).~~ **Met 2026-12-10:** merge commit `502586b` (PHASE-03A-REPORT §11).
2. Owner decisions O-07 and O-08 (required student fields, target-group options, values of «اولویت ایثارگری», subjects per grade, enforcement of the national-ID check digit, year closure, copy and purge rules). ~~**Open.**~~ **Met 2026-12-10:** O-07, O-08 and O-02 / EDU-03 approved by the Phase 3B implementation prompt (`docs/phase-03b/DECISION-REGISTER.md`).
3. A separate owner-approved Phase 3B implementation prompt.
4. The open release gates stay open; real student data stays prohibited until they pass:
   - Windows 7, 8.1 and 10 runtime evidence;
   - a genuine x86 OS;
   - power-loss qualification of the rotation (VM hard reset, directory-rename durability);
   - real OS lock and suspend events during a rotation;
   - the 2 GB / dual-core measurement;
   - physical DPI, a screen reader and several real Windows accounts;
   - long data paths (the first Legacy x86 UI smoke failed on a long synthetic path).

## Carried forward from Phase 3A

- Business tables are written only through `Run` in `SessionMode.Normal`; restricted states block them already.
- Every new table is covered by `DatabaseDigest` (rotation verification) automatically. Large BLOB tables need a streaming review.
- Phase 5: attachments get a rewrap step between P3 and P4, and a compromise-response mode with fresh DEKs.
- Phase 6:
  - generation-aware restore of layout v2;
  - warnings for historical generations;
  - license reconciliation on restore;
  - rotation offered after a restore;
  - the full backup UI.
