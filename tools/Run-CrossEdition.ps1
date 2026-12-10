<#
.SYNOPSIS
  Cross-edition / cross-architecture interoperability test (Phase 1, CROSS-EDITION-EVIDENCE.md).
  Each of the four builds (Modern net10 x64/x86, Legacy net48 x64/x86) produces a synthetic encrypted data set
  and backup; every build then consumes every data set (16 pairs). Synthetic data and scratch keys only.
.PARAMETER Configuration
  Build configuration of tools/ParvNegar.DevTool (default Release). Build first with build.ps1.
#>
param(
    [string]$Configuration = "Release",
    [string]$OutDir = (Join-Path $PSScriptRoot "..\artifacts\interop")
)
$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$builds = @(
    @{ Name = "modern-net10-x64"; Path = "tools\ParvNegar.DevTool\bin\$Configuration\net10.0-windows\win-x64\ParvNegar.DevTool.exe" },
    @{ Name = "modern-net10-x86"; Path = "tools\ParvNegar.DevTool\bin\$Configuration\net10.0-windows\win-x86\ParvNegar.DevTool.exe" },
    @{ Name = "legacy-net48-x64"; Path = "tools\ParvNegar.DevTool\bin\$Configuration\net48\win-x64\ParvNegar.DevTool.exe" },
    @{ Name = "legacy-net48-x86"; Path = "tools\ParvNegar.DevTool\bin\$Configuration\net48\win-x86\ParvNegar.DevTool.exe" }
)
if (Test-Path $OutDir) { Remove-Item -Recurse -Force $OutDir }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add("producer`tconsumer`tcheck`tstatus`tdetail")
$failures = 0

foreach ($b in $builds) {
    $exe = Join-Path $root $b.Path
    if (-not (Test-Path $exe)) { throw "Missing build: $exe (run build.ps1 first)" }
    $out = & $exe interop-produce (Join-Path $OutDir $b.Name)
    if ($LASTEXITCODE -ne 0) { $failures++; $lines.Add("$($b.Name)`t-`tPRODUCE`tFAIL`texit=$LASTEXITCODE $out") }
    else { $lines.Add("$($b.Name)`t-`tPRODUCE`tPASS`t$out") }
}

foreach ($p in $builds) {
    foreach ($c in $builds) {
        $exe = Join-Path $root $c.Path
        $result = & $exe interop-consume (Join-Path $OutDir $p.Name)
        $code = $LASTEXITCODE
        foreach ($r in $result) {
            if ($r -match "^CONTEXT") { continue }
            $lines.Add("$($p.Name)`t$($c.Name)`t$r")
        }
        if ($code -ne 0) { $failures += $code }
        Write-Host ("{0,-18} -> {1,-18} exit={2}" -f $p.Name, $c.Name, $code)
    }
}

# ---- Licensing (Phase 2): every build must read the same binding claims, and a license issued for a
# request made by one build must verify in all four. Ephemeral TEST signing key created for this run only.
$issuer = Get-ChildItem (Join-Path $root "tools\ParvNegar.Issuer\bin\$Configuration") -Recurse -Filter ParvNegar.Issuer.exe | Select-Object -First 1
if (-not $issuer) { throw "Missing issuer build (dotnet build tools\ParvNegar.Issuer)" }
$lic = Join-Path $OutDir "licensing"
New-Item -ItemType Directory -Force $lic | Out-Null
$claimsSeen = @{}
foreach ($b in $builds) {
    $exe = Join-Path $root $b.Path
    $sig = & $exe license-signals x
    $claimLine = ($sig | Where-Object { $_ -like "CLAIMS*" }) -replace "^CLAIMS\t[^\t]+\t", ""
    $claimsSeen[$b.Name] = $claimLine
    $ok = $LASTEXITCODE -eq 0
    if (-not $ok) { $failures++ }
    $lines.Add("$($b.Name)`t-`tLICENSE_SIGNALS`t$(if ($ok) {'PASS'} else {'FAIL'})`t$(($sig | Where-Object { $_ -like 'SIGNALS*' }) -replace '^SIGNALS\t[^\t]+\t','')")
}
$distinct = @($claimsSeen.Values | Sort-Object -Unique)
if ($distinct.Count -ne 1) { $failures++; $lines.Add("all`t-`tLICENSE_CLAIMS_IDENTICAL`tFAIL`t$($distinct -join ' | ')") }
else { $lines.Add("all`t-`tLICENSE_CLAIMS_IDENTICAL`tPASS`tdigest prefixes $($distinct[0])") }

$env:PARVNEGAR_SIGNING_PASSPHRASE = [Convert]::ToBase64String((1..32 | ForEach-Object { [byte](Get-Random -Maximum 256) }))
& $issuer.FullName keygen --kid pn-test-crossedition --environment test --out (Join-Path $lic "test.pnsk") --trust-out (Join-Path $lic "test-anchors.json") | Out-Null
foreach ($p in $builds) {
    $req = Join-Path $lic "$($p.Name).pnreq"
    & (Join-Path $root $p.Path) license-request $req | Out-Null
    $licFile = Join-Path $lic "$($p.Name).pnlic"
    & $issuer.FullName issue --request $req --key (Join-Path $lic "test.pnsk") --customer-ref crossedition-test --out $licFile | Out-Null
    if ($LASTEXITCODE -ne 0) { $failures++; $lines.Add("$($p.Name)`t-`tLICENSE_ISSUE`tFAIL`texit=$LASTEXITCODE"); continue }
    foreach ($c in $builds) {
        $v = & (Join-Path $root $c.Path) license-verify $licFile (Join-Path $lic "test-anchors.json")
        $ok = $LASTEXITCODE -eq 0
        if (-not $ok) { $failures++ }
        $lines.Add("$($p.Name)`t$($c.Name)`tLICENSE_VERIFY`t$(if ($ok) {'PASS'} else {'FAIL'})`t$(($v -replace '^LICENSE\t[^\t]+\t',''))")
    }
}
# ---- Key generations (Phase 3A): an installation made by each build is rotated, interrupted, resumed, transferred
# and re-enrolled by the OTHER builds, then verified by all four (16 pairs). Real DPAPI LocalMachine and device
# signals of this computer; synthetic installations, passwords and keys under the artifacts folder only.
$gen = Join-Path $OutDir "generations"
New-Item -ItemType Directory -Force $gen | Out-Null
function SyntheticSecret { "synthetic " + (([guid]::NewGuid().ToString("N")) + ([guid]::NewGuid().ToString("N"))).Substring(0, 40) }
function WriteSecret([string]$file) { [IO.File]::WriteAllText($file, (SyntheticSecret), (New-Object System.Text.UTF8Encoding($false))) }
function GenStep([string]$producer, $build, [string[]]$genArgs) {
    $out = & (Join-Path $root $build.Path) @genArgs
    $code = $LASTEXITCODE
    $line = ($out | Where-Object { $_ -like "GEN_*" } | Select-Object -Last 1)
    if (-not $line) { $line = "GEN_UNKNOWN`tFAIL`texit=$code" }
    $parts = $line -split "`t", 3
    # gen-interrupt-commit ends by killing its own process (exit -1): that exit is the expected one for that step only.
    $exitOk = ($code -eq 0) -or ($genArgs[0] -eq "gen-interrupt-commit" -and $code -eq -1 -and $parts[2] -like "* killed at rotation.after-staging-rename")
    $status = if ($exitOk -and $parts[1] -eq "PASS") { "PASS" } else { "FAIL" }
    if ($status -eq "FAIL") { $script:failures++ }
    $script:lines.Add("$producer`t$($build.Name)`t$($parts[0])`t$status`t$($parts[2])")
    return $out
}
for ($i = 0; $i -lt $builds.Count; $i++) {
    $p = $builds[$i]; $b1 = $builds[($i + 1) % 4]; $b2 = $builds[($i + 2) % 4]; $b3 = $builds[($i + 3) % 4]
    $dir = Join-Path $gen $p.Name
    New-Item -ItemType Directory -Force $dir | Out-Null
    $rootDir = Join-Path $dir "root"; $anchors = Join-Path $lic "test-anchors.json"
    foreach ($f in "owner.pw", "deputy.pw", "heir.pw", "deputy-temp.pw", "deputy-own.pw") { WriteSecret (Join-Path $dir $f) }
    GenStep $p.Name $p @("gen-request", $rootDir, $anchors, (Join-Path $dir "request.pnreq")) | Out-Null
    & $issuer.FullName issue --request (Join-Path $dir "request.pnreq") --key (Join-Path $lic "test.pnsk") --customer-ref crossedition-generations --out (Join-Path $dir "license.pnlic") | Out-Null
    $prov = & $issuer.FullName issue-provisioning --license (Join-Path $dir "license.pnlic") --key (Join-Path $lic "test.pnsk") --owner-username owner.synthetic --out (Join-Path $dir "owner.pnprov")
    [IO.File]::WriteAllText((Join-Path $dir "bootstrap.txt"), ($prov | Select-Object -Last 1))
    GenStep $p.Name $p @("gen-setup", $rootDir, $anchors, (Join-Path $dir "license.pnlic"), (Join-Path $dir "owner.pnprov"), (Join-Path $dir "bootstrap.txt"), (Join-Path $dir "owner.pw"), (Join-Path $dir "deputy.pw"), (Join-Path $dir "rk0.txt")) | Out-Null
    $digest = ((& (Join-Path $root $p.Path) gen-digest $rootDir $anchors owner.synthetic (Join-Path $dir "owner.pw")) | Where-Object { $_ -like "DIGEST*" }) -replace "^DIGEST	", ""
    GenStep $p.Name $b1 @("gen-rotate", $rootDir, $anchors, "owner.synthetic", (Join-Path $dir "owner.pw"), (Join-Path $dir "rk1.txt")) | Out-Null
    GenStep $p.Name $b2 @("gen-interrupt", $rootDir, $anchors, "owner.synthetic", (Join-Path $dir "owner.pw")) | Out-Null
    GenStep $p.Name $b3 @("gen-resume", $rootDir, $anchors, "owner.synthetic", (Join-Path $dir "owner.pw")) | Out-Null
    GenStep $p.Name $p @("gen-rotate", $rootDir, $anchors, "owner.synthetic", (Join-Path $dir "owner.pw"), (Join-Path $dir "rk2.txt")) | Out-Null
    GenStep $p.Name $b1 @("gen-oldkey", $rootDir, $anchors, "owner.synthetic", (Join-Path $dir "rk1.txt")) | Out-Null
    Start-Sleep -Seconds 2   # the rejected old key started the product's throttle (whole-second granularity); wait it out
    GenStep $p.Name $b2 @("gen-transfer", $rootDir, $anchors, "owner.synthetic", (Join-Path $dir "owner.pw"), (Join-Path $dir "heir.pw"), (Join-Path $dir "rk3.txt")) | Out-Null
    GenStep $p.Name $b3 @("gen-reenrol", $rootDir, $anchors, "heir.synthetic", (Join-Path $dir "heir.pw"), (Join-Path $dir "deputy-temp.pw"), (Join-Path $dir "deputy-own.pw")) | Out-Null
    foreach ($c in $builds) {
        GenStep $p.Name $c @("gen-verify", $rootDir, $anchors, "heir.synthetic", (Join-Path $dir "heir.pw"), "4", $digest) | Out-Null
    }
    # ADR-P3A-05: the ambiguous S3' state (real kill right after P6, witness removed) is detected and completed forward
    # with both recovery keys by other builds, then verified by all four. Once for a rotation, once for a transfer.
    foreach ($f in "heir2.pw", "heir3.pw", "heir4.pw") { WriteSecret (Join-Path $dir $f) }
    function RemoveWitness {
        $w = @(Get-ChildItem $rootDir -Recurse -Filter generation-witness.json -File)
        if ($w.Count -ne 1) { $script:failures++; $script:lines.Add("$($p.Name)`tscript`tGEN_UNWITNESS`tFAIL`twitness count $($w.Count)"); return }
        Remove-Item $w[0].FullName -Force
    }
    GenStep $p.Name $b1 @("gen-interrupt-commit", $rootDir, $anchors, "heir.synthetic", (Join-Path $dir "heir.pw"), (Join-Path $dir "rk4.txt")) | Out-Null
    RemoveWitness
    GenStep $p.Name $b2 @("gen-ambiguous", $rootDir, $anchors, "heir.synthetic", (Join-Path $dir "heir.pw")) | Out-Null
    GenStep $p.Name $b3 @("gen-complete", $rootDir, $anchors, (Join-Path $dir "rk3.txt"), "heir.synthetic", (Join-Path $dir "rk4.txt"), (Join-Path $dir "heir2.pw"), (Join-Path $dir "rk5.txt")) | Out-Null
    foreach ($c in $builds) {
        GenStep $p.Name $c @("gen-verify", $rootDir, $anchors, "heir.synthetic", (Join-Path $dir "heir2.pw"), "5", $digest) | Out-Null
    }
    GenStep $p.Name $b2 @("gen-interrupt-commit", $rootDir, $anchors, "heir.synthetic", (Join-Path $dir "heir2.pw"), (Join-Path $dir "rk6.txt"), (Join-Path $dir "heir3.pw"), "heir2.synthetic") | Out-Null
    RemoveWitness
    GenStep $p.Name $b3 @("gen-ambiguous", $rootDir, $anchors, "heir.synthetic", (Join-Path $dir "heir2.pw")) | Out-Null
    GenStep $p.Name $p @("gen-complete", $rootDir, $anchors, (Join-Path $dir "rk5.txt"), "heir2.synthetic", (Join-Path $dir "rk6.txt"), (Join-Path $dir "heir4.pw"), (Join-Path $dir "rk7.txt")) | Out-Null
    foreach ($c in $builds) {
        GenStep $p.Name $c @("gen-verify", $rootDir, $anchors, "heir2.synthetic", (Join-Path $dir "heir4.pw"), "6", $digest) | Out-Null
    }
    GenStep $p.Name $b1 @("gen-oldkey", $rootDir, $anchors, "heir.synthetic", (Join-Path $dir "rk5.txt")) | Out-Null
    Remove-Item (Join-Path $dir "bootstrap.txt") -Force
}

Remove-Item Env:\PARVNEGAR_SIGNING_PASSPHRASE
Remove-Item (Join-Path $lic "test.pnsk") -Force   # the ephemeral test key does not outlive the run

$tsv = Join-Path $OutDir "cross-edition-matrix.tsv"
[System.IO.File]::WriteAllLines($tsv, $lines, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Matrix: $tsv"
Write-Host "FAILED_CHECKS=$failures"
exit $failures
