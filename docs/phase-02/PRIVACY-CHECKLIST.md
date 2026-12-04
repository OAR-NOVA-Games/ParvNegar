# Phase 2 — Privacy checklist

| # | Item | Status |
|---|---|---|
| 1 | No real student records, photos, national IDs, contacts, source archives or school database copies in Git, CI, screenshots, fixtures or reports | Met. Hygiene gate passes. All fixtures are synthetic; national-ID-like numbers are blocked by the gate |
| 2 | No credentials, private keys or recovery material in Git | Met. Isolation gate checks key-like files and private key blocks. The development key is only in ignored `.local/`; test keys are ephemeral |
| 3 | No compiled credentials in the product | Met after fix: smoke passwords are random per run (TEST-EVIDENCE §5 #8) |
| 4 | Activation requests and licenses contain no school data, secrets or raw hardware IDs | Met (tested) |
| 5 | Audit and journal contain no passwords, keys, codes, raw hardware IDs or student data | Met (tested) |
| 6 | Screenshots are synthetic: "owner.synthetic", "deputy.one", "معاون آموزشی (نمونه)", synthetic license `ui-smoke-synthetic` | Met. The recovery-key and license-ID values shown belong to a throw-away synthetic installation |
| 7 | Screen captures cannot record other applications | Met. Capture is refused unless a 9×9 grid inside the window belongs to ParvNegar and the window is fully on its monitor; 2-px edge inset |
| 8 | Approved school and publisher logos only | Met. Owner originals, SHA-256 verified against the supplied zip, not recolored |
| 9 | The original source archive was not opened, modified or quoted in Phase 2 | Met |
| 10 | User settings store only the theme and an optional username | Met |
| 11 | Data folder protected from other standard users | Met: protected ACL for new folders; existing folders validated and narrowed (follow-up); local group "ParvNegar Users" with Modify approved 2026-11-30 (O-ACL). Real multi-account run: NOT RUN (manual kit checks 9–11) |
| 12 | Repository visibility | **Public** (owner decision 2026-11-27). Everything committed must be fit for public view; the gates enforce no secrets and no data. The owner may make it private at any time |
| 13 | Pre-push history scan | Hygiene and isolation gates run on the working tree. Key-like files and private key blocks are searched over the tracked tree with `git grep`; history was scanned in Phase 1. Phase 2 commits passed the gates before each commit |

## Phase 2 closure review (2026-11-30)

| # | Item | Status |
|---|---|---|
| 14 | Newly changed files reviewed before publication | Done by reading the full diff: code, tests (synthetic fixtures; synthetic SIDs; invented usernames such as `deputy.one`, `legacy.owner`), docs, the blocklist (generic patterns, public product, publisher and school names already approved under N-01, common given names and cities; no personal data of a real person) |
| 15 | Screenshots 07/08 committed in Phase 2 | They show a recovery key and license id of a **disposable synthetic installation** that was deleted after the run. The key opens nothing that exists. Documented as such. **Regenerated on 2026-11-30** with `Run-UiSmoke.ps1`: 07/08 now show `SYNTHETIC SAMPLE - NOT A KEY` (checked visually); every screenshot comes from a synthetic root deleted after the run. The older images remain in Git history and are documented here |
| 16 | History scan | `git log --all` pathname and content scan for key-like files, private key blocks, `.pnsk`, `.local/`, archives, databases and backups (2026-11-29, repeated 2026-11-30 on the new diff). **A history scan does not prove the absence of every possible sensitive value**; it only finds what its patterns describe |
| 17 | Repository visibility | Unchanged (public, G-VIS). No visibility change, history rewrite or force-push was made |
| 18 | Actual customer license records, production keys | None exist; none in Git |
