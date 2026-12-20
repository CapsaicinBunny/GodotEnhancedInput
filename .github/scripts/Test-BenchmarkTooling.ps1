# Positive and negative controls for the benchmark tooling: the compatibility check between a stored measurement and
# this run (benchmark-compatibility.sh), the report (New-BenchmarkReport.ps1) on complete, partial, missing and
# malformed inputs, the comparison direction it states, the fixture copy into an older checkout
# (benchmark-fixtures.sh) and the release run's fixture summary (release-fixture-summary.sh). Every file is temporary
# and every input is mocked (testdata/benchmark-runs holds one real Linux measurement); nothing calls the GitHub API.
#   pwsh .github/scripts/Test-BenchmarkTooling.ps1
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$compare = Join-Path $repo 'GodotEnhancedInput.Tests/Harness/Compare-RuntimeBenchmarks.ps1'
$report = Join-Path $repo 'GodotEnhancedInput.Tests/Harness/New-BenchmarkReport.ps1'
$sample = Join-Path $PSScriptRoot 'testdata/benchmark-runs'
$root = Join-Path ([IO.Path]::GetTempPath()) ("gei-bench-tooling-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path $root | Out-Null
$checks = 0
function Check([string] $name, [bool] $ok) {
    if (!$ok) { throw "Check failed: $name" }
    $script:checks++
    Write-Output "ok: $name"
}
function MustFail([string] $name, [scriptblock] $block) {
    $failed = $false
    try { & $block *> $null } catch { $failed = $true }
    Check "rejected: $name" $failed
}
function Invoke-Sh([string] $script, [string[]] $arguments) {
    $out = & bash (Join-Path $PSScriptRoot $script) @arguments 2>&1
    return @{ Code = $LASTEXITCODE; Out = ($out -join "`n") }
}

$measuredKeys = [ordered]@{
    schema = '2'; configuration = 'Debug-Optimize'; engine = '4.8.0'; os = 'Linux'; arch = 'X64'; cpu = 'Test CPU'; cores = '4'
    dotnet = '10.0.405'; 'godot-sdk' = '4.8.0'; fixtures = 'aaaa'
}
function Write-Measured([string] $file, [hashtable] $extra, [string[]] $drop) {
    $lines = foreach ($k in $measuredKeys.Keys) { if ($drop -notcontains $k) { "$k=$(if ($extra -and $extra.ContainsKey($k)) { $extra[$k] } else { $measuredKeys[$k] })" } }
    New-Item -ItemType Directory -Force -Path (Split-Path $file) | Out-Null
    $lines | Set-Content -LiteralPath $file -Encoding utf8
}

try {
    # ---- Compatibility: every key that makes a stored measurement not comparable ----------------------------------
    $here = Join-Path $root 'compat/here.txt'; $stored = Join-Path $root 'compat/stored.txt'
    Write-Measured $here
    Write-Measured $stored
    $r = Invoke-Sh 'benchmark-compatibility.sh' @($stored, $here)
    Check 'identical environments compare' ($r.Code -eq 0 -and !$r.Out.Trim())
    $differences = @{
        schema = '1'; configuration = 'Debug'; engine = '4.9.0'; os = 'Windows'; arch = 'ARM64'; cpu = 'Other CPU'; cores = '8'
        dotnet = '10.0.100'; 'godot-sdk' = '4.8.1'; fixtures = 'bbbb'
    }
    foreach ($key in $differences.Keys) {
        Write-Measured $stored @{ $key = $differences[$key] }
        $r = Invoke-Sh 'benchmark-compatibility.sh' @($stored, $here)
        $lines = @($r.Out -split "`n" | Where-Object { $_ })
        Check "a different $key is not comparable" ($lines.Count -eq 1 -and $lines[0] -like "${key}: $($differences[$key]) != *")
        Write-Measured $stored -drop $key
        $r = Invoke-Sh 'benchmark-compatibility.sh' @($stored, $here)
        Check "a stored measurement without $key is not comparable" ($r.Out -like "${key}: (none) != *")
    }

    # ---- Report layouts ---------------------------------------------------------------------------------------------
    # One platform folder as runtime-benchmarks.yml arranges it. $Baselines: name -> @{ Info = baseline.txt lines;
    # Scale = factor applied to the stored run's times (2: the stored side took twice as long) }.
    function New-Platform([string] $dir, [hashtable] $Baselines, [string] $Ref = 'v1.0.0-alpha.5', [switch] $NoCandidate, [string] $BreakLine) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        'os=Linux', 'arch=X64', 'cpu=Test CPU', 'cores=4', 'dotnet=10.0.405' | Set-Content (Join-Path $dir 'machine.txt')
        "sha=1111111111111111111111111111111111111111", "ref=$Ref", 'suite=fast', 'schema=2' | Set-Content (Join-Path $dir 'measured.txt')
        if (!$NoCandidate) {
            foreach ($mode in @(@{ Sub = ''; From = 'shared'; Iso = $false }, @{ Sub = 'isolated-latency'; From = 'isolated-latency'; Iso = $true })) {
                $c = Join-Path (Join-Path $dir 'candidate') $mode.Sub
                New-Item -ItemType Directory -Force -Path $c | Out-Null
                Copy-Item (Join-Path $sample "$($mode.From)/candidate-*.txt") $c
                if ($BreakLine) { Add-Content (Join-Path $c 'candidate-1-Numeric_Steady.txt') $BreakLine }
                "none`n1111111" | Set-Content (Join-Path $c 'environment.txt')
                try { & $compare -Directory $c -CandidateOnly -IsolatedLatency:$mode.Iso | Out-Null } catch { }
            }
        }
        foreach ($name in $Baselines.Keys) {
            $b = $Baselines[$name]
            $vs = Join-Path $dir "vs-$name"
            New-Item -ItemType Directory -Force -Path $vs | Out-Null
            $b.Info | Set-Content (Join-Path $vs 'baseline.txt')
            if (!$b.Scale -or $NoCandidate) { continue }
            New-Item -ItemType Directory -Force -Path (Join-Path $vs 'stored') | Out-Null
            'sha=2222222222222222222222222222222222222222', 'date=2026-12-20T00:00:00Z' | Set-Content (Join-Path $vs 'stored/measured.txt')
            foreach ($mode in @(@{ Sub = ''; From = 'shared'; Iso = $false }, @{ Sub = 'isolated-latency'; From = 'isolated-latency'; Iso = $true })) {
                $t = Join-Path $vs $mode.Sub
                New-Item -ItemType Directory -Force -Path $t | Out-Null
                foreach ($f in Get-ChildItem (Join-Path $sample $mode.From) -Filter 'candidate-*.txt') {
                    Copy-Item $f.FullName (Join-Path $t $f.Name)
                    $scaled = foreach ($line in Get-Content $f.FullName) {
                        [regex]::Replace($line, '\d+\.\d+', { param($m) ([double]$m.Value * $b.Scale).ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) })
                    }
                    $scaled | Set-Content (Join-Path $t ($f.Name -replace '^candidate-', 'baseline-'))
                }
                "2222222`n1111111" | Set-Content (Join-Path $t 'environment.txt')
                & $compare -Directory $t -IsolatedLatency:$mode.Iso | Out-Null
            }
        }
    }
    function Invoke-Report([string] $name, [string[]] $platforms = @('Linux')) {
        $dir = Join-Path $root "report-$name"
        & $report -Root (Join-Path $dir 'raw') -Html (Join-Path $dir 'report.html') -Summary (Join-Path $dir 'summary.md') -ExpectedPlatforms $platforms -RepoUrl 'https://github.com/o/r' | Out-Null
        return @{ Md = Get-Content -Raw (Join-Path $dir 'summary.md'); Html = Get-Content -Raw (Join-Path $dir 'report.html') }
    }
    $mainInfo = { param($extra) @('name=main', 'ref=main', 'sha=2222222222222222222222222222222222222222', 'run=42', 'exact=true') + $extra }

    # Nothing to compare: the measured revision's own results, both runs of every metric.
    New-Platform (Join-Path $root 'report-own/raw/benchmark-raw-ubuntu-latest') @{
        main = @{ Info = @('name=main', 'ref=main', 'sha=1111111111111111111111111111111111111111', 'skipped=the measured revision is the same code as main') }
    }
    $out = Invoke-Report 'own'
    Check 'no comparison: says why' ($out.Md -match 'Not compared with main: the measured revision is the same code as main')
    Check 'no comparison: shows its own medians, both runs' ($out.Md -match '\| numeric steady \| [\d.,]+ / [\d.,]+ \|')
    Check 'no comparison: allocations and missed updates of both runs' ($out.Md -match '\| latency \[idle\] pressed tick \| — \| — \| — \| 0 / 0 \| 0 / 0 \|')
    Check 'no comparison: the two runs are shown separately' ($out.Md -match '\| latency \[idle\] event to Started callback \| 34\.6 / 36\.4 \|')
    Check 'no comparison: p95 and p99 of both runs' ($out.Md -match '\| latency \[idle\] intake \| [\d.,]+ / [\d.,]+ \| [\d.,]+ / [\d.,]+ \| [\d.,]+ / [\d.,]+ \|')
    Check 'no comparison: names the measured revision' ($out.Md -match 'v1\.0\.0-alpha\.5 \(measured\)' -and $out.Html -match 'v1\.0\.0-alpha\.5 \(measured\)')
    Check 'no comparison: passes' ($out.Md -match '✅ passed')

    # An older revision measured against a newer baseline that took twice as long.
    New-Platform (Join-Path $root 'report-older/raw/benchmark-raw-ubuntu-latest') @{ main = @{ Info = (& $mainInfo 'measured-is=older'); Scale = 2 } }
    $out = Invoke-Report 'older'
    Check 'older: says it is older and that faster is a regression of the baseline' ($out.Md -match 'v1\.0\.0-alpha\.5 is OLDER than main: ▼ faster here means main became slower since v1\.0\.0-alpha\.5 \(a regression of main\), not an improvement')
    Check 'older: the HTML says so too' ($out.Html -match 'is OLDER than main')
    Check 'older: never "what this change does"' ($out.Md -notmatch 'what this change does' -and $out.Html -notmatch 'what this change does')
    Check 'older: no "improvement" headings' ($out.Md -notmatch 'Biggest improvements' -and $out.Html -notmatch 'Biggest improvements')
    Check 'older: faster results are named by revision' ($out.Md -match 'Where v1\.0\.0-alpha\.5 is faster than the baseline')
    Check 'older: columns name both sides' ($out.Md -match 'Baseline → v1\.0\.0-alpha\.5 \(µs\)')
    Check 'older: the headline says the baseline regressed' ($out.Md -match '^## Runtime benchmarks: .*⚠️ main is over 10 % slower than the older v1\.0\.0-alpha\.5 on \d+ timing' -and $out.Html -match 'a regression of main')
    Check 'older: counted as faster, not slower' ($out.Md -match '\| Linux \| ✅ passed \| 0 / \d+ / \d+ \|')

    # A newer revision against main: the usual pull request reading.
    New-Platform (Join-Path $root 'report-newer/raw/benchmark-raw-ubuntu-latest') @{ main = @{ Info = (& $mainInfo 'measured-is=newer'); Scale = 0.5 } } -Ref 'my-branch'
    $out = Invoke-Report 'newer'
    Check 'newer: "what this change does"' ($out.Md -match '\(what this change does\)')
    Check 'newer: slower than main warns' ($out.Md -match '⚠️ performance warning' -and $out.Md -match 'Where my-branch is slower than the baseline')
    Check 'newer: no "older" warning' ($out.Md -notmatch 'OLDER than')

    # Not comparable, missing baseline and failed measurement are three different results.
    New-Platform (Join-Path $root 'report-states/raw/benchmark-raw-ubuntu-latest') @{
        main = @{ Info = (& $mainInfo @('skipped=stored environment or measurement schema is incompatible; use controlled benchmarks', 'incompatible=cpu: Other CPU != Test CPU', 'incompatible-keys=cpu')) }
        baseline = @{ Info = @('name=baseline', 'ref=v1.0.0-alpha.4', 'sha=3333333333333333333333333333333333333333', 'missing=true', 'command=gh workflow run runtime-benchmarks.yml --ref main -f ref=v1.0.0-alpha.4') }
    }
    New-Platform (Join-Path $root 'report-states/raw/benchmark-raw-windows-latest') @{} -NoCandidate
    $out = Invoke-Report 'states' @('Linux', 'Windows', 'macOS')
    Check 'not comparable: named with its reason, in both reports' ($out.Md -match 'not comparable on Linux \(cpu: Other CPU != Test CPU\)' -and $out.Html -match 'not comparable on Linux \(cpu: Other CPU != Test CPU\)')
    Check 'missing baseline: a prompt with the command, not a failure' ($out.Md -match 'Baselines without stored results' -and $out.Md -match 'ref=v1\.0\.0-alpha\.4' -and $out.Md -match '\| Linux \| ✅ passed')
    Check 'failed measurement: Windows has no results and fails' ($out.Md -match '\| Windows \| ❌ (failed|no results)')
    Check 'a platform that never reported fails' ($out.Md -match '\| macOS \| ❌ no results')
    Check 'overall fails when a measurement is missing' ($out.Md -match '^## Runtime benchmarks: ❌')

    # Malformed input: an unreadable result line fails the comparison and the report, never passes silently.
    MustFail 'an unreadable result line' {
        $c = Join-Path $root 'malformed/candidate'
        New-Item -ItemType Directory -Force -Path $c | Out-Null
        Copy-Item (Join-Path $sample 'shared/candidate-*.txt') $c
        Add-Content (Join-Path $c 'candidate-1-Numeric_Steady.txt') 'numeric steady: NaN µs per tick (median of 7×400), 0 bytes per tick'
        "none`n1111111" | Set-Content (Join-Path $c 'environment.txt')
        & $compare -Directory $c -CandidateOnly
    }
    MustFail 'a missing required fixture' {
        $c = Join-Path $root 'incomplete/candidate'
        New-Item -ItemType Directory -Force -Path $c | Out-Null
        Copy-Item (Join-Path $sample 'shared/candidate-*.txt') $c
        Remove-Item (Join-Path $c 'candidate-2-Scaling_WithUsers.txt')
        "none`n1111111" | Set-Content (Join-Path $c 'environment.txt')
        & $compare -Directory $c -CandidateOnly
    }
    New-Platform (Join-Path $root 'report-broken/raw/benchmark-raw-ubuntu-latest') @{} -BreakLine 'numeric steady: ∞ µs per tick (median of 7×400), 0 bytes per tick'
    $out = Invoke-Report 'broken'
    Check 'unreadable result: the platform fails in the report' ($out.Md -match '\| Linux \| ❌ failed' -and $out.Md -match 'Unreadable result line')
    MustFail 'a truncated results.json' {
        $dir = Join-Path $root 'report-truncated/raw/benchmark-raw-ubuntu-latest'
        New-Platform $dir @{}
        Set-Content (Join-Path $dir 'candidate/results.json') '{"workloads": [ {"name": "x", "runs": '
        Invoke-Report 'truncated'
    }
    $empty = Join-Path $root 'report-empty/raw'
    New-Item -ItemType Directory -Force -Path $empty | Out-Null
    $out = Invoke-Report 'empty' @('Linux', 'Windows', 'macOS')
    Check 'no results at all: fails, every platform listed' ($out.Md -match '^## Runtime benchmarks: ❌' -and ([regex]::Matches($out.Md, '❌ no results')).Count -eq 3)

    # ---- Fixtures copied into an older checkout ---------------------------------------------------------------------
    $older = Join-Path $root 'older-checkout'
    New-Item -ItemType Directory -Force -Path (Join-Path $older 'GodotEnhancedInput.Tests/Pipeline'), (Join-Path $older 'addons/godot_enhanced_input') | Out-Null
    'public void RemoveContext() { }' | Set-Content (Join-Path $older 'addons/godot_enhanced_input/Old.cs')
    Push-Location $repo
    try {
        $hash = (& bash .github/scripts/benchmark-fixtures.sh $older 2> $null) -join ''
        $current = (Get-Content -Raw GodotEnhancedInput.Tests/Pipeline/ArchitectureBaselineTests.cs, GodotEnhancedInput.Tests/Pipeline/LatencyTests.cs, GodotEnhancedInput.Tests/Pipeline/PerformanceTests.cs) -join ''
        $expected = (& bash -c 'cat GodotEnhancedInput.Tests/Pipeline/ArchitectureBaselineTests.cs GodotEnhancedInput.Tests/Pipeline/LatencyTests.cs GodotEnhancedInput.Tests/Pipeline/PerformanceTests.cs | git hash-object --stdin') -join ''
    } finally { Pop-Location }
    Check 'fixtures: the older checkout records the current fixtures hash' ($hash -eq $expected)
    $copied = Get-Content -Raw (Join-Path $older 'GodotEnhancedInput.Tests/Pipeline/ArchitectureBaselineTests.cs'), (Join-Path $older 'GodotEnhancedInput.Tests/Pipeline/LatencyTests.cs'), (Join-Path $older 'GodotEnhancedInput.Tests/Pipeline/PerformanceTests.cs')
    Check 'fixtures: a renamed member gets the older name' (($copied -join '') -notmatch '\bForceRemoveContext\b')
    Check 'fixtures: nothing else changes' ((($copied -join '') -replace '\bRemoveContext\b', 'X') -eq (($current -replace '\bForceRemoveContext\b', 'X') -replace '\bRemoveContext\b', 'X'))

    # ---- Release fixture summary (#179) -------------------------------------------------------------------------------
    foreach ($case in @(
        @{ V = '1.0.0-alpha.6'; Commit = $false }, @{ V = '1.0.0-beta.1'; Commit = $false }, @{ V = '1.0.0-beta.2'; Commit = $false },
        @{ V = '0.9.0'; Commit = $false }, @{ V = '1.1.0-alpha.1'; Commit = $false }, @{ V = '1.0.0-preview.1'; Commit = $false },
        @{ V = '1.0.0-rc.1'; Commit = $true }, @{ V = '1.0.0-rc.2'; Commit = $true }, @{ V = '1.0.0-rc.10'; Commit = $true },
        @{ V = '1.0.0'; Commit = $true }, @{ V = '1.0.1'; Commit = $true }, @{ V = '1.2.3'; Commit = $true })) {
        $r = Invoke-Sh 'release-fixture-summary.sh' @($case.V)
        $commit = $r.Out -match 'captured: commit the compat-fixtures-'
        $inspect = $r.Out -match 'for inspection only' -and $r.Out -match 'do not commit'
        Check "release $($case.V): $(if ($case.Commit) { 'commit the fixtures' } else { 'inspection only' })" ($r.Code -eq 0 -and $commit -eq $case.Commit -and $inspect -ne $case.Commit)
    }

    Write-Output "Benchmark tooling: $checks checks passed."
} finally {
    if ($env:GEI_KEEP_TEMP) { Write-Output "Kept $root" } else { Remove-Item -Recurse -Force $root -ErrorAction SilentlyContinue }
}
