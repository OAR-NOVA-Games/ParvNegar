<#
.SYNOPSIS
  Phase 3A performance measurements (docs/phase-03a/PERFORMANCE-REPORT.md): synthetic 1, 50 and 500 MB databases,
  rotation per step, temporary storage, peak memory, sign-in and recovery with the production Argon2id profile.
  Runs Modern x64 and Legacy x86 (the constrained target) by default. Measures this machine only.
#>
param(
    [string[]]$Combinations = @("net10.0-windows|win-x64", "net48|win-x86"),
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"; $env:DOTNET_NOLOGO = "1"
$perf = Join-Path $root "artifacts\perf"
if (Test-Path $perf) { Remove-Item -Recurse -Force $perf }
$failed = 0
foreach ($c in $Combinations) {
    $tfm, $rid = $c -split "\|"
    $env:PARVNEGAR_EXPECTED_ARCH = $rid.Substring(4)
    $ErrorActionPreference = "Continue"
    $t = & dotnet test (Join-Path $root "tests\ParvNegar.Qualification.Tests\ParvNegar.Qualification.Tests.csproj") -c $Configuration -f $tfm -r $rid --filter "FullyQualifiedName~RotationPerformanceTests" --logger "console;verbosity=normal" 2>&1 | Out-String
    $code = $LASTEXITCODE
    $ErrorActionPreference = "Stop"
    Write-Host ("{0} {1} exit={2}" -f $tfm, $rid, $code)
    if ($code -ne 0) { $failed++; Write-Host $t }
}
Remove-Item Env:\PARVNEGAR_EXPECTED_ARCH -ErrorAction SilentlyContinue
Get-ChildItem $perf -Filter *.tsv | ForEach-Object { Write-Host "== $($_.Name)"; Get-Content $_.FullName | ForEach-Object { Write-Host $_ } }
Write-Host "PERFORMANCE_FAILED_RUNS=$failed"
exit $failed
