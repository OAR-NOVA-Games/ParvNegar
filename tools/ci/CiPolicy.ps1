<#
.SYNOPSIS
  CI qualification policy functions (docs/phase-02/CI-STRATEGY.md). No parameters and no side effects when
  dot-sourced, so callers keep their own parameters. Used by Select-CiJobs.ps1, Test-CiMapping.ps1,
  Write-QualificationEvidence.ps1 and Test-MergeReadiness.ps1. Windows PowerShell 5.1 and PowerShell 7.
#>

# Documentation-only paths. Everything else (src, tests, tools, assets, build files, lock files,
# workflows, scripts, configuration, unknown files) needs full qualification.
$DocPatterns = @(
    '^docs/',
    '^[^/]+\.md$',                 # README.md, AGENTS.md, CHANGELOG.md ... at the root
    '^assets/brand-kit/00-Readme/',
    '^assets/publisher/README\.md$',
    '^LICENSE$'
)

function Test-IsDocumentation([string]$path) {
    $p = $path -replace '\\', '/'
    foreach ($re in $DocPatterns) { if ($p -match $re) { return $true } }
    return $false
}

function Get-CiDecision([string[]]$changed, [bool]$force) {
    if ($force) { return [pscustomobject]@{ Full = $true; Reason = "manual full validation" } }
    if ($null -eq $changed) { return [pscustomobject]@{ Full = $true; Reason = "changed files unknown" } }
    $list = @($changed | Where-Object { $_ -and $_.Trim() })
    if ($list.Count -eq 0) { return [pscustomobject]@{ Full = $true; Reason = "no changed files reported" } }
    $code = @($list | Where-Object { -not (Test-IsDocumentation $_) })
    if ($code.Count -gt 0) { return [pscustomobject]@{ Full = $true; Reason = "build-affecting or unmapped: " + (($code | Select-Object -First 5) -join ", ") } }
    return [pscustomobject]@{ Full = $false; Reason = "documentation only (" + $list.Count + " file(s))" }
}

function Get-QualificationPlan([bool]$required, [bool]$force, [bool]$draft, [bool]$hasEvidence) {
    if ($force) { return "run" }
    if (-not $required) { return "not-required" }
    if ($hasEvidence) { return "evidence" }
    if ($draft) { return "deferred-draft" }
    return "run"
}

<#
  The one required check. Passes only when quick validation passed and full qualification either passed in
  this run, was proven by verified evidence, or was legitimately unnecessary. A skipped, cancelled, failed or
  missing required job never passes, and a draft run never signals merge readiness when full qualification
  is required.
#>
function Get-CiAggregate([string]$quickResult, [string]$mode, [string]$fullResult) {
    function New-CiState([bool]$pass, [string]$state) { [pscustomobject]@{ Pass = $pass; State = $state } }
    if ($quickResult -ne "success") { return (New-CiState $false ("QUICK_VALIDATION_" + ("$quickResult".ToUpperInvariant()))) }
    switch ($mode) {
        "not-required" {
            if ($fullResult -eq "skipped") { return (New-CiState $true "FULL_VALIDATION_NOT_REQUIRED") }
            return (New-CiState $false "INCONSISTENT_FULL_GATE_$fullResult")
        }
        "evidence" {
            if ($fullResult -eq "skipped") { return (New-CiState $true "FULL_VALIDATION_SATISFIED_BY_EVIDENCE") }
            return (New-CiState $false "INCONSISTENT_FULL_GATE_$fullResult")
        }
        "deferred-draft" { return (New-CiState $false "FULL_VALIDATION_REQUIRED_DEFERRED_WHILE_DRAFT") }
        "run" {
            if ($fullResult -eq "success") { return (New-CiState $true "FULL_VALIDATION_PASSED") }
            if ($fullResult -eq "failure") { return (New-CiState $false "FULL_VALIDATION_FAILED") }
            if ($fullResult -eq "cancelled") { return (New-CiState $false "FULL_VALIDATION_CANCELLED") }
            return (New-CiState $false ("FULL_VALIDATION_MISSING_" + "$fullResult"))
        }
        default { return (New-CiState $false "CLASSIFICATION_UNAVAILABLE") }
    }
}

<# SHA-256 over every non-documentation entry (mode, type, object id, path) of a tree. $null on failure. #>
function Get-TreeFingerprint([string]$treeish) {
    if (-not $treeish) { return $null }
    $lines = @(Invoke-Native { git -c core.quotepath=on ls-tree -r --full-tree $treeish })
    if ($LASTEXITCODE -ne 0) { return $null }
    $kept = New-Object System.Collections.Generic.List[string]
    foreach ($l in $lines) {
        $tab = $l.IndexOf("`t")
        if ($tab -lt 0) { return $null }
        if (-not (Test-IsDocumentation $l.Substring($tab + 1))) { $kept.Add($l) }
    }
    $bytes = [System.Text.Encoding]::UTF8.GetBytes(($kept -join "`n"))
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return (($sha.ComputeHash($bytes) | ForEach-Object { $_.ToString("x2") }) -join "") } finally { $sha.Dispose() }
}

<# Parents of a commit, read from the commit object itself, so it also works in a shallow clone (where rev-list shows none). #>
function Get-CommitParents([string]$rev) {
    $lines = @(Invoke-Native { git cat-file -p $rev })
    if ($LASTEXITCODE -ne 0) { return $null }
    $parents = @()
    foreach ($l in $lines) {
        if ($l -eq "") { break }   # end of the header
        if ($l -match '^parent ([0-9a-f]{40})$') { $parents += $Matches[1] }
    }
    return $parents   # callers wrap the result in @()
}

function Get-MergeTree([string]$first, [string]$second) {
    $out = @(Invoke-Native { git merge-tree --write-tree $first $second })
    if ($LASTEXITCODE -ne 0 -or $out.Count -eq 0) { return $null }
    return $out[0].Trim()
}

<#
  Decides whether an evidence record proves the current content. $apiHeadSha comes from GitHub's API (the
  run's head commit), never from the record. Returns $null when accepted, otherwise the reason.
#>
function Test-QualificationEvidence($record, [string]$apiHeadSha, [string]$currentTree) {
    if ($null -eq $record -or "$($record.schema)" -ne "1") { return "unknown evidence format" }
    $parents = @($record.parents | Where-Object { $_ })
    $tested = $null
    if ($parents.Count -eq 2) {
        if ($parents[1] -ne $apiHeadSha) { return "merge commit is not based on the run's head commit" }
        $tested = Get-MergeTree $parents[0] $parents[1]
    } elseif ("$($record.tested_sha)" -eq $apiHeadSha) {
        $tested = (Invoke-Native { git rev-parse --verify --quiet "$apiHeadSha^{tree}" })
    } else { return "tested commit is not the run's head commit" }
    if (-not $tested) { return "tested tree cannot be reproduced here" }
    if ($tested -ne "$($record.tested_tree)") { return "reproduced tree differs from the tested tree" }
    $a = Get-TreeFingerprint $tested
    $b = Get-TreeFingerprint $currentTree
    if (-not $a -or -not $b) { return "fingerprint unavailable" }
    if ($a -ne $b) { return "build-affecting content differs" }
    return $null
}

<# Runs a native command; its stderr is discarded and never becomes a terminating error (Windows PowerShell 5.1). $LASTEXITCODE stays set. #>
function Invoke-Native([scriptblock]$command) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try { & $command 2>$null } finally { $ErrorActionPreference = $old }
}

function Invoke-GhJson([string]$path) {
    $out = Invoke-Native { gh api -H "Accept: application/vnd.github+json" $path }
    if ($LASTEXITCODE -ne 0) { throw "GitHub API request failed: $path" }
    return (($out | Out-String) | ConvertFrom-Json)
}

<#
  Looks for verified full-qualification evidence (pull_request runs of this workflow on the PR branch).
  For a push to main, the commit must be the merge commit of a merged pull request from this repository
  (GitHub API), and that PR's evidence must match main's new tree. Returns the evidence run id or $null.
#>
function Find-QualificationEvidence([string]$repo, [string]$evt, [string]$prHeadRef, [string]$pushSha, [string]$currentRunId, [string]$currentTree, [string]$work) {
    $branch = $null
    if ($evt -eq "pull_request") { $branch = $prHeadRef }
    elseif ($evt -eq "push") {
        $prs = @(Invoke-GhJson "repos/$repo/commits/$pushSha/pulls")
        $pr = @($prs | Where-Object { $_.merged_at -and $_.merge_commit_sha -eq $pushSha -and $_.base.ref -eq "main" -and $_.head.repo.full_name -eq $repo }) | Select-Object -First 1
        if (-not $pr) { Write-Host "evidence: the push is not the merge commit of a merged pull request from $repo"; return $null }
        $branch = $pr.head.ref
        Write-Host ("evidence: merge commit of pull request #" + $pr.number + " (" + $branch + ")")
    } else { return $null }
    if (-not $branch) { return $null }
    $runs = Invoke-GhJson ("repos/$repo/actions/workflows/ci.yml/runs?branch=" + [uri]::EscapeDataString($branch) + "&event=pull_request&status=success&per_page=20")
    foreach ($run in @($runs.workflow_runs | Select-Object -First 10)) {
        if ("$($run.id)" -eq $currentRunId) { continue }
        if ($run.repository.full_name -ne $repo -or $run.head_repository.full_name -ne $repo) { continue }
        if (-not ("$($run.path)" -like ".github/workflows/ci.yml*")) { continue }
        $jobs = Invoke-GhJson "repos/$repo/actions/runs/$($run.id)/jobs?per_page=50"
        $full = @($jobs.jobs | Where-Object { $_.name -eq "full-gate" })
        if ($full.Count -ne 1 -or $full[0].conclusion -ne "success") { continue }
        $dir = Join-Path $work ("run-" + $run.id)
        Invoke-Native { gh run download "$($run.id)" -R $repo -n qualification-evidence -D $dir } | Out-Null
        if ($LASTEXITCODE -ne 0) { Write-Host "evidence: run $($run.id) has no evidence record (expired or absent)"; continue }
        $file = Join-Path $dir "qualification-evidence.json"
        if (-not (Test-Path -LiteralPath $file)) { continue }
        $rec = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
        if ($rec.repository -ne $repo -or "$($rec.run_id)" -ne "$($run.id)") { Write-Host "evidence: run $($run.id) record does not belong to this run"; continue }
        $why = Test-QualificationEvidence $rec "$($run.head_sha)" $currentTree
        if ($null -eq $why) { return "$($run.id)" }
        Write-Host "evidence: run $($run.id) rejected: $why"
    }
    return $null
}

