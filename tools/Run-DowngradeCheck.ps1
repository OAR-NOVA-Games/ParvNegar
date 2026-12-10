<#
.SYNOPSIS
  Phase 3A downgrade qualification (PHASE-03A-DESIGN §18.6): a REAL Phase 2 build (ParvNegar.FaultHost compiled
  from the reviewed Phase 2 merge commit) tries to sign in and to recover on Phase 3A installations: schema 3 in the
  legacy layout, a rotated installation (marker V2), and an old V1 marker substituted before retirement. It must
  fail closed with every protected file byte-identical, including when a substituted V1 marker has no usable witness.
  Synthetic installations only; one run per combination.
  Not part of test.ps1 because it needs the old build (git worktree under artifacts\phase2-src).
#>
param(
    [string]$Phase2Commit = "0c63d8f812d7d2439275e6481c15d12173dae544",
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$src = Join-Path $root "artifacts\phase2-src"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"; $env:DOTNET_NOLOGO = "1"
if (-not (Test-Path (Join-Path $src ".git"))) {
    $ErrorActionPreference = "Continue"
    & git -C $root worktree add --detach $src $Phase2Commit 2>&1 | Out-Null
    $ErrorActionPreference = "Stop"
}
$head = (& git -C $src rev-parse HEAD).Trim()
if ($head -ne $Phase2Commit) { throw "phase 2 worktree is at $head, expected $Phase2Commit" }
$failed = 0
$summary = New-Object System.Collections.Generic.List[string]
foreach ($tfm in @("net10.0-windows", "net48")) {
    foreach ($rid in @("win-x64", "win-x86")) {
        $ErrorActionPreference = "Continue"
        $b = & dotnet build (Join-Path $src "tests\ParvNegar.FaultHost\ParvNegar.FaultHost.csproj") -c $Configuration -f $tfm -r $rid 2>&1 | Out-String
        $ErrorActionPreference = "Stop"
        $exe = Join-Path $src "tests\ParvNegar.FaultHost\bin\$Configuration\$tfm\$rid\ParvNegar.FaultHost.exe"
        if (-not (Test-Path $exe)) { Write-Host $b; throw "Phase 2 fault host build failed for $tfm $rid" }
        $env:PARVNEGAR_PHASE2_FAULTHOST = $exe
        $env:PARVNEGAR_EXPECTED_ARCH = $rid.Substring(4)
        $ErrorActionPreference = "Continue"
        $t = & dotnet test (Join-Path $root "tests\ParvNegar.Qualification.Tests\ParvNegar.Qualification.Tests.csproj") -c $Configuration -f $tfm -r $rid --filter "FullyQualifiedName~Phase2DowngradeTests" --logger "console;verbosity=normal" 2>&1 | Out-String
        $code = $LASTEXITCODE
        $ErrorActionPreference = "Stop"
        $line = ($t -split "`n" | Where-Object { $_ -match "(Passed!|Failed!|Total tests)" } | Select-Object -Last 1)
        $summary.Add(("{0,-16} {1,-8} exit={2} {3}" -f $tfm, $rid, $code, $(if ($line) { $line.Trim() } else { "NO SUMMARY" })))
        ($t -split "`n" | Where-Object { $_ -match "PHASE2 " }) | ForEach-Object { $summary.Add("    " + $_.Trim()) }
        if ($code -ne 0) { $failed++; Write-Host $t }
    }
}
Remove-Item Env:\PARVNEGAR_PHASE2_FAULTHOST, Env:\PARVNEGAR_EXPECTED_ARCH -ErrorAction SilentlyContinue
$summary | ForEach-Object { Write-Host $_ }
Write-Host "PHASE2_COMMIT=$Phase2Commit"
Write-Host "DOWNGRADE_FAILED_RUNS=$failed"
exit $failed
