<#
.SYNOPSIS
  Regression tests for tools/check-repo-hygiene.ps1 and tools/check-issuer-isolation.ps1
  (docs/phase-02/CI-STRATEGY.md §3). Runs the real gate scripts against a synthetic Git repository in a
  temporary folder: one clean baseline, then one planted problem per case. Every case must be detected with
  the expected message, and the clean baseline must pass. The same file runs on Windows PowerShell 5.1
  (local, full gate) and PowerShell 7 on Linux (quick gate), so both platforms prove the same detection.
  Sensitive markers are assembled at run time, so this file itself never contains them.
  Prints HYGIENE_GATE_TESTS_OK cases=<n> or the failing cases.
#>
$ErrorActionPreference = "Stop"
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$shell = (Get-Process -Id $PID).Path
$utf8 = New-Object System.Text.UTF8Encoding($false)

# Git writes notices to stderr; Windows PowerShell 5.1 would turn them into terminating errors under "Stop".
function Invoke-Git {
    $old = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try { & git -c core.autocrlf=false -c core.safecrlf=false -c init.defaultBranch=main @args 2>&1 | Out-Null } finally { $ErrorActionPreference = $old }
}

function Write-Text([string]$root, [string]$rel, [string]$text) {
    $p = Join-Path $root $rel
    $d = Split-Path -Parent $p
    if (-not (Test-Path -LiteralPath $d)) { New-Item -ItemType Directory -Path $d -Force | Out-Null }
    [IO.File]::WriteAllText($p, $text, $utf8)
}

function New-Fixture {
    $root = Join-Path ([IO.Path]::GetTempPath()) ("pn-gates-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path (Join-Path $root "tools") -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $repoRoot (Join-Path "tools" "check-repo-hygiene.ps1")) -Destination (Join-Path $root "tools")
    Copy-Item -LiteralPath (Join-Path $repoRoot (Join-Path "tools" "check-issuer-isolation.ps1")) -Destination (Join-Path $root "tools")
    Write-Text $root "src/ParvNegar.App/Config/trust/Production.json" '{"environment":"production","format":"PARVNEGAR-TRUST-ANCHORS-V1","keys":[]}'
    Write-Text $root "src/ParvNegar.App/Config/trust/Development.json" '{"environment":"development","format":"PARVNEGAR-TRUST-ANCHORS-V1","keys":[{"kid":"pn-dev-2026-01"}]}'
    Write-Text $root "src/ParvNegar.App/ParvNegar.App.csproj" '<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><ProjectReference Include="..\ParvNegar.Licensing\ParvNegar.Licensing.csproj" /></ItemGroup></Project>'
    Write-Text $root "src/ParvNegar.Licensing/Verify.cs" 'namespace X { class Verify { bool Ok() => true; } }'
    Write-Text $root "tests/T.cs" 'class T { string id = Fixtures.InvalidCheckDigitNationalId; }'
    Write-Text $root "docs/readme.md" 'synthetic'
    Push-Location $root
    try {
        Invoke-Git init -q
        Invoke-Git add -A
    } finally { Pop-Location }
    return $root
}

function Invoke-Gate([string]$root, [string]$script) {
    $out = & $shell -NoProfile -File (Join-Path $root (Join-Path "tools" $script)) 2>&1 | Out-String
    return [pscustomobject]@{ Code = $LASTEXITCODE; Text = $out }
}

# Markers assembled at run time.
$pkBlock = "-----BEGIN " + "PRIVATE KEY-----`nAAAA`n-----END " + "PRIVATE KEY-----"
$ecBlock = "-----BEGIN EC " + "PRIVATE KEY-----"
$signingFormat = '"format":"PARVNEGAR-' + 'SIGNING-KEY-V1"'
$personal = "Down" + "loads"
$pwLiteral = 'pass' + 'word = "' + 'abcdef12345' + '"'
$idLike = ("12" + "345" + "678" + "91")
$signApi = "ECKeyPair" + "Generator"

# Each case: gate, files to plant (relative path => content), expected exit, expected message fragment.
$cases = @(
    @{ Name = "clean baseline (hygiene)"; Gate = "check-repo-hygiene.ps1"; Plant = @{}; Exit = 0; Expect = "HYGIENE_OK" },
    @{ Name = "clean baseline (isolation)"; Gate = "check-issuer-isolation.ps1"; Plant = @{}; Exit = 0; Expect = "ISOLATION_OK" },
    @{ Name = "database file"; Gate = "check-repo-hygiene.ps1"; Plant = @{ "data/school.db" = "x" }; Exit = 1; Expect = "forbidden file type: data/school.db" },
    @{ Name = "upper-case extension"; Gate = "check-repo-hygiene.ps1"; Plant = @{ "data/EXPORT.XLSX" = "x" }; Exit = 1; Expect = "forbidden file type: data/EXPORT.XLSX" },
    @{ Name = "nested backup"; Gate = "check-repo-hygiene.ps1"; Plant = @{ "a/b/c/backup.pnbk" = "x" }; Exit = 1; Expect = "forbidden file type: a/b/c/backup.pnbk" },
    @{ Name = "archive"; Gate = "check-repo-hygiene.ps1"; Plant = @{ "incoming/source.rar" = "x" }; Exit = 1; Expect = "forbidden file type: incoming/source.rar" },
    @{ Name = "Word document"; Gate = "check-repo-hygiene.ps1"; Plant = @{ "samples/report.docx" = "x" }; Exit = 1; Expect = "forbidden file type: samples/report.docx" },
    @{ Name = "env file"; Gate = "check-repo-hygiene.ps1"; Plant = @{ "config/prod.env" = "x" }; Exit = 1; Expect = "forbidden file type: config/prod.env" },
    @{ Name = "secret directory"; Gate = "check-repo-hygiene.ps1"; Plant = @{ "x/secrets/token.txt" = "x" }; Exit = 1; Expect = "secret directory: x/secrets/token.txt" },
    @{ Name = "private key block in source"; Gate = "check-repo-hygiene.ps1"; Plant = @{ "src/K.cs" = $pkBlock }; Exit = 1; Expect = "private key material: src/K.cs" },
    @{ Name = "password literal in product source"; Gate = "check-repo-hygiene.ps1"; Plant = @{ "src/P.cs" = $pwLiteral }; Exit = 1; Expect = "hard-coded password-like literal: src/P.cs" },
    @{ Name = "national-ID-like number in tests"; Gate = "check-repo-hygiene.ps1"; Plant = @{ "tests/N.cs" = ("var n = " + $idLike + ";") }; Exit = 1; Expect = "national-ID-like number in tests/N.cs" },
    @{ Name = "personal folder reference"; Gate = "check-repo-hygiene.ps1"; Plant = @{ "src/Path.cs" = ("C:\\Users\\x\\" + $personal + "\\a") }; Exit = 1; Expect = "reference to a personal folder" },
    @{ Name = "untracked forbidden file"; Gate = "check-repo-hygiene.ps1"; Plant = @{ "loose.sqlite" = "x" }; Exit = 1; Expect = "forbidden file type: loose.sqlite"; Untracked = $true },
    @{ Name = "non-ASCII key file name"; Gate = "check-issuer-isolation.ps1"; Plant = @{ ("keys/" + [char]0x06A9 + "lid.pem") = "x" }; Exit = 1; Expect = "key-like file tracked by Git" },
    @{ Name = "tracked signing key"; Gate = "check-issuer-isolation.ps1"; Plant = @{ "keys/dev.pnsk" = "x" }; Exit = 1; Expect = "key-like file tracked by Git: keys/dev.pnsk" },
    @{ Name = "EC private key block"; Gate = "check-issuer-isolation.ps1"; Plant = @{ "src/E.txt" = $ecBlock }; Exit = 1; Expect = "private key material in tracked file: src/E.txt" },
    @{ Name = "signing key format"; Gate = "check-issuer-isolation.ps1"; Plant = @{ "src/F.json" = $signingFormat }; Exit = 1; Expect = "private key material in tracked file: src/F.json" },
    @{ Name = "signing key format, spaced JSON"; Gate = "check-issuer-isolation.ps1"; Plant = @{ "tools/k.json" = $signingFormat.Replace('":"', '" : "') }; Exit = 1; Expect = "private key material in tracked file: tools/k.json" },
    @{ Name = "issuer project reference"; Gate = "check-issuer-isolation.ps1"; Plant = @{ "src/ParvNegar.Bad/ParvNegar.Bad.csproj" = '<ProjectReference Include="..\..\tools\ParvNegar.Issuer\ParvNegar.Issuer.csproj" />' }; Exit = 1; Expect = "customer project references the issuer" },
    @{ Name = "issuer reference, upper-case extension"; Gate = "check-issuer-isolation.ps1"; Plant = @{ "src/ParvNegar.Bad/Bad.CSPROJ" = '<ProjectReference Include="ParvNegar.Issuer.csproj" />' }; Exit = 1; Expect = "customer project references the issuer" },
    @{ Name = "signing code"; Gate = "check-issuer-isolation.ps1"; Plant = @{ "src/ParvNegar.Licensing/Sign.cs" = ("var g = new " + $signApi + "();") }; Exit = 1; Expect = "signing or private-key code in customer source" },
    @{ Name = "signing code, upper-case extension"; Gate = "check-issuer-isolation.ps1"; Plant = @{ "src/ParvNegar.Licensing/Sign.CS" = ("var g = new " + $signApi + "();") }; Exit = 1; Expect = "signing or private-key code in customer source" },
    @{ Name = "signing code, dot file"; Gate = "check-issuer-isolation.ps1"; Plant = @{ "src/ParvNegar.Licensing/.hidden.cs" = ("var g = new " + $signApi + "();") }; Exit = 1; Expect = "signing or private-key code in customer source" },
    @{ Name = "issuer in build output"; Gate = "check-issuer-isolation.ps1"; Plant = @{ "src/ParvNegar.App/bin/Release/ParvNegar.Issuer.dll" = "x" }; Exit = 1; Expect = "issuer or signing key in customer output"; Untracked = $true },
    @{ Name = "signing key in compat kit"; Gate = "check-issuer-isolation.ps1"; Plant = @{ "artifacts/compat-kit/x/dev.PNSK" = "x" }; Exit = 1; Expect = "issuer or signing key in customer output"; Untracked = $true },
    @{ Name = "development key in production anchors"; Gate = "check-issuer-isolation.ps1"; Plant = @{ "src/ParvNegar.App/Config/trust/Production.json" = '{"environment":"production","keys":[{"kid":"pn-dev-2026-01"}]}' }; Exit = 1; Expect = "Production trust anchors contain a non-production key" },
    @{ Name = "production key in development anchors"; Gate = "check-issuer-isolation.ps1"; Plant = @{ "src/ParvNegar.App/Config/trust/Development.json" = '{"environment":"development","keys":[{"kid":"pn-prod-2027-01"}]}' }; Exit = 1; Expect = "Development trust anchors contain a production key" }
)

$fail = 0
foreach ($c in $cases) {
    $root = New-Fixture
    try {
        foreach ($k in $c.Plant.Keys) { Write-Text $root $k $c.Plant[$k] }
        if (-not $c.Untracked) { Push-Location $root; try { Invoke-Git add -A } finally { Pop-Location } }
        $r = Invoke-Gate $root $c.Gate
        $ok = ($r.Code -eq $c.Exit) -and ($r.Text -like ("*" + $c.Expect + "*"))
        if (-not $ok) { $fail++; Write-Host ("GATE TEST FAIL: " + $c.Name + " (exit " + $r.Code + ", expected " + $c.Exit + ")`n" + $r.Text) }
    } finally { Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($fail -eq 0) { Write-Host ("HYGIENE_GATE_TESTS_OK cases=" + $cases.Count + " shell=" + $PSVersionTable.PSEdition + "/" + $PSVersionTable.PSVersion); exit 0 }
Write-Host "HYGIENE_GATE_TEST_FAILURES=$fail"
exit 1
