# CI strategy: local-first, selective, merge-gated

Owner-approved on 2026-12-01 (decision **CI-2**; supersedes CI-1's "classified PR runs" and CI-DRAFT). Goal: spend hosted runner time only where it buys qualification, without reducing coverage. ParvNegar will become private, and the organization shares one limited Actions allowance across repositories. Free public-runner usage today is **not** a reason for an expensive design.

Files:
- `.github/workflows/ci.yml`;
- `tools/ci/CiPolicy.ps1` (policy functions);
- `tools/ci/Select-CiJobs.ps1` (plan);
- `tools/ci/Write-QualificationEvidence.ps1`;
- `tools/ci/Test-CiMapping.ps1` (policy self-tests);
- `tools/ci/Test-HygieneGates.ps1` (gate self-tests);
- `tools/ci/Test-MergeReadiness.ps1` (owner merge check).

## 1. Principles

- **Local first.** Developers run `build.ps1`, `test.ps1`, `Run-CrossEdition.ps1` and the two gates before every commit (AGENTS.md). CI re-qualifies; it is not the first place a failure is found.
- **Coverage unchanged.** Every full qualification builds and tests all four combinations: Modern x64, Modern x86, Legacy x64 and Legacy x86. The real process architecture is asserted, and x86 is never qualified only locally. Security tests are not reduced.
- **Selective.** Draft work gets the cheap Linux check. Full qualification runs when a PR is ready, when it is ready and changes build-affecting content, on a manual request, and after merge only if the merged content cannot be tied to verified evidence.
- **Merge-gated.** `ci-result` is the one aggregate check. It never signals "qualified" for content that was not fully qualified.
- No scheduled runs, no self-hosted or larger runners, no path filters (the required check always reports), no unbounded retries.

## 2. Events and jobs

| Event | `quick` (ubuntu-latest) | `full-gate` (windows-latest) | `ci-result` (ubuntu-latest) |
|---|---|---|---|
| PR opened, reopened or synchronized while **draft** | Yes | No | **Fails** when full qualification is required (`FULL_VALIDATION_REQUIRED_DEFERRED_WHILE_DRAFT`); passes for documentation-only PRs |
| PR **ready_for_review** | Yes | Yes, unless verified evidence covers the same content | Pass only if `full-gate` passed or the evidence is verified |
| Ready PR synchronized | Yes | Yes, unless verified evidence covers the same build-affecting content (a documentation-only follow-up) | Same |
| PR **converted_to_draft** | Yes | No (a running full gate is cancelled by concurrency) | Fails while qualification is required |
| Push to `main` | Yes | No, only if the push is the merge commit of a merged PR from this repository **and** that PR's verified evidence matches main's new tree; otherwise yes | Same rule |
| Manual "Run workflow" | Yes | **Always** | Pass only if `full-gate` passed |

- **`quick`:**
  - checks that the checked-out commit is the workflow commit (and, for a manual run, the optional `expected_sha`);
  - runs the CI policy self-tests and the hygiene/isolation gate self-tests;
  - runs repository hygiene and source-level issuer isolation;
  - plans the qualification.
- **`full-gate`:**
  - checks the commit;
  - sets up .NET;
  - verifies the x86 runtime (§5);
  - runs hygiene and isolation again under Windows PowerShell 5.1;
  - builds the four combinations (locked restore) and tests them;
  - builds the issuer and runs cross-edition;
  - runs isolation with build outputs, the dependency audit and native-import analysis;
  - writes the evidence record.
- **Concurrency:** `ci-<PR number or ref>`. Superseded PR runs are cancelled. Pushes to `main` are never cancelled.
- **Permissions:** `contents: read`, `actions: read` (run, job and artifact lookup for evidence), `pull-requests: read` (merge-commit association). No write permission and no secrets. Untrusted values (branch names, inputs) reach scripts only through environment variables.

## 3. Path classification (unchanged rules, fail closed)

- **Documentation only:** `docs/**`, root `*.md`, `assets/brand-kit/00-Readme/**`, `assets/publisher/README.md`, `LICENSE`.
- **Everything else needs full qualification before merge:** source, tests, build scripts, dependency and lock files, CI files, installer and kit files, security-sensitive configuration, **and any unknown path**.
- The PR-wide diff (`base...head`) is classified, so a documentation commit never hides earlier source changes.
- A classification failure, an empty change list or an unknown base means full qualification is required.

## 4. Required-check integrity

| State | ci-result |
|---|---|
| Quick validation failed, cancelled or missing | Fail |
| Full validation not required (documentation only) | Pass (`FULL_VALIDATION_NOT_REQUIRED`) |
| Full validation required, PR is draft | **Fail** (`…DEFERRED_WHILE_DRAFT`): never looks merge-ready |
| Full validation required and ran: success / failure / cancelled / skipped | Pass / Fail / Fail / Fail |
| Full validation required, verified evidence | Pass (`FULL_VALIDATION_SATISFIED_BY_EVIDENCE`) |
| Classification missing or inconsistent | Fail |

**Evidence** (`CiPolicy.ps1`):
- **Which runs count:** an earlier `pull_request` run of this workflow, in this repository and from this repository's branch, that completed with success and whose `full-gate` job concluded `success`. GitHub's API supplies the run, job, conclusion and head commit.
- **What the run tested:** the run's evidence record (artifact `qualification-evidence`, kept 30 days) gives only the parents of the test merge commit. The second parent must equal the API head commit. The tested tree is **recomputed** here with `git merge-tree` and must equal the recorded tree.
- **The comparison:** the fingerprint of every non-documentation path, mode and blob must equal the current tree's fingerprint.
- **Fail closed:** any failure (expired artifact, API error, a tree that cannot be reproduced, any build-affecting difference) means no evidence, so the full gate runs.
- **Not trusted:** commit messages, PR numbers, labels or user-supplied markers.

**What this prevents:**
- **A draft run accepted as qualification:** the draft fails `ci-result`.
- **Stale checks on a changed head:** checks are bound to the head SHA, and evidence needs equal content.
- **Cancelled, skipped or missing jobs** never pass.
- **Unknown paths** need full qualification.
- **Documentation hiding source:** the PR-wide diff and the fingerprint catch it.
- **A changed base branch:** GitHub does not re-run PR checks when `main` moves. The owner's merge check (§6) recomputes the merge with the **current** main tip and requires evidence for it. After a merge, the push run compares main's real tree and runs the full gate on any mismatch.

**Not prevented:** a pull request can change the workflow that judges it. This is acceptable for an owner-only repository. With outside contributors, required review would be needed (§6).

## 5. Resource measures

- **Linux for quick work.** The hygiene and isolation scripts were made portable and proven equivalent; Windows PowerShell 5.1 still runs them inside the full gate:
  - explicit case-insensitive extensions, hidden files included, literal paths, `Join-Path`;
  - `core.quotepath=off`, so non-ASCII names are checked;
  - a quote-free signing-key pattern. The old pattern never matched under Windows PowerShell 5.1, which strips embedded quotes from native arguments; that bug is fixed.
  - `Test-HygieneGates.ps1` runs 28 positive and negative cases on both platforms.
- **Draft runs** use two short Linux jobs and no Windows job.
- **One Windows job for full qualification.** The four combinations run sequentially in one job. Parallel jobs would not reduce billed minutes; they would add per-job setup.
- **x86 runtime:** the runner image already has the .NET 10 x86 runtimes (10.0.15 in the measured runs). The step verifies them and installs the x64-matching version only if missing. It checks that `dotnet.exe` is really 32-bit (PE machine 0x14C) and sets `DOTNET_ROOT_X86`. A runtime cache was evaluated and not adopted: there is nothing to download in the normal case.
- **NuGet:** `setup-dotnet` cache keyed by every `packages.lock.json`; restore is locked; tests reuse the build (`-NoBuild`).
- **Artifacts:** test results kept 3 days (about 260 KB per run); the evidence record (about 1 KB) kept 30 days. Neither holds school data, keys or secrets.
- **Timeouts:** quick 8 min, full gate 60 min (measured 16.5), ci-result 5 min.

## 6. Branch protection and the owner merge procedure

**Measured on 2026-12-01:**
- `main` has **no branch protection and no rulesets**, so `ci-result` is not server-enforced today, even on the public repository.
- The organization is on **GitHub Free**. GitHub's plans page lists protected branches for private repositories only from **GitHub Team** upward. Rulesets also need Team or Enterprise.
- Once ParvNegar is private on Free, required status checks, required reviews and bypass restrictions are **not available**.

**Procedural control (not server-enforced):** the owner merges only after running this check:

```
powershell -File tools/ci/Test-MergeReadiness.ps1 -Pr <n>
```

It confirms all of the following:
- the PR is open, not a draft, targets `main` and comes from this repository;
- the newest run for the exact head SHA has `ci-result = success`;
- verified evidence exists for the merge of the **current** main tip and that head.

It then prints the merge command pinned to the head SHA, `gh pr merge <n> --merge --match-head-commit <sha>`. GitHub enforces the pin: it refuses the merge if the head moved. The script never merges.

If the owner later moves to GitHub Team, configure branch protection on `main`:
- required check `ci-result`;
- "require branches to be up to date";
- no bypass.

## 7. Cost

GitHub bills included compute as a dollar amount (Free organization: $12 per month, about 2,000 Linux 2-core minutes at $0.006). Windows 2-core costs $0.010 per minute. Artifact storage (500 MB) is shared with Packages. Source: docs.github.com billing pages, read 2026-12-01. Per-job rounding is not stated on those pages, so the minute-rounded figures below are **estimates**.

| Run type | Measured duration | Estimated billed (private) |
|---|---|---|
| Draft run, old design (Linux classify, Windows hygiene, Linux ci-result) | 27 s wall; Windows job 17 s | about 1 Windows + 2 Linux minutes = $0.022 |
| Draft run, new design (run 46712927795) | 57 s wall; quick 37 s + ci-result 14 s, Linux only | 2 Linux minutes = $0.012 |
| Full run, old design (run 46359957170) | full gate 16 min 27 s; plus Windows hygiene 14 s | about 18 Windows + 2 Linux minutes = $0.192 (32 Linux-minute equivalents) |
| Full run, new design (run 46713664254) | 12 min 2 s wall; full gate 11 min 5 s, quick 39 s, ci-result 8 s | about 12 Windows + 2 Linux minutes = $0.132 (22 Linux-minute equivalents) |
| Evidence run, documentation push on a ready PR (run 46722715128) | 45 s wall; quick 30 s, full-gate skipped, ci-result 9 s, Linux only | 2 Linux minutes = $0.012 |
| Evidence run, post-merge push to `main` (run 47301800456, 2026-12-04) | 53 s wall; quick 42 s, full-gate skipped, ci-result 6 s, Linux only | 2 Linux minutes = $0.012 |

**Approved budget (CI-TARGET, 2026-12-04):**
- Target: **200 Linux-minute equivalents per month**, about 10% of the shared allowance (about $1.20).
- Warning threshold: **300 Linux-minute equivalents per month**, about 15% (about $1.80).
- These are planning and reporting targets. They never skip a required qualification, never disable a build/test combination and never authorize additional paid usage.
- If usage reaches the warning threshold, report it to the owner. The owner decides; the agent does not weaken gates to stay under it.
- Report usage from measured runner durations. Label any private-repository dollar figure as an estimate (rounding rules above).

The target covers about 6 full qualifications plus routine draft and evidence runs.

## 8. Not covered by CI (by design; run locally before a merge request)

| Item | Reason | Local command |
|---|---|---|
| UI evidence flow in Light and Dark | Needs an interactive desktop that no other window covers (privacy guard) | `tools/Run-UiSmoke.ps1` |
| Shell smoke on real windows | Same | `ParvNegar.exe --smoke <dir>` per build |
| Compatibility kit | Needs real Windows 7, 8.1 and 10 machines | `tools/Build-CompatKit.ps1`, then `RUN-COMPAT.cmd` |

GitHub-hosted Windows runners do **not** qualify Windows 7, 8.1 or 10.

## 9. History

- CI-1 (2026-11-27): selective CI with path classification; Windows hygiene job on every run.
- CI-DRAFT (2026-12-01, commit `adf539b`): draft PRs hygiene only. It let a draft with source changes report `ci-result = success` (run 46701719141). **Superseded by CI-2**, where such a draft fails `ci-result`.
- CI-2 (2026-12-01): this document.
