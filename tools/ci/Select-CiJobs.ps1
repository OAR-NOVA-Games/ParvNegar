<#
.SYNOPSIS
  Qualification planning for the selective CI (docs/phase-02/CI-STRATEGY.md, decision CI-2).
  Works on Windows PowerShell 5.1 and PowerShell 7 (Linux and Windows).

  1. Path classification (Get-CiDecision): does the change need FULL qualification (build x4, tests x4,
     cross-edition, isolation with outputs, dependency and native checks)?
       - known documentation-only paths            -> not required
       - anything else, unknown paths included     -> required
       - classification failure or empty list      -> required (fail closed)
  2. Qualification plan (Get-QualificationPlan), in order:
       manual full validation                      -> run
       full qualification not required             -> not-required
       verified evidence for the same content      -> evidence      (no new full run)
       draft pull request                          -> deferred-draft (ci-result FAILS: not qualified)
       otherwise                                   -> run
  3. Evidence (Find-QualificationEvidence): an earlier successful full-gate job of this workflow, in this
     repository, whose tested tree is reproduced here and has the same build-affecting content
     (Get-TreeFingerprint: every non-documentation path, mode and blob). Data from GitHub's API decides the
     run, job, repository, head commit and conclusion; the run's own evidence record is only used for the
     parents of its merge commit, and the tested tree is recomputed from them. Anything missing or different:
     no evidence, so the full gate runs.
  4. Aggregate (Get-CiAggregate): the one required check "ci-result".

.EXAMPLE
  ./tools/ci/Select-CiJobs.ps1 -Files docs/phase-02/X.md,README.md      -> mode=not-required
#>
param(
    [string[]]$Files,
    [string]$Base,
    [string]$Head = "HEAD",
    [switch]$ForceFull,
    [switch]$Draft,
    [string]$Event,
    [string]$Repository,
    [string]$PrHeadRef,
    [string]$RunId,
    [string]$WorkDir
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "CiPolicy.ps1")

if ($true) {
    $changed = $Files
    if (-not $changed -and $Base) {
        $changed = @(git diff --name-only "$Base...$Head")
        if ($LASTEXITCODE -ne 0) { $changed = $null }
    }
    if ($ForceFull) { $changed = @("manual") }
    $d = Get-CiDecision $changed $ForceFull.IsPresent
    $evidenceRun = $null
    if ($d.Full -and -not $ForceFull -and $Repository) {
        try {
            if (-not $WorkDir) { $WorkDir = Join-Path ([IO.Path]::GetTempPath()) "parvnegar-evidence" }
            $tree = (git rev-parse "HEAD^{tree}")
            $evidenceRun = Find-QualificationEvidence $Repository $Event $PrHeadRef $Head $RunId $tree $WorkDir
        } catch { Write-Host ("evidence: lookup failed, full qualification stays required: " + $_.Exception.Message); $evidenceRun = $null }
    }
    $mode = Get-QualificationPlan $d.Full $ForceFull.IsPresent $Draft.IsPresent ($null -ne $evidenceRun)
    Write-Host ("mode=" + $mode + "  required=" + $d.Full.ToString().ToLowerInvariant() + "  (" + $d.Reason + ")" + $(if ($evidenceRun) { "  evidence run " + $evidenceRun } else { "" }))
    if ($env:GITHUB_OUTPUT) {
        Add-Content -Path $env:GITHUB_OUTPUT -Value ("mode=" + $mode)
        Add-Content -Path $env:GITHUB_OUTPUT -Value ("evidence_run=" + $(if ($evidenceRun) { $evidenceRun } else { "" }))
    }
    # The plan was decided. A failed native lookup (for example an expired evidence artifact) only means
    # "no evidence" and must not leak its exit code into the step result.
    exit 0
}
