<#
.SYNOPSIS
  Phase 3B upgrade and downgrade qualification with a REAL Phase 3A build (ParvNegar.DevTool compiled from the
  reviewed Phase 3A closure commit in a git worktree under artifacts\phase3a-src):
    A. A populated, rotated Phase 3A installation (schema 3, generation 2) is opened by Phase 3B: the schema 4
       migration runs, every Phase 3A student row is unchanged and the audit stays intact. The Phase 3A build then
       refuses the schema 4 installation with every file byte-identical. Phase 3B rotates the upgraded installation.
    B. The ambiguous S3' state left by a Phase 3A rotation killed right after P6 (schema 3 on both sides) is detected
       and completed forward by Phase 3B with both recovery keys, without migrating either generation first.
  Synthetic installations and a test signing key created for this run only; one combination per run.
#>
param(
    [string]$Phase3ACommit = "a6a12bb12fc92c3990a5f1d23716f7a4a9f64b03",
    [string]$Configuration = "Release",
    [string]$Tfm = "net10.0-windows",
    [string]$Rid = "win-x64",
    [string]$OutDir = (Join-Path $PSScriptRoot "..\artifacts\upgrade")
)
$ErrorActionPreference = "Stop"
$root = Resolve-Path (Join-Path $PSScriptRoot "..")
$src = Join-Path $root "artifacts\phase3a-src"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"; $env:DOTNET_NOLOGO = "1"
if (-not (Test-Path (Join-Path $src ".git"))) {
    $ErrorActionPreference = "Continue"
    & git -C $root worktree add --detach $src $Phase3ACommit 2>&1 | Out-Null
    $ErrorActionPreference = "Stop"
}
$head = (& git -C $src rev-parse HEAD).Trim()
if ($head -ne $Phase3ACommit) { throw "phase 3A worktree is at $head, expected $Phase3ACommit" }

$ErrorActionPreference = "Continue"
$b = & dotnet build (Join-Path $src "tools\ParvNegar.DevTool\ParvNegar.DevTool.csproj") -c $Configuration -f $Tfm -r $Rid 2>&1 | Out-String
$ErrorActionPreference = "Stop"
$old = Join-Path $src "tools\ParvNegar.DevTool\bin\$Configuration\$Tfm\$Rid\ParvNegar.DevTool.exe"
$new = Join-Path $root "tools\ParvNegar.DevTool\bin\$Configuration\$Tfm\$Rid\ParvNegar.DevTool.exe"
if (-not (Test-Path $old)) { Write-Host $b; throw "Phase 3A DevTool build failed" }
if (-not (Test-Path $new)) { throw "Missing Phase 3B DevTool build (run build.ps1 first)" }
$issuer = Get-ChildItem (Join-Path $root "tools\ParvNegar.Issuer\bin\$Configuration") -Recurse -Filter ParvNegar.Issuer.exe | Select-Object -First 1
if (-not $issuer) { throw "Missing issuer build" }

$OutDir = [IO.Path]::GetFullPath($OutDir)
if (Test-Path $OutDir) { Remove-Item -Recurse -Force $OutDir }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$lines = New-Object System.Collections.Generic.List[string]
$failures = 0
$env:PARVNEGAR_EXPECTED_ARCH = $Rid.Substring(4)

$env:PARVNEGAR_SIGNING_PASSPHRASE = [Convert]::ToBase64String((1..32 | ForEach-Object { [byte](Get-Random -Maximum 256) }))
& $issuer.FullName keygen --kid pn-test-upgrade --environment test --out (Join-Path $OutDir "test.pnsk") --trust-out (Join-Path $OutDir "test-anchors.json") | Out-Null
if ($LASTEXITCODE -ne 0) { throw "keygen failed" }
$anchors = Join-Path $OutDir "test-anchors.json"
function SyntheticSecret { "synthetic " + (([guid]::NewGuid().ToString("N")) + ([guid]::NewGuid().ToString("N"))).Substring(0, 40) }
function WriteSecret([string]$file) { [IO.File]::WriteAllText($file, (SyntheticSecret), (New-Object System.Text.UTF8Encoding($false))) }
function Step([string]$scenario, [string]$who, [string]$exe, [string[]]$genArgs, [string]$expect = "PASS") {
    $out = & $exe @genArgs
    $code = $LASTEXITCODE
    $line = ($out | Where-Object { $_ -like "GEN_*" } | Select-Object -Last 1)
    if (-not $line) { $line = "GEN_UNKNOWN`tFAIL`texit=$code " + (($out | Select-Object -Last 1) -replace "`t", " ") }
    $parts = $line -split "`t", 3
    $killed = $genArgs[0] -eq "gen-interrupt-commit" -and $code -eq -1 -and $parts[2] -like "* killed at rotation.after-staging-rename"
    $ok = if ($expect -eq "PASS") { ($code -eq 0 -or $killed) -and $parts[1] -eq "PASS" } else { $code -ne 0 -and $parts[1] -eq "FAIL" }
    if (-not $ok) { $script:failures++ }
    $script:lines.Add("$scenario`t$who`t$($parts[0])`texpect=$expect`t$(if ($ok) { 'PASS' } else { 'FAIL' })`t$($parts[2])")
    return $out
}
# Protected files as in Phase2DowngradeTests: everything except the pre-unlock throttle and journal (a refused sign-in
# records itself there by design), the lock file and SQLite sidecars.
function FileHashes([string]$dir) {
    Get-ChildItem $dir -Recurse -File | Where-Object { $_.Name -notin @("data-root.lock", "throttle.pnth", "journal.pnj") -and $_.Name -notlike "*-wal" -and $_.Name -notlike "*-shm" } | Sort-Object FullName |
        ForEach-Object { $_.FullName.Substring($dir.Length) + "=" + (Get-FileHash $_.FullName -Algorithm SHA256).Hash }
}
function NewInstallation([string]$dir, [string]$scenario) {
    New-Item -ItemType Directory -Force $dir | Out-Null
    foreach ($f in "owner.pw", "deputy.pw", "owner2.pw") { WriteSecret (Join-Path $dir $f) }
    $rootDir = Join-Path $dir "root"
    Step $scenario "phase3a" $old @("gen-request", $rootDir, $anchors, (Join-Path $dir "request.pnreq")) | Out-Null
    & $issuer.FullName issue --request (Join-Path $dir "request.pnreq") --key (Join-Path $OutDir "test.pnsk") --customer-ref upgrade-test --out (Join-Path $dir "license.pnlic") | Out-Null
    $prov = & $issuer.FullName issue-provisioning --license (Join-Path $dir "license.pnlic") --key (Join-Path $OutDir "test.pnsk") --owner-username owner.synthetic --out (Join-Path $dir "owner.pnprov")
    [IO.File]::WriteAllText((Join-Path $dir "bootstrap.txt"), ($prov | Select-Object -Last 1))
    Step $scenario "phase3a" $old @("gen-setup", $rootDir, $anchors, (Join-Path $dir "license.pnlic"), (Join-Path $dir "owner.pnprov"), (Join-Path $dir "bootstrap.txt"), (Join-Path $dir "owner.pw"), (Join-Path $dir "deputy.pw"), (Join-Path $dir "rk0.txt")) | Out-Null
    return $rootDir
}
function LegacyDigest([string]$exe, [string]$rootDir, [string]$pw) {
    ((& $exe gen-digest $rootDir $anchors owner.synthetic $pw) | Where-Object { $_ -like "DIGEST*" }) -replace "^DIGEST`t", ""
}

# A. populated rotated Phase 3A installation -> Phase 3B migration; Phase 3A refuses schema 4 byte-identically.
$dirA = Join-Path $OutDir "populated"
$rootA = NewInstallation $dirA "A"
Step "A" "phase3a" $old @("gen-rotate", $rootA, $anchors, "owner.synthetic", (Join-Path $dirA "owner.pw"), (Join-Path $dirA "rk1.txt")) | Out-Null
$digestA = LegacyDigest $old $rootA (Join-Path $dirA "owner.pw")
if (-not $digestA) { $failures++; $lines.Add("A`tphase3a`tGEN_DIGEST`texpect=PASS`tFAIL`tno digest") }
Step "A" "phase3b" $new @("gen-legacy-digest", $rootA, $anchors, "owner.synthetic", (Join-Path $dirA "owner.pw"), $digestA) | Out-Null
$before = FileHashes $rootA
Step "A" "phase3a" $old @("gen-digest", $rootA, $anchors, "owner.synthetic", (Join-Path $dirA "owner.pw")) "FAIL" | Out-Null
Step "A" "phase3a" $old @("gen-rotate", $rootA, $anchors, "owner.synthetic", (Join-Path $dirA "owner.pw"), (Join-Path $dirA "rk-old.txt")) "FAIL" | Out-Null
$after = FileHashes $rootA
$same = (Compare-Object $before $after) -eq $null
if (-not $same) { $failures++ }
$changed = @(Compare-Object $before $after | ForEach-Object { ($_.InputObject -split "=")[0] } | Sort-Object -Unique)
$lines.Add("A`tphase3a`tFILES_UNCHANGED_AFTER_REFUSAL`texpect=PASS`t$(if ($same) { 'PASS' } else { 'FAIL' })`tfiles=$($before.Count) changed=$($changed -join ',')")
Step "A" "phase3b" $new @("gen-rotate", $rootA, $anchors, "owner.synthetic", (Join-Path $dirA "owner.pw"), (Join-Path $dirA "rk2.txt")) | Out-Null
Step "A" "phase3b" $new @("gen-legacy-digest", $rootA, $anchors, "owner.synthetic", (Join-Path $dirA "owner.pw"), $digestA) | Out-Null

# B. ambiguous S3' left by Phase 3A (schema 3 on both sides) completed forward by Phase 3B.
$dirB = Join-Path $OutDir "ambiguous"
$rootB = NewInstallation $dirB "B"
$digestB = LegacyDigest $old $rootB (Join-Path $dirB "owner.pw")
Step "B" "phase3a" $old @("gen-interrupt-commit", $rootB, $anchors, "owner.synthetic", (Join-Path $dirB "owner.pw"), (Join-Path $dirB "rk1.txt")) | Out-Null
$w = @(Get-ChildItem $rootB -Recurse -Filter generation-witness.json -File)
if ($w.Count -ne 1) { $failures++; $lines.Add("B`tscript`tGEN_UNWITNESS`texpect=PASS`tFAIL`twitness count $($w.Count)") } else { Remove-Item $w[0].FullName -Force }
Step "B" "phase3b" $new @("gen-ambiguous", $rootB, $anchors, "owner.synthetic", (Join-Path $dirB "owner.pw")) | Out-Null
Step "B" "phase3b" $new @("gen-complete", $rootB, $anchors, (Join-Path $dirB "rk0.txt"), "owner.synthetic", (Join-Path $dirB "rk1.txt"), (Join-Path $dirB "owner2.pw"), (Join-Path $dirB "rk2.txt")) | Out-Null
Step "B" "phase3b" $new @("gen-legacy-digest", $rootB, $anchors, "owner.synthetic", (Join-Path $dirB "owner2.pw"), $digestB) | Out-Null

Remove-Item Env:\PARVNEGAR_EXPECTED_ARCH, Env:\PARVNEGAR_SIGNING_PASSPHRASE -ErrorAction SilentlyContinue
# Synthetic secrets of this run are deleted; the matrix keeps no secret.
Get-ChildItem $OutDir -Recurse -File | Where-Object { $_.Extension -in ".pw", ".txt", ".pnsk" -and $_.Name -ne "upgrade-matrix.tsv" } | Remove-Item -Force
$lines.Insert(0, "scenario`tbuild`tstep`texpected`tstatus`tdetail")
[IO.File]::WriteAllLines((Join-Path $OutDir "upgrade-matrix.tsv"), $lines, (New-Object System.Text.UTF8Encoding($false)))
$lines | ForEach-Object { Write-Host $_ }
Write-Host "PHASE3A_COMMIT=$Phase3ACommit $Tfm $Rid"
Write-Host "UPGRADE_FAILED_CHECKS=$failures"
exit $failures
