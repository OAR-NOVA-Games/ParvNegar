<#
.SYNOPSIS
  Writes the qualification evidence record of a successful full gate (docs/phase-02/CI-STRATEGY.md §4).
  Runs as the last step of the full-gate job, only when every earlier step passed. The record says what was
  tested: the checked-out commit, its tree and its parents (for a pull request: the base and head commits of
  GitHub's test merge), plus the build-affecting fingerprint. Later runs recompute the tree from the parents
  and trust GitHub's API, not this file, for the run, job, conclusion and head commit.
#>
param(
    [Parameter(Mandatory = $true)][string]$Repository,
    [Parameter(Mandatory = $true)][string]$RunId,
    [Parameter(Mandatory = $true)][string]$RunAttempt,
    [Parameter(Mandatory = $true)][string]$Event,
    [Parameter(Mandatory = $true)][string]$Sha,
    [Parameter(Mandatory = $true)][string]$OutFile
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "CiPolicy.ps1")

$head = (git rev-parse HEAD).Trim()
if ($head -ne $Sha) { throw "checked-out commit $head is not the workflow commit $Sha" }
$tree = (git rev-parse "HEAD^{tree}").Trim()
$parents = @(Get-CommitParents HEAD)   # the CI checkout is shallow: read the commit object, not the history
if ($Event -eq "pull_request" -and $parents.Count -ne 2) { throw "pull_request test merge commit must have 2 parents, found $($parents.Count)" }
$fingerprint = Get-TreeFingerprint $tree
if (-not $fingerprint) { throw "fingerprint unavailable" }
$record = [ordered]@{
    schema      = 1
    repository  = $Repository
    workflow    = ".github/workflows/ci.yml"
    run_id      = $RunId
    run_attempt = $RunAttempt
    event       = $Event
    tested_sha  = $head
    tested_tree = $tree
    parents     = $parents
    fingerprint = $fingerprint
    created_utc = [DateTime]::UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
}
$dir = Split-Path -Parent $OutFile
if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
[IO.File]::WriteAllText($OutFile, ($record | ConvertTo-Json -Depth 3), (New-Object System.Text.UTF8Encoding($false)))
Write-Host ("QUALIFICATION_EVIDENCE tested=" + $head + " tree=" + $tree + " fingerprint=" + $fingerprint)
