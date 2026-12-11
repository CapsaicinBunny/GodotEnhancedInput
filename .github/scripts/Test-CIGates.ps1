# Negative controls for report validators. All files are temporary; no GitHub API mutations.
$ErrorActionPreference = 'Stop'
$root = Join-Path ([IO.Path]::GetTempPath()) ("gei-ci-gates-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path $root | Out-Null
function MustFail([string]$Name, [scriptblock]$Check) {
    $failed = $false
    try { & $Check | Out-Null } catch { $failed = $true }
    if (!$failed) { throw "Negative control unexpectedly passed: $Name" }
    Write-Output "Correctly rejected: $Name"
}
try {
    $reports = Join-Path $root 'reports'
    New-Item -ItemType Directory -Path $reports | Out-Null
    $validator = Join-Path $PSScriptRoot 'Test-TestReports.ps1'
    function Write-Report([string]$Suite, [string]$Name) {
        @{
            results = @{
                summary = @{ tests = 1; passed = 1; failed = 0 }
                tests = @(@{ name = $Name; status = 'passed' })
            }
        } | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $reports "$Suite.json")
        '<testsuites><testsuite tests="1" failures="0"><testcase name="test"/></testsuite></testsuites>' |
            Set-Content (Join-Path $reports "$Suite.xml")
    }
    Write-Report 'tests' 'UnitTest'
    Write-Report 'differential' 'ComparePreCutoverCorpus'
    & $validator -Directory $reports -MinimumPassed 1
    MustFail 'missing JUnit report' {
        Remove-Item (Join-Path $reports 'tests.xml')
        & $validator -Directory $reports -MinimumPassed 1
    }
    Write-Report 'tests' 'UnitTest'
    MustFail 'incomplete test count' { & $validator -Directory $reports -MinimumPassed 2 }
    Write-Report 'differential' 'UnrelatedTest'
    MustFail 'wrong differential test' { & $validator -Directory $reports -MinimumPassed 1 }
    Write-Report 'differential' 'ComparePreCutoverCorpus'
    '{"results":{"summary":{"tests":1,"passed":1,"failed":0},"tests":[]}}' | Set-Content (Join-Path $reports 'tests.json')
    MustFail 'summary without test evidence' { & $validator -Directory $reports -MinimumPassed 1 }
    '{broken' | Set-Content (Join-Path $reports 'tests.json')
    MustFail 'malformed CTRF' { & $validator -Directory $reports -MinimumPassed 1 }

    $bench = Join-Path $root 'benchmark'
    New-Item -ItemType Directory -Path $bench | Out-Null
    @('none', 'candidate') | Set-Content (Join-Path $bench 'environment.txt')
    $compare = Join-Path $PSScriptRoot '../../GodotEnhancedInput.Tests/Harness/Compare-RuntimeBenchmarks.ps1'
    $workloads = @('idle', 'steady motion', 'burst of 32 key events', 'context switch every tick')
    foreach ($run in @('candidate-1', 'candidate-2')) {
        foreach ($workload in $workloads) {
            $suffix = $workload.Replace(' ', '-')
            $lines = foreach ($stage in @('intake', 'event to Started callback', 'tick (evaluation + dispatch)', 'frame publication')) {
                "latency [$workload] ${stage}: median 1.00 µs, p95 2.00, p99 3.00, worst 4.00: 1.00 µs per tick (100 ticks), 0 bytes per tick"
            }
            $lines += "latency [$workload]: 0/100 missed updates, 0 bytes per pressed tick at most: 0.00 µs per tick (100 ticks), 0 bytes per tick"
            $lines | Set-Content (Join-Path $bench "$run-Latency_WallClock-$suffix.txt") -Encoding utf8
        }
    }
    & $compare -Directory $bench -CandidateOnly -IsolatedLatency
    $file = Join-Path $bench 'candidate-1-Latency_WallClock-idle.txt'
    $original = Get-Content -LiteralPath $file
    Remove-Item -LiteralPath $file
    MustFail 'missing benchmark fixture' { & $compare -Directory $bench -CandidateOnly -IsolatedLatency }
    $original | Set-Content -LiteralPath $file
    ($original -replace '0/100 missed updates', '1/100 missed updates') | Set-Content -LiteralPath $file
    MustFail 'missed same-tick input' { & $compare -Directory $bench -CandidateOnly -IsolatedLatency }
    ($original -replace '1.00 µs per tick', 'NaN µs per tick') | Set-Content -LiteralPath $file
    MustFail 'invalid benchmark metric' { & $compare -Directory $bench -CandidateOnly -IsolatedLatency }
    Write-Output 'CI evidence negative controls passed.'
} finally {
    Remove-Item -LiteralPath $root -Recurse -Force
}
