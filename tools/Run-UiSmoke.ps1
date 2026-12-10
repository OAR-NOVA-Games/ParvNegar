<#
.SYNOPSIS
  Light/Dark UI evidence run (UI-UX-REPORT.md). Creates a SYNTHETIC installation for one build:
    1. ParvNegar.exe --smoke <out> --prepare      activation request for <out>\synthetic-root
    2. ParvNegar.Issuer issue / issue-provisioning with the DEVELOPMENT key (.local\dev-signing, never committed)
    3. ParvNegar.exe --smoke <out> --flow         drives license -> provisioning -> setup -> recovery key ->
                                                  workspace -> accounts -> security -> settings -> lock -> login ...
  and captures every screen in both themes.
    4. ParvNegar.DevTool gen-interrupt-commit     real process kill right after P6 (the product binary has no fault
                                                  hook); the script then removes the witness
    5. ParvNegar.exe --smoke <out> --flow-ambiguous  dual-key completion of the ambiguous state (ADR-P3A-05) Close other windows first: captures are refused when another
  window covers ParvNegar (privacy guard).
#>
param(
    [string]$Tfm = "net10.0-windows",
    [string]$Rid = "win-x64",
    [string]$Configuration = "Release",
    [string]$OutDir = (Join-Path $PSScriptRoot "..\artifacts\ui-smoke")
)
$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$exe = Join-Path $root "src\ParvNegar.App\bin\$Configuration\$Tfm\$Rid\ParvNegar.exe"
$issuer = Get-ChildItem (Join-Path $root "tools\ParvNegar.Issuer\bin\$Configuration") -Recurse -Filter ParvNegar.Issuer.exe | Select-Object -First 1
$key = Join-Path $root ".local\dev-signing\pn-dev-2026-01.pnsk"
$pass = Join-Path $root ".local\dev-signing\passphrase.txt"
foreach ($f in @($exe, $key, $pass)) { if (-not (Test-Path $f)) { throw "Missing: $f" } }
if (-not $issuer) { throw "Missing issuer build" }

$OutDir = [IO.Path]::GetFullPath($OutDir)
if (Test-Path $OutDir) { Remove-Item -Recurse -Force $OutDir }
New-Item -ItemType Directory -Force $OutDir | Out-Null

$p = Start-Process -FilePath $exe -ArgumentList "--smoke `"$OutDir`" --prepare" -PassThru -Wait
if ($p.ExitCode -ne 0 -or -not (Test-Path "$OutDir\request.pnreq")) { throw "prepare failed ($($p.ExitCode))" }

& $issuer.FullName issue --request "$OutDir\request.pnreq" --key $key --passphrase-file $pass --customer-ref ui-smoke-synthetic --out "$OutDir\license.pnlic" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "issue failed" }
# Reissue (same license id, revision 2) for the end-to-end license-repair scenario (Phase 3A).
$payload = (& $issuer.FullName inspect "$OutDir\license.pnlic" | Select-Object -Last 1) | ConvertFrom-Json
& $issuer.FullName issue --request "$OutDir\request.pnreq" --key $key --passphrase-file $pass --customer-ref ui-smoke-synthetic --license-id $payload.license_id --revision 2 --out "$OutDir\license-r2.pnlic" | Out-Null
if ($LASTEXITCODE -ne 0) { throw "reissue failed" }
$prov = & $issuer.FullName issue-provisioning --license "$OutDir\license.pnlic" --key $key --passphrase-file $pass --owner-username owner.synthetic --out "$OutDir\owner.pnprov"
if ($LASTEXITCODE -ne 0) { throw "issue-provisioning failed" }
# The bootstrap code is the last output line; synthetic installation only.
[IO.File]::WriteAllText("$OutDir\bootstrap.txt", ($prov | Select-Object -Last 1))

$secrets = @("bootstrap.txt", "owner-password.txt", "rk-source.txt", "rk-target.txt")
try {
    $p = Start-Process -FilePath $exe -ArgumentList "--smoke `"$OutDir`" --flow" -PassThru -Wait
    Get-Content "$OutDir\ui-flow.tsv" | ForEach-Object { Write-Host $_ }
    Write-Host "UI_FLOW_EXIT=$($p.ExitCode)"
    if ($p.ExitCode -ne 0) { exit $p.ExitCode }

    # ADR-P3A-05: a real process kill right after P6, then the witness is removed (no other change), then the
    # Persian dual-key completion flow runs end to end in a fresh process.
    $rid = $Rid; $devTfm = if ($Tfm -like "net48*") { "net48" } else { "net10.0-windows" }
    $devtool = Join-Path $root "tools\ParvNegar.DevTool\bin\$Configuration\$devTfm\$rid\ParvNegar.DevTool.exe"
    if (-not (Test-Path $devtool)) { throw "Missing: $devtool" }
    $anchors = Join-Path $root "src\ParvNegar.App\Config\trust\Development.json"
    $line = & $devtool gen-interrupt-commit "$OutDir\synthetic-root" $anchors owner.synthetic "$OutDir\owner-password.txt" "$OutDir\rk-target.txt" | Select-Object -Last 1
    Write-Host "UI_INTERRUPT: $line (exit $LASTEXITCODE)"
    if ($line -notmatch "^GEN_INTERRUPT_COMMIT\tPASS\t" -or -not (Test-Path "$OutDir\rk-target.txt")) { throw "interrupt phase did not reach the kill point" }
    $witness = @(Get-ChildItem "$OutDir\synthetic-root" -Recurse -Filter generation-witness.json -File)
    if ($witness.Count -ne 1) { throw "expected exactly one witness, found $($witness.Count)" }
    Remove-Item $witness[0].FullName -Force
    $p = Start-Process -FilePath $exe -ArgumentList "--smoke `"$OutDir`" --flow-ambiguous" -PassThru -Wait
    Get-Content "$OutDir\ui-flow-ambiguous.tsv" | ForEach-Object { Write-Host $_ }
    Write-Host "UI_FLOW_AMBIGUOUS_EXIT=$($p.ExitCode)"
    exit $p.ExitCode
}
finally {
    foreach ($f in $secrets) { Remove-Item (Join-Path $OutDir $f) -Force -ErrorAction SilentlyContinue }
}
