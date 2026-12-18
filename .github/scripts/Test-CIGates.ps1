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

    # The release's "tag moved after verification" lookup (remote-tag-commit.sh), against a stand-in gh that answers
    # as GitHub does: only a 404 means the tag is absent; any other failure must stop the release.
    # On Windows, Git's bash (the one the workflows' `shell: bash` uses there), not WSL's.
    $bash = 'bash'
    if ($IsWindows) {
        $dir = Split-Path (Get-Command git).Source
        while ($dir -and !(Test-Path (Join-Path $dir 'bin/bash.exe'))) { $dir = Split-Path $dir }
        if (!$dir) { throw "Git's bash.exe was not found." }
        $bash = Join-Path $dir 'bin/bash.exe'
    }
    $stub = Join-Path $root 'stub-gh'
    New-Item -ItemType Directory -Path $stub | Out-Null
    $commit = 'a' * 40
    $tagObject = 'b' * 40
    @'
#!/usr/bin/env bash
case "$GEI_STUB:$*" in
  present:*git/ref/tags/*) printf 'HTTP/2.0 200 OK\n\ncommit %s\n' "$GEI_COMMIT" ;;
  annotated:*git/ref/tags/*) printf 'HTTP/2.0 200 OK\n\ntag %s\n' "$GEI_TAG_OBJECT" ;;
  annotated:*git/tags/*) printf 'commit %s\n' "$GEI_COMMIT" ;;
  absent:*) printf 'HTTP/2.0 404 Not Found\n\n{"message":"Not Found","status":"404"}\n'; exit 1 ;;
  server-error:*) printf 'HTTP/2.0 502 Bad Gateway\n\n{"message":"Server Error"}\n'; exit 1 ;;
  rate-limited:*) printf 'HTTP/2.0 403 Forbidden\n\n{"message":"API rate limit exceeded"}\n'; exit 1 ;;
  network:*) echo 'Get "https://api.github.com/...": dial tcp: lookup api.github.com: no such host' >&2; exit 1 ;;
  garbage:*) printf 'HTTP/2.0 200 OK\n\nnull null\n' ;;
  *) echo "unexpected stub call: $GEI_STUB $*" >&2; exit 1 ;;
esac
'@ -replace "`r", '' | Set-Content -LiteralPath (Join-Path $stub 'gh') -NoNewline
    if (!$IsWindows) { chmod +x (Join-Path $stub 'gh') }
    $tagScript = Join-Path $PSScriptRoot 'remote-tag-commit.sh'
    function Get-RemoteTag([string] $Mode) {
        $saved = $env:PATH
        try {
            $env:PATH = $stub + [IO.Path]::PathSeparator + $env:PATH
            $env:GEI_STUB = $Mode; $env:GEI_COMMIT = $commit; $env:GEI_TAG_OBJECT = $tagObject
            $out = & $bash $tagScript 'owner/repo' 'v1.2.3' 2>$null
            if ($LASTEXITCODE -ne 0) { throw "remote-tag-commit.sh exited $LASTEXITCODE for $Mode" }
            "$out".Trim()
        } finally {
            $env:PATH = $saved
            Remove-Item Env:GEI_STUB, Env:GEI_COMMIT, Env:GEI_TAG_OBJECT -ErrorAction SilentlyContinue
        }
    }
    if ((Get-RemoteTag 'present') -ne $commit) { throw 'Positive control failed: a lightweight tag did not resolve to its commit.' }
    if ((Get-RemoteTag 'annotated') -ne $commit) { throw 'Positive control failed: an annotated tag did not resolve to its commit.' }
    if ((Get-RemoteTag 'absent') -ne '') { throw 'Positive control failed: an absent tag (404) did not resolve to nothing.' }
    Write-Output 'Accepted: tag present, annotated tag, tag absent (404)'
    foreach ($mode in 'server-error', 'rate-limited', 'network', 'garbage') {
        MustFail "tag lookup that failed ($mode)" { Get-RemoteTag $mode }
    }
    # A job that may run on Windows must not leave a step's shell to the platform: there the default is pwsh, where
    # "$TEST_PROJECT" is an undefined PowerShell variable, not the environment variable (it expanded to "").
    function Get-ShelllessMatrixSteps([string] $Text, [string] $File) {
        $jobs = [regex]::Split(($Text -replace "`r", ''), '(?m)^(?=  [A-Za-z0-9_-]+:\s*$)')
        foreach ($job in $jobs | Where-Object { $_ -match '(?m)^    runs-on: .*matrix' }) {
            if ($job -match '(?m)^    defaults:\s*\n      run:\s*\n        shell: ') { continue }
            foreach ($step in [regex]::Split($job, '(?m)^(?=      - )')) {
                if ($step -match '(?m)^      (- |  )run:' -and $step -notmatch '(?m)^        shell: ') {
                    "${File}: $((($step -split "`n")[0]).Trim())"
                }
            }
        }
    }
    $workflows = Join-Path $PSScriptRoot '../workflows'
    $shellless = @(foreach ($wf in Get-ChildItem -LiteralPath $workflows -Filter '*.yml') {
        Get-ShelllessMatrixSteps (Get-Content -LiteralPath $wf.FullName -Raw) $wf.Name
    })
    if ($shellless) { throw "Matrix job steps without a shell (pwsh on Windows): $($shellless -join '; ')" }
    $tests = Get-Content -LiteralPath (Join-Path $workflows 'tests.yml') -Raw
    $broken = $tests -replace '(?m)^    defaults:\s*\n      run:\s*\n        shell: bash\s*\n', ''
    MustFail 'matrix step without a shell (the Restore step before the fix)' {
        if (@(Get-ShelllessMatrixSteps $broken 'tests.yml').Count) { throw 'found' }
    }
    Write-Output 'CI evidence negative controls passed.'
} finally {
    Remove-Item -LiteralPath $root -Recurse -Force
}
