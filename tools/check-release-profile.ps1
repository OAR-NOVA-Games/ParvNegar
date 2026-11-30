<#
.SYNOPSIS
  Commercial release gate for one build output folder (docs/phase-02/RELEASE-GATE.md).
  Mandatory on the exact folder that would be shipped to a customer. Fails when:
    - the build is not the Production trust profile;
    - the embedded trust anchors hold no approved production key (pn-prod-*) or hold a development/test key;
    - private key material, the issuer, the developer tool, the fault host or test assemblies are present;
    - the product identity or edition metadata is missing.
  Development and compatibility builds are expected to FAIL this gate: they are internal, non-production artifacts.
  Prints RELEASE_PROFILE_OK or RELEASE_PROFILE_PROBLEMS=<n>.
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\check-release-profile.ps1 -OutputDir src\ParvNegar.App\bin\Release\net48\win-x86
#>
param([Parameter(Mandatory = $true)][string]$OutputDir)
$ErrorActionPreference = "Stop"
$problems = New-Object System.Collections.Generic.List[string]
if (-not (Test-Path $OutputDir)) { Write-Host "RELEASE PROFILE FAIL: output folder not found"; Write-Host "RELEASE_PROFILE_PROBLEMS=1"; exit 1 }
$dir = (Resolve-Path $OutputDir).Path

$main = @("ParvNegar.dll", "ParvNegar.exe") | ForEach-Object { Join-Path $dir $_ } | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $main) { $problems.Add("ParvNegar.dll / ParvNegar.exe not found") }
else {
    # Custom-attribute and resource strings are stored as UTF-8 / raw bytes: a Latin-1 view is enough to find them.
    $text = [System.Text.Encoding]::GetEncoding(28591).GetString([System.IO.File]::ReadAllBytes($main))
    if ($text -notmatch "ParvTrustProfile.{1,4}Production") { $problems.Add("trust profile is not Production") }
    $anchors = [regex]::Match($text, '\{"environment":"[a-z]+","format":"PARVNEGAR-TRUST-ANCHORS-V1","keys":\[[^\]]*\]\}')
    if (-not $anchors.Success) { $problems.Add("embedded trust anchors not found") }
    else {
        $a = $anchors.Value
        if ($a -notmatch '"environment":"production"') { $problems.Add("embedded trust anchors are not the production set") }
        if ($a -notmatch '"kid":"pn-prod-') { $problems.Add("no approved production trust anchor (owner key ceremony required)") }
        if ($a -match 'pn-dev-|pn-test-') { $problems.Add("development or test trust anchor embedded") }
    }
    foreach ($m in @("OAR NOVA Games Studio", "ParvNegar")) { if ($text -notmatch [regex]::Escape($m)) { $problems.Add("product identity metadata missing: $m") } }
}

$forbidden = @("ParvNegar.Issuer*", "ParvNegar.DevTool*", "ParvNegar.FaultHost*", "*.pnsk", "*.pem", "*.pfx", "*.p12", "*.key",
               "xunit*", "*.Tests.dll", "Microsoft.TestPlatform*", "testhost*", "Microsoft.VisualStudio.TestPlatform*", "*.pnprov", "bootstrap*.txt")
foreach ($f in $forbidden) {
    Get-ChildItem $dir -Recurse -File -Filter $f -ErrorAction SilentlyContinue | ForEach-Object { $problems.Add("forbidden file in release output: $($_.Name)") }
}
Get-ChildItem $dir -Recurse -File -Include *.json, *.txt, *.config, *.xml -ErrorAction SilentlyContinue | ForEach-Object {
    $t = Get-Content $_.FullName -Raw -ErrorAction SilentlyContinue
    if ($t -match 'BEGIN (EC |ENCRYPTED )?PRIVATE KEY|PARVNEGAR-SIGNING-KEY-V1') { $problems.Add("private key material: $($_.Name)") }
}

if ($problems.Count -eq 0) { Write-Host "RELEASE_PROFILE_OK"; exit 0 }
$problems | ForEach-Object { Write-Host "RELEASE PROFILE FAIL: $_" }
Write-Host "RELEASE_PROFILE_PROBLEMS=$($problems.Count)"
exit 1
