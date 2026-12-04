<#
.SYNOPSIS
  Trigger-mapping tests for tools/ci/Select-CiJobs.ps1. Every relevant path class must map to the gate
  it needs; unknown paths must map to the full gate. Prints CI_MAPPING_OK or the failing cases.
#>
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "CiPolicy.ps1")

$cases = @(
    @{ Files = @("docs/phase-02/CI-STRATEGY.md"); Full = $false },
    @{ Files = @("README.md", "docs/phase-01/PHASE-01-REPORT.md"); Full = $false },
    @{ Files = @("AGENTS.md"); Full = $false },
    @{ Files = @("LICENSE"); Full = $false },
    @{ Files = @("src/ParvNegar.Security/Primitives.cs"); Full = $true },
    @{ Files = @("src/ParvNegar.App/Views/MainWindow.xaml"); Full = $true },
    @{ Files = @("src/ParvNegar.Storage/Migrations/0002_accounts_and_audit.sql"); Full = $true },
    @{ Files = @("src/ParvNegar.App/Config/school-profile.xml"); Full = $true },
    @{ Files = @("src/ParvNegar.App/Config/trust/Production.json"); Full = $true },
    @{ Files = @("tests/ParvNegar.Application.Tests/SecurityFlowTests.cs"); Full = $true },
    @{ Files = @("tools/ParvNegar.Issuer/Program.cs"); Full = $true },
    @{ Files = @("tools/ParvNegar.DevTool/Program.cs"); Full = $true },
    @{ Files = @("tools/check-repo-hygiene.ps1"); Full = $true },
    @{ Files = @("tools/compat-kit/RUN-COMPAT.cmd"); Full = $true },
    @{ Files = @("tools/ci/Select-CiJobs.ps1"); Full = $true },
    @{ Files = @(".github/workflows/ci.yml"); Full = $true },
    @{ Files = @("Directory.Packages.props"); Full = $true },
    @{ Files = @("Directory.Build.props"); Full = $true },
    @{ Files = @("src/ParvNegar.App/packages.lock.json"); Full = $true },
    @{ Files = @("global.json"); Full = $true },
    @{ Files = @("ParvNegar.sln"); Full = $true },
    @{ Files = @("build.ps1"); Full = $true },
    @{ Files = @("test.ps1"); Full = $true },
    @{ Files = @(".gitignore"); Full = $true },
    @{ Files = @(".gitattributes"); Full = $true },
    @{ Files = @("assets/publisher/OAR-NOVA-Games-Logo-White.png"); Full = $true },
    @{ Files = @("assets/brand-kit/01-App-Icon/ICO/ParvNegar-AppIcon.ico"); Full = $true },
    @{ Files = @("docs/phase-02/X.md", "src/ParvNegar.Domain/Student.cs"); Full = $true },     # mixed change
    @{ Files = @("something/new/unknown.bin"); Full = $true },                                  # unmapped -> full
    @{ Files = @("docs\phase-02\WINDOWS-PATH.md"); Full = $false },                             # backslashes
    @{ Files = @(); Full = $true },                                                             # nothing reported -> full
    @{ Files = $null; Full = $true }                                                            # unknown -> full
)

$fail = 0
foreach ($c in $cases) {
    $d = Get-CiDecision $c.Files $false
    if ($d.Full -ne $c.Full) { $fail++; Write-Host ("MAPPING FAIL: [" + ($c.Files -join ", ") + "] expected full=" + $c.Full + " got " + $d.Full) }
}
if ((Get-CiDecision @("docs/a.md") $true).Full -ne $true) { $fail++; Write-Host "MAPPING FAIL: manual full validation" }
$total = $cases.Count + 1

# ---------------------------------------------------------------------------------------------------------
# Evidence: a synthetic Git repository proves the tree rules (doc-only follow-up, stale evidence, moved base,
# post-merge equality and mismatch, records that do not match GitHub's head commit).
$utf8 = New-Object System.Text.UTF8Encoding($false)
function G { $o = $ErrorActionPreference; $ErrorActionPreference = "Continue"; try { $r = & git -c core.autocrlf=false -c user.name=ci -c user.email=ci@example.invalid -c init.defaultBranch=main @args 2>$null; return $r } finally { $ErrorActionPreference = $o } }
function Put([string]$rel, [string]$text) { $p = Join-Path (Get-Location).Path $rel; $d = Split-Path -Parent $p; if (-not (Test-Path -LiteralPath $d)) { New-Item -ItemType Directory -Path $d -Force | Out-Null }; [IO.File]::WriteAllText($p, $text, $utf8) }
function Commit([string]$msg) { G add -A | Out-Null; G commit -q -m $msg | Out-Null; return (G rev-parse HEAD) }
function Record([string]$base, [string]$head) { [pscustomobject]@{ schema = 1; tested_sha = "merge"; tested_tree = (Get-MergeTree $base $head); parents = @($base, $head) } }

$fixture = Join-Path ([IO.Path]::GetTempPath()) ("pn-ci-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $fixture | Out-Null
Push-Location $fixture
$ev = @{}
try {
    G init -q | Out-Null
    Put "src/a.cs" "class A {}"; Put "docs/x.md" "doc"; Put "README.md" "readme"
    $b1 = Commit "base"
    G checkout -q -b feature | Out-Null
    Put "src/a.cs" "class A { int x; }"
    $h1 = Commit "source change"
    Put "docs/x.md" "doc 2"
    $h2 = Commit "doc follow-up"
    Put "src/b.cs" "class B {}"
    $h3 = Commit "unqualified source after evidence"
    G checkout -q main | Out-Null
    Put "docs/x.md" "main doc"
    $b2d = Commit "main doc-only move"
    G checkout -q $b1 | Out-Null
    Put "src/c.cs" "class C {}"
    $b2s = Commit "main source move"
    G checkout -q main | Out-Null
    G reset -q --hard $b1 | Out-Null
    G merge -q --no-ff -m "merge feature" $h1 | Out-Null
    $m = G rev-parse HEAD
    Put "src/direct.cs" "class D {}"
    $mx = Commit "direct push after merge"

    $rec = Record $b1 $h1   # full gate passed on the merge of base B1 and head H1
    $ev["5 doc-only follow-up after evidence"]      = ((Test-QualificationEvidence $rec $h1 (Get-MergeTree $b1 $h2)) -eq $null)
    $ev["6 source then doc after evidence"]          = ((Test-QualificationEvidence $rec $h1 (Get-MergeTree $b1 $h3)) -ne $null)
    $ev["14 stale evidence for a changed head"]      = ((Test-QualificationEvidence $rec $h1 (Get-MergeTree $b1 $h3)) -ne $null)
    $ev["15 base moved with source change"]          = ((Test-QualificationEvidence $rec $h1 (Get-MergeTree $b2s $h1)) -ne $null)
    $ev["15b base moved with documentation only"]    = ((Test-QualificationEvidence $rec $h1 (Get-MergeTree $b2d $h1)) -eq $null)
    $ev["16 qualified merge to main"]                = ((Test-QualificationEvidence $rec $h1 (G rev-parse "$m^{tree}")) -eq $null)
    $ev["18 post-merge tree mismatch"]               = ((Test-QualificationEvidence $rec $h1 (G rev-parse "$mx^{tree}")) -ne $null)
    $ev["record not based on GitHub's head commit"]  = ((Test-QualificationEvidence $rec $h2 (Get-MergeTree $b1 $h1)) -ne $null)
    $bad = Record $b1 $h1; $bad.tested_tree = (G rev-parse "$b1^{tree}")
    $ev["record with a tree that was not tested"]     = ((Test-QualificationEvidence $bad $h1 (G rev-parse "$b1^{tree}")) -ne $null)
    $ev["unknown record format"]                     = ((Test-QualificationEvidence ([pscustomobject]@{ schema = 2 }) $h1 (Get-MergeTree $b1 $h1)) -ne $null)
    # The full-gate checkout is shallow (depth 1): the merge commit's parents must still be read.
    $shallow = Join-Path $fixture "shallow"
    G tag merge-point $m | Out-Null
    $url = ($fixture -replace '\\', '/'); if ($url.StartsWith("/")) { $url = "file://" + $url } else { $url = "file:///" + $url }
    G clone -q --depth 1 --branch merge-point $url $shallow | Out-Null
    Push-Location $shallow
    try { $sp = @(Get-CommitParents $m); $ev["parents of a merge commit in a shallow clone"] = ($sp.Count -eq 2 -and $sp[0] -eq $b1 -and $sp[1] -eq $h1) } finally { Pop-Location }
    $ev["fingerprint ignores documentation only"]    = ((Get-TreeFingerprint (Get-MergeTree $b1 $h1)) -eq (Get-TreeFingerprint (Get-MergeTree $b1 $h2))) -and ((Get-TreeFingerprint (Get-MergeTree $b1 $h1)) -ne (Get-TreeFingerprint (Get-MergeTree $b1 $h3)))
} finally { Pop-Location; Remove-Item -LiteralPath $fixture -Recurse -Force -ErrorAction SilentlyContinue }
foreach ($k in $ev.Keys) { $total++; if (-not $ev[$k]) { $fail++; Write-Host "EVIDENCE FAIL: $k" } }

# ---------------------------------------------------------------------------------------------------------
# Workflow policy simulation: event -> plan -> jobs -> ci-result. "Evidence" is the verified outcome of the
# evidence rules above (or of the GitHub API checks for a push to main).
$src = @("src/ParvNegar.Security/Primitives.cs"); $doc = @("docs/phase-02/CI-STRATEGY.md")
$scenarios = @(
    @{ N = "1 draft PR opened with source changes";            Files = $src;  Draft = $true;  Force = $false; Ev = $false; Full = "skipped";   Mode = "deferred-draft"; Pass = $false },
    @{ N = "2 draft PR updated again";                          Files = $src;  Draft = $true;  Force = $false; Ev = $false; Full = "skipped";   Mode = "deferred-draft"; Pass = $false },
    @{ N = "3 draft marked ready for review";                   Files = $src;  Draft = $false; Force = $false; Ev = $false; Full = "success";   Mode = "run";            Pass = $true },
    @{ N = "4 ready PR receives a source change";               Files = $src;  Draft = $false; Force = $false; Ev = $false; Full = "success";   Mode = "run";            Pass = $true },
    @{ N = "5 ready PR doc-only change with full evidence";     Files = $src;  Draft = $false; Force = $false; Ev = $true;  Full = "skipped";   Mode = "evidence";       Pass = $true },
    @{ N = "6 unqualified source then documentation commit";    Files = $src;  Draft = $false; Force = $false; Ev = $false; Full = "success";   Mode = "run";            Pass = $true },
    @{ N = "7 ready PR converted back to draft";                Files = $src;  Draft = $true;  Force = $false; Ev = $false; Full = "skipped";   Mode = "deferred-draft"; Pass = $false },
    @{ N = "8 manual full validation";                          Files = $doc;  Draft = $false; Force = $true;  Ev = $false; Full = "success";   Mode = "run";            Pass = $true },
    @{ N = "9 unknown changed path";                            Files = @("x/unknown.bin"); Draft = $false; Force = $false; Ev = $false; Full = "success"; Mode = "run"; Pass = $true },
    @{ N = "10 workflow or dependency change";                  Files = @(".github/workflows/ci.yml", "src/ParvNegar.App/packages.lock.json"); Draft = $false; Force = $false; Ev = $false; Full = "success"; Mode = "run"; Pass = $true },
    @{ N = "11 failed path classification";                     Files = $null; Draft = $false; Force = $false; Ev = $false; Full = "success";   Mode = "run";            Pass = $true },
    @{ N = "11b failed classification on a draft";              Files = $null; Draft = $true;  Force = $false; Ev = $false; Full = "skipped";   Mode = "deferred-draft"; Pass = $false },
    @{ N = "12 required full gate skipped";                     Files = $src;  Draft = $false; Force = $false; Ev = $false; Full = "skipped";   Mode = "run";            Pass = $false },
    @{ N = "13 required full gate cancelled";                   Files = $src;  Draft = $false; Force = $false; Ev = $false; Full = "cancelled"; Mode = "run";            Pass = $false },
    @{ N = "13b required full gate failed";                     Files = $src;  Draft = $false; Force = $false; Ev = $false; Full = "failure";   Mode = "run";            Pass = $false },
    @{ N = "14 stale qualification (evidence rejected)";        Files = $src;  Draft = $false; Force = $false; Ev = $false; Full = "success";   Mode = "run";            Pass = $true },
    @{ N = "15 base branch changed (evidence rejected)";        Files = $src;  Draft = $false; Force = $false; Ev = $false; Full = "success";   Mode = "run";            Pass = $true },
    @{ N = "16 qualified PR merged to main";                    Files = $src;  Draft = $false; Force = $false; Ev = $true;  Full = "skipped";   Mode = "evidence";       Pass = $true },
    @{ N = "17 unexpected direct push to main";                 Files = $src;  Draft = $false; Force = $false; Ev = $false; Full = "success";   Mode = "run";            Pass = $true },
    @{ N = "18 post-merge tree mismatch";                       Files = $src;  Draft = $false; Force = $false; Ev = $false; Full = "success";   Mode = "run";            Pass = $true },
    @{ N = "D documentation-only PR";                           Files = $doc;  Draft = $false; Force = $false; Ev = $false; Full = "skipped";   Mode = "not-required";   Pass = $true },
    @{ N = "D2 documentation-only draft PR";                    Files = $doc;  Draft = $true;  Force = $false; Ev = $false; Full = "skipped";   Mode = "not-required";   Pass = $true }
)
Write-Host ("{0,-50} {1,-15} {2,-28} {3}" -f "scenario", "mode", "jobs", "ci-result")
foreach ($s in $scenarios) {
    $total++
    $required = (Get-CiDecision $s.Files $s.Force).Full
    $mode = Get-QualificationPlan $required $s.Force $s.Draft $s.Ev
    $agg = Get-CiAggregate "success" $mode $s.Full
    $jobs = "quick, " + $(if ($mode -eq "run") { "full-gate, " } else { "" }) + "ci-result"
    Write-Host ("{0,-50} {1,-15} {2,-28} {3}" -f $s.N, $mode, $jobs, $agg.State)
    if ($mode -ne $s.Mode -or $agg.Pass -ne $s.Pass) { $fail++; Write-Host ("POLICY FAIL: " + $s.N + " got mode=" + $mode + " pass=" + $agg.Pass) }
}
foreach ($q in @("failure", "cancelled", "skipped", "")) {
    $total++
    if ((Get-CiAggregate $q "not-required" "skipped").Pass) { $fail++; Write-Host "POLICY FAIL: quick=$q must fail ci-result" }
}
$total++; if ((Get-CiAggregate "success" "" "skipped").Pass) { $fail++; Write-Host "POLICY FAIL: missing classification must fail ci-result" }
$total++; if ((Get-CiAggregate "success" "not-required" "success").Pass) { $fail++; Write-Host "POLICY FAIL: inconsistent full gate must fail ci-result" }

# ---------------------------------------------------------------------------------------------------------
# Static workflow policy (.github/workflows/ci.yml as text; GitHub validates the YAML itself on every run).
$wfPath = Join-Path $PSScriptRoot (Join-Path ".." (Join-Path ".." (Join-Path ".github" (Join-Path "workflows" "ci.yml"))))
$wf = [IO.File]::ReadAllText((Resolve-Path $wfPath))
$jobsText = $wf.Substring([regex]::Match($wf, '(?m)^jobs:').Index)
$rules = [ordered]@{
    "pull_request event types"           = ($wf -match 'types:\s*\[opened, synchronize, reopened, ready_for_review, converted_to_draft\]')
    "manual run with exact-commit input" = ($wf -match 'workflow_dispatch:' -and $wf -match 'expected_sha:')
    "push to main covered"               = ($wf -match '(?s)push:\s*\r?\n\s*branches:\s*\[main\]')
    "no path filters"                    = ($wf -notmatch '(?m)^\s*paths(-ignore)?:')
    "no scheduled runs"                  = ($wf -notmatch '(?m)^\s*schedule:')
    "read-only token"                    = ($wf -notmatch '(?m)^\s*[a-z-]+:\s*write\s*$')
    "every job has a timeout"            = (([regex]::Matches($jobsText, '(?m)^  [a-z-]+:\s*$')).Count -eq ([regex]::Matches($jobsText, '(?m)^    timeout-minutes:')).Count -and ([regex]::Matches($jobsText, '(?m)^  [a-z-]+:\s*$')).Count -eq 3)
    "standard runners only"              = (@([regex]::Matches($wf, 'runs-on:\s*(\S+)') | Where-Object { $_.Groups[1].Value -notin @("ubuntu-latest", "windows-latest") }).Count -eq 0)
    "ci-result always runs"              = ($wf -match '(?s)ci-result:.*?needs:\s*\[quick, full-gate\].*?if:\s*always\(\)')
    "full gate only for mode run"        = ($wf -match "if:\s*needs\.quick\.outputs\.mode == 'run'")
    "PR head ref only through env"       = (@([regex]::Matches($wf, '(?m)^.*github\.(event\.pull_request\.head\.ref|head_ref).*$') | Where-Object { $_.Value -notmatch '^\s+PR_HEAD_REF:' }).Count -eq 0)
    "superseded PR runs cancelled"       = ($wf -match "cancel-in-progress:\s*\$\{\{\s*github\.event_name == 'pull_request'\s*\}\}")
}
foreach ($k in $rules.Keys) { $total++; if (-not $rules[$k]) { $fail++; Write-Host "WORKFLOW POLICY FAIL: $k" } }

if ($fail -eq 0) { Write-Host ("CI_MAPPING_OK cases=" + $total); exit 0 }
Write-Host "CI_MAPPING_FAILURES=$fail"
exit 1
