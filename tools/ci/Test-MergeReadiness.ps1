<#
.SYNOPSIS
  Owner-run, read-only exact-SHA merge check (docs/phase-02/CI-STRATEGY.md §6). It never merges.
  Needed because GitHub Free cannot enforce branch protection or rulesets on a private repository, and
  because GitHub does not re-run pull_request checks when main moves.

  READY only when all of these hold:
    - the pull request is open, not a draft, targets main and comes from this repository;
    - the newest ci run for the exact head commit completed with ci-result = success;
    - verified full-qualification evidence exists whose build-affecting content equals the merge of the
      CURRENT main tip and the head commit (git merge-tree, computed locally). A moved main with
      build-affecting changes therefore needs a new qualification.
  Then it prints the merge command pinned to the head commit (--match-head-commit): GitHub refuses the merge
  if the head moved after the check.

.EXAMPLE
  powershell -File tools/ci/Test-MergeReadiness.ps1 -Pr 2
#>
param(
    [Parameter(Mandatory = $true)][int]$Pr,
    [string]$Repository = "OAR-NOVA-Games/ParvNegar"
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "CiPolicy.ps1")
Set-Location (Resolve-Path (Join-Path $PSScriptRoot "..\.."))

function NotReady([string]$why) { Write-Host "MERGE_NOT_READY: $why"; exit 1 }

$p = Invoke-GhJson "repos/$Repository/pulls/$Pr"
if ($p.state -ne "open") { NotReady "pull request is $($p.state)" }
if ($p.draft) { NotReady "pull request is a draft: full qualification is deferred" }
if ($p.base.ref -ne "main") { NotReady "base is $($p.base.ref), not main" }
if ($p.head.repo.full_name -ne $Repository) { NotReady "head branch is not in $Repository" }
$head = $p.head.sha
$mainTip = (Invoke-GhJson "repos/$Repository/git/ref/heads/main").object.sha

$runs = Invoke-GhJson "repos/$Repository/actions/workflows/ci.yml/runs?head_sha=$head&event=pull_request&per_page=10"
$latest = @($runs.workflow_runs) | Sort-Object { [DateTime]$_.created_at } -Descending | Select-Object -First 1
if (-not $latest) { NotReady "no ci run for head $head" }
if ($latest.status -ne "completed") { NotReady "ci run $($latest.id) is $($latest.status)" }
$result = @((Invoke-GhJson "repos/$Repository/actions/runs/$($latest.id)/jobs?per_page=50").jobs | Where-Object { $_.name -eq "ci-result" })
if ($result.Count -ne 1 -or $result[0].conclusion -ne "success") { NotReady "ci-result of run $($latest.id) is not success" }

& git fetch --quiet origin main $head
if ($LASTEXITCODE -ne 0) { NotReady "git fetch failed" }
$mergeTree = Get-MergeTree $mainTip $head
if (-not $mergeTree) { NotReady "head does not merge cleanly into the current main tip $mainTip" }
$work = Join-Path ([IO.Path]::GetTempPath()) ("parvnegar-merge-check-" + [Guid]::NewGuid().ToString("N"))
try { $evidence = Find-QualificationEvidence $Repository "pull_request" $p.head.ref $head "" $mergeTree $work }
finally { if (Test-Path -LiteralPath $work) { Remove-Item -LiteralPath $work -Recurse -Force } }
if (-not $evidence) {
    $changed = @(git diff --name-only "$mainTip...$head")
    if (-not (Get-CiDecision $changed $false).Full) { Write-Host "Documentation-only pull request: full qualification not required." }
    else { NotReady "no verified full qualification for the merge of main $mainTip and head $head (main moved or evidence expired): update the branch or run the full gate" }
} else { Write-Host "Verified full qualification: run $evidence" }

Write-Host "MERGE_READY head=$head main=$mainTip"
Write-Host "Owner command (not run by this script): gh pr merge $Pr --merge --match-head-commit $head"
exit 0
