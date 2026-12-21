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
    # A report pair as the runner writes it, tests given as name=status (passed when left out); a test not run points at
    # line 1 of a source file under $sources, declared explicit when its name starts with Explicit.
    $sources = Join-Path $root 'sources'
    New-Item -ItemType Directory -Path (Join-Path $sources 'GodotEnhancedInput.Tests') | Out-Null
    '    [Fact(Explicit = true)]' | Set-Content (Join-Path $sources 'GodotEnhancedInput.Tests/ExplicitTests.cs')
    '    [Fact]' | Set-Content (Join-Path $sources 'GodotEnhancedInput.Tests/PlainTests.cs')
    function Write-Report([string]$Suite, [string[]]$Tests, [string[]]$JUnitNames, [hashtable]$Summary) {
        $entries = @(foreach ($test in $Tests) {
            $name, $status = $test -split '='
            if (!$status) { $status = 'passed' }
            $file = if ($name -like 'Explicit*') { 'ExplicitTests.cs' } else { 'PlainTests.cs' }
            @{ name = $name; status = $status; filePath = "/home/runner/work/r/r/GodotEnhancedInput.Tests/$file"; line = 1 }
        })
        $counts = @{ tests = $entries.Count; passed = 0; failed = 0; pending = 0; skipped = 0; other = 0 }
        foreach ($e in $entries) { $counts[$e.status]++ }
        if ($Summary) { foreach ($k in $Summary.Keys) { $counts[$k] = $Summary[$k] } }
        @{ results = @{ summary = $counts; tests = $entries } } | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $reports "$Suite.json")
        if (!$JUnitNames) { $JUnitNames = @($entries | ForEach-Object { $_.name }) }
        $cases = ($JUnitNames | ForEach-Object { "<testcase name=`"$_`"/>" }) -join ''
        "<testsuites><testsuite>$cases</testsuite></testsuites>" | Set-Content (Join-Path $reports "$Suite.xml")
    }
    $validate = { & $validator -Directory $reports -MinimumPassed 2 -SourceRoot $sources }
    Write-Report 'differential' 'ComparePreCutoverCorpus'
    Write-Report 'tests' 'A', 'B', 'ExplicitOne=pending'
    & $validate
    Write-Output 'Accepted: complete reports, with an explicit test not run'
    MustFail 'missing JUnit report' {
        Remove-Item (Join-Path $reports 'tests.xml')
        & $validate
    }
    Write-Report 'tests' 'A', 'ExplicitOne=pending'
    MustFail 'fewer tests passed than the floor' { & $validate }
    Write-Report 'tests' 'A', 'B', 'ExplicitOne=pending'
    MustFail "the default floor (the suite's size) against a two-test report" { & $validator -Directory $reports -SourceRoot $sources }
    Write-Report 'tests' 'A', 'B', 'C=skipped'
    MustFail 'a skipped test' { & $validate }
    Write-Report 'tests' 'A', 'B', 'PlainNotRun=pending'
    MustFail 'a test not run that is not declared explicit' { & $validate }
    Write-Report 'tests' 'A', 'B', 'ExplicitOne=pending' -JUnitNames 'A', 'B'
    MustFail 'a test CTRF lists and JUnit does not' { & $validate }
    Write-Report 'tests' 'A', 'B', 'ExplicitOne=pending' -Summary @{ other = 1; tests = 4 }
    MustFail 'an unclassified result' { & $validate }
    Write-Report 'tests' 'A', 'B', 'ExplicitOne=pending'
    Write-Report 'differential' 'UnrelatedTest'
    MustFail 'wrong differential test' { & $validate }
    Write-Report 'differential' 'ComparePreCutoverCorpus', 'Another'
    MustFail 'a differential run of more than the corpus' { & $validate }
    Write-Report 'differential' 'ComparePreCutoverCorpus'
    '{"results":{"summary":{"tests":3,"passed":2,"failed":0,"pending":1},"tests":[]}}' | Set-Content (Join-Path $reports 'tests.json')
    MustFail 'summary without test evidence' { & $validate }
    '{broken' | Set-Content (Join-Path $reports 'tests.json')
    MustFail 'malformed CTRF' { & $validate }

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

    # The release's benchmark gate (benchmark-run-for-commit.sh): a successful Runtime benchmarks run on the commit that
    # stored its measurements of the commit's tree on all three platforms. A stand-in gh answers each mode.
    $benchStub = Join-Path $root 'stub-bench'
    New-Item -ItemType Directory -Path $benchStub | Out-Null
    @'
#!/usr/bin/env bash
ok() { printf 'HTTP/2.0 200 OK\nContent-Type: application/json\n\n'; printf '%s\n' "$@"; }
names() { for os in $1; do echo "benchmark-runs-$os-$2"; done; }
all='ubuntu-latest windows-latest macos-latest'
url=https://github.com/owner/repo/actions/runs
case "$GEI_STUB:$*" in
  tree-error:*git/commits/*) printf 'HTTP/2.0 502 Bad Gateway\n\n{"message":"Server Error"}\n'; exit 1 ;;
  tree-garbage:*git/commits/*) ok null ;;
  *:*git/commits/*) ok "$GEI_TREE" ;;
  none:*/runs\?*) ok 0 ;;
  runs-error:*/runs\?*) printf 'HTTP/2.0 503 Service Unavailable\n\n{"message":"Unavailable"}\n'; exit 1 ;;
  runs-network:*/runs\?*) echo 'dial tcp: lookup api.github.com: no such host' >&2; exit 1 ;;
  runs-garbage:*/runs\?*) ok null ;;
  runs-redirect:*/runs\?*) printf 'HTTP/2.0 301 Moved Permanently\n\n1\n'; exit 0 ;;
  many:*/runs\?*) ok 101 ;;
  other-head:*/runs\?*) ok 1 "7 success ${GEI_COMMIT//a/c} $url/7" ;;
  failed-run:*/runs\?*) ok 1 "7 failure $GEI_COMMIT $url/7" ;;
  second:*/runs\?*) ok 2 "8 success $GEI_COMMIT $url/8" "7 success $GEI_COMMIT $url/7" ;;
  *:*/runs\?*) ok 1 "7 success $GEI_COMMIT $url/7" ;;
  found:*runs/7/artifacts*) ok 4 benchmark-report.html $(names "$all" "$GEI_TREE") ;;
  second:*runs/8/artifacts*) ok 2 $(names 'ubuntu-latest windows-latest' "$GEI_TREE") ;;
  second:*runs/7/artifacts*) ok 3 $(names "$all" "$GEI_TREE") ;;
  other-tree:*runs/7/artifacts*) ok 3 $(names "$all" "${GEI_TREE//d/e}") ;;
  two-platforms:*runs/7/artifacts*) ok 2 $(names 'ubuntu-latest windows-latest' "$GEI_TREE") ;;
  artifacts-limited:*runs/7/artifacts*) printf 'HTTP/2.0 403 Forbidden\n\n{"message":"API rate limit exceeded"}\n'; exit 1 ;;
  *) echo "unexpected stub call: $GEI_STUB $*" >&2; exit 1 ;;
esac
'@ -replace "`r", '' | Set-Content -LiteralPath (Join-Path $benchStub 'gh') -NoNewline
    if (!$IsWindows) { chmod +x (Join-Path $benchStub 'gh') }
    $benchScript = Join-Path $PSScriptRoot 'benchmark-run-for-commit.sh'
    function Get-BenchmarkRun([string] $Mode, [int] $Expect = 0) {
        $saved = $env:PATH
        try {
            $env:PATH = $benchStub + [IO.Path]::PathSeparator + $env:PATH
            $env:GEI_STUB = $Mode; $env:GEI_COMMIT = $commit; $env:GEI_TREE = 'd' * 40
            $out = & $bash $benchScript 'owner/repo' $commit 2>$null
            if ($LASTEXITCODE -ne $Expect) { throw "benchmark-run-for-commit.sh exited $LASTEXITCODE for $Mode, not $Expect" }
            if ($LASTEXITCODE -ne 0) { throw "benchmark-run-for-commit.sh exited $LASTEXITCODE for $Mode" }
            "$out".Trim()
        } finally {
            $env:PATH = $saved
            Remove-Item Env:GEI_STUB, Env:GEI_COMMIT, Env:GEI_TREE -ErrorAction SilentlyContinue
        }
    }
    if ((Get-BenchmarkRun 'found') -ne 'https://github.com/owner/repo/actions/runs/7') { throw 'Positive control failed: the benchmark run of the commit was not found.' }
    if ((Get-BenchmarkRun 'second') -ne 'https://github.com/owner/repo/actions/runs/7') { throw 'Positive control failed: a complete run after an incomplete one was not found.' }
    Write-Output 'Accepted: a successful benchmark run of the commit on every platform (also after an incomplete one)'
    # No such run: exit 1. Each one checked to exit exactly 1 (and, by Get-BenchmarkRun, to be refused).
    foreach ($mode in 'none', 'other-head', 'failed-run', 'other-tree', 'two-platforms') {
        try { Get-BenchmarkRun $mode 1 } catch { if ($_.Exception.Message -notmatch "exited 1 for $mode`$") { throw } }
        MustFail "release with no benchmark run of its commit ($mode)" { Get-BenchmarkRun $mode }
    }
    # GitHub not answering: exit 2, never taken for "none" or for a pass.
    foreach ($mode in 'tree-error', 'tree-garbage', 'runs-error', 'runs-network', 'runs-garbage', 'runs-redirect', 'many', 'artifacts-limited') {
        try { Get-BenchmarkRun $mode 2 } catch { if ($_.Exception.Message -notmatch "exited 2 for $mode`$") { throw } }
        MustFail "benchmark lookup that failed ($mode)" { Get-BenchmarkRun $mode }
    }
    # release.yml: the publish job needs the benchmark job, which fails when the lookup does not succeed.
    function Assert-ReleaseNeedsBenchmarks([string] $Workflow) {
        $Workflow = $Workflow -replace "`r", ''
        if ($Workflow -notmatch '(?m)^  publish:\n(?:^    .*\n)*?^    needs: \[[^\]]*\bbenchmarks\b[^\]]*\]') { throw 'The publish job does not need the benchmarks job.' }
        if ($Workflow -notmatch '(?m)^  benchmarks:\n(?:^    .*\n|^\s*\n)*?^          run=\$\(bash \.github/scripts/benchmark-run-for-commit\.sh "\$GH_REPO" "\$COMMIT"\) \|\| exit 1$') {
            throw 'The benchmarks job does not stop on a failed lookup.'
        }
        if ($Workflow -match '(?m)^  benchmarks:\n(?:^    .*\n|^\s*\n)*?^    (if|continue-on-error):') { throw 'The benchmarks job can be skipped or fail without stopping the release.' }
    }
    $release = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../workflows/release.yml') -Raw
    Assert-ReleaseNeedsBenchmarks $release
    Write-Output 'Accepted: release.yml publishes only after a successful benchmark lookup'
    MustFail 'a release that does not wait for the benchmarks' { Assert-ReleaseNeedsBenchmarks ($release -replace 'editor, benchmarks, package', 'editor, package') }
    MustFail 'a benchmark lookup whose failure is ignored' { Assert-ReleaseNeedsBenchmarks ($release -replace '"\$COMMIT"\) \|\| exit 1', '"$COMMIT") || true') }
    MustFail 'a benchmark job allowed to fail' { Assert-ReleaseNeedsBenchmarks ($release -replace "(?m)^(  benchmarks:\n    name: .*\n)", "`$1    continue-on-error: true`n") }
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

    # Documentation-only pull requests: tests read docs/*.md and every Markdown file, so CI must still run them. The
    # "What to run" decision of ci.yml runs as written, in a scratch repository, for a docs-only change and a code change;
    # the Tests job must have no condition, and "CI passed" must not count a skipped Tests job as a pass.
    $ci = (Get-Content -LiteralPath (Join-Path $workflows 'ci.yml') -Raw) -replace "`r", ''
    function Get-Decision([string] $Workflow, [string[]] $Files) {
        $lines = $Workflow -split "`n"
        $at = [array]::IndexOf($lines, '        id: decide')
        while ($at -ge 0 -and $at -lt $lines.Count -and $lines[$at] -ne '        run: |') { $at++ }
        if ($at -lt 0 -or $at -ge $lines.Count) { throw 'No decide step in ci.yml' }
        $body = @(foreach ($line in $lines[($at + 1)..($lines.Count - 1)]) {
            if ($line.Trim() -and !$line.StartsWith(' ' * 10)) { break }
            if ($line.Length -ge 10) { $line.Substring(10) } else { '' }
        }) -join "`n"
        $repo = Join-Path $root ("decide-" + [guid]::NewGuid())
        New-Item -ItemType Directory -Path $repo | Out-Null
        Push-Location $repo
        try {
            git init -q; git config user.email ci@example.invalid; git config user.name ci
            'x' | Set-Content seed; git add -A; git commit -qm base
            $base = git rev-parse HEAD
            foreach ($f in $Files) { New-Item -ItemType Directory -Force (Split-Path -Parent "./$f") | Out-Null; 'changed' | Set-Content $f }
            git add -A; git commit -qm head
            $head = git rev-parse HEAD
            $body | Set-Content decide.sh -NoNewline
            $env:EVENT = 'pull_request'; $env:DRAFT = 'false'; $env:BASE = $base; $env:HEAD = $head
            $env:GITHUB_OUTPUT = Join-Path $repo 'output.txt'; $env:GITHUB_STEP_SUMMARY = Join-Path $repo 'summary.md'
            & $bash -e decide.sh | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "decide step exited $LASTEXITCODE" }
            $out = @{}; foreach ($line in Get-Content output.txt) { $k, $v = $line -split '=', 2; $out[$k] = $v }
            $out
        } finally {
            Pop-Location
            Remove-Item Env:EVENT, Env:DRAFT, Env:BASE, Env:HEAD, Env:GITHUB_OUTPUT, Env:GITHUB_STEP_SUMMARY -ErrorAction SilentlyContinue
        }
    }
    function Assert-TestsRunOnDocs([string] $Workflow) {
        $docs = Get-Decision $Workflow 'docs/limits.md', 'README.md'
        if (@($docs.platforms | ConvertFrom-Json).Count -lt 1) { throw "A docs-only change tests on no platform: $($docs.platforms)" }
        $code = Get-Decision $Workflow 'addons/godot_enhanced_input/Runtime/X.cs', 'docs/limits.md'
        if ($code.code -ne 'true' -or @($code.platforms | ConvertFrom-Json).Count -ne 3) { throw "A code change does not test everywhere: $($code.platforms)" }
        if ($Workflow -match '(?m)^  tests:\n(?:^    .*\n)*?^    if:') { throw 'The Tests job has a condition: it can be skipped.' }
        if ($Workflow -match '(?m)TESTS" == skipped') { throw '"CI passed" accepts a skipped Tests job.' }
    }
    Assert-TestsRunOnDocs $ci
    Write-Output 'Accepted: a docs-only change runs the tests on Linux; a code change on every platform'
    # The two halves of the skip ci.yml had at 186a65de.
    $skipJob = $ci -replace "(?m)^(  tests:\n    name: Tests\n    needs: changes\n)", "`$1    if: needs.changes.outputs.code == 'true'`n"
    if ($skipJob -eq $ci) { throw 'Could not build the skipped-Tests control.' }
    MustFail 'a Tests job skipped for documentation' { Assert-TestsRunOnDocs $skipJob }
    $acceptSkip = $ci -replace '(?m)^(          if \[\[ "\$CHANGES" != success)', "          if [[ `"`$TESTS`" == skipped && `"`$CODE`" == false ]]; then TESTS=success; fi`n`$1"
    if ($acceptSkip -eq $ci) { throw 'Could not build the accepted-skip control.' }
    MustFail '"CI passed" counting a skipped Tests job as a pass' { Assert-TestsRunOnDocs $acceptSkip }
    $noTests = $ci -replace "platforms='\[`"ubuntu-latest`"\]'", "platforms='[]'"
    MustFail 'a docs-only change tested on no platform' { Assert-TestsRunOnDocs $noTests }

    # Engine and bridge errors in test output (Test-EngineLog.ps1 with the real allow-list and test sources).
    $engineLog = Join-Path $PSScriptRoot 'Test-EngineLog.ps1'
    $checkout = Join-Path $PSScriptRoot '../..'
    $logDir = Join-Path $root 'logs'
    New-Item -ItemType Directory -Path $logDir | Out-Null
    function Write-Log([string] $Name, [string[]] $Lines) {
        $file = Join-Path $logDir "$Name.log"
        @('Test run summary: Passed!', '  total: 2') + $Lines | Set-Content -LiteralPath $file
        $file
    }
    # The known teardown disconnect (allowed only as seen: from the managed Dispose ParityWorld.Dispose calls, once per
    # log), with the lines that make it that one; each control below changes one thing, and a disconnect that is not
    # this one must fail.
    function Get-Disconnect([string] $Who = 'p2 (user 1.1@2349)', [string] $Signal = 'DeviceLost', [string] $Callable = 'InputUser.cs::EventSignalMiddleman::DeviceLost', [string[]] $Frames) {
        $class, $member = $Callable -split '::', 2
        @("ERROR: Attempt to disconnect a nonexistent connection from '$Who'. Signal: '$Signal', callable: 'RefCounted($class)::$member'.",
            '   at: Object::_disconnect (.\core/object/object.cpp:1713)',
            '   C# backtrace (most recent call first):') + $Frames
    }
    $teardownFrames = @(
        '       [0] void Godot.GodotObject.Dispose(bool)',
        '       [1] void Godot.GodotObject.Dispose()',
        '       [2] void GodotEnhancedInput.Tests.Api.Behavior.ParityWorld.Dispose() (/home/runner/work/r/r/GodotEnhancedInput.Tests/Api/Behavior/BehaviorParity.cs:185)',
        '       [3] GodotEnhancedInput.Tests.Api.Behavior.BehaviorParityTests+Side GodotEnhancedInput.Tests.Api.Behavior.BehaviorParityTests.Run(GodotEnhancedInput.Tests.Api.Behavior.BehaviorCase, bool)')
    $teardown = Get-Disconnect -Frames $teardownFrames
    $provoked = Write-Log 'provoked' @(
        "SCRIPT ERROR: Invalid call. Nonexistent function 'set_callable' in base 'Resource (PredicateCondition.cs)'.",
        '   at: GDScript::callp (modules/gdscript/gdscript.cpp:1)',
        'ERROR: System.InvalidOperationException: a failing prompt handler',
        "ERROR: Failed loading resource: /tmp/gei-resource-save-1-ab12/action.tres.",
        "ERROR: /tmp/gei-inputmap-import-42-0718e02018e54d3c9889bff8fb7216f6/move_left.tres:1 - Parse Error: Expected '['.",
        "ERROR: Error loading resource: 'C:/Temp/gei-inputmap-import-7-cb356c29d8114fd4b12fc08be517adcc/Input_Map_3.tres'.",
        "$([char]27)[31mERROR: Can't send message. No active debugger$([char]27)[0m",
        'ERROR: [GodotEnhancedInput] on: no action "jmup".') + $teardown
    & $engineLog -Path $provoked -SourceRoot $checkout
    $cases = [ordered]@{
        'a bridge exception (Handle is not initialized)' = 'ERROR: System.InvalidOperationException: Handle is not initialized.'
        'a disconnect from a finalizer' = "ERROR: Attempt to disconnect a nonexistent connection from '<RefCounted#-1>'. Signal: 'ActionStarted', callable: 'RefCounted(InputUser.cs)::EventSignalMiddleman::ActionStarted'."
        "a bridge error inside the add-on's own diagnostic" = 'ERROR: [GodotEnhancedInput] PadSink: releasing an output failed: System.InvalidOperationException: Handle is not initialized.'
        'an engine error no test provokes' = 'ERROR: Leaked unsafe reference to object: user 0.1@1 (user 0.1@1)'
        'an allowed message from another folder' = 'ERROR: Failed loading resource: /tmp/some-other-test/action.tres.'
        'an import error on a file no test damages' = 'ERROR: Failed loading resource: /tmp/gei-inputmap-import-42-0718e02018e54d3c9889bff8fb7216f6/jump.tres.'
        'an import error below the test folder' = 'ERROR: Failed loading resource: /tmp/gei-inputmap-import-42-0718e02018e54d3c9889bff8fb7216f6/sub/a.tres.'
        'a script error on a type outside the parity list' = "SCRIPT ERROR: Invalid call. Nonexistent function 'jump' in base 'Node (Player.gd)'."
        'a colored engine error' = "$([char]27)[1;31mERROR: Condition `"!is_inside_tree()`" is true. Returning: Rect2()$([char]27)[0m"
        'a crash' = 'handle_crash: Program crashed with signal 11'
        'the teardown disconnect raised by a finalizer' = Get-Disconnect -Frames @(
            '       [0] void Godot.GodotObject.Dispose(bool)', '       [1] void Godot.GodotObject.Finalize()', '       [2] uint System.GC.RunFinalizers()')
        'the teardown disconnect raised during a row, not the teardown' = Get-Disconnect -Frames @(
            '       [0] void Godot.GodotObject.Dispose(bool)', '       [1] void Godot.GodotObject.Dispose()',
            '       [2] void GodotEnhancedInput.Tests.Api.Behavior.BehaviorParityTests.Row(string)')
        'the teardown disconnect with no backtrace' = Get-Disconnect -Frames @()
        "the teardown disconnect of a feature's middleman" = Get-Disconnect -Callable 'InputUserPrompts.cs::EventSignalMiddleman::DeviceLost' -Frames $teardownFrames
        'the teardown disconnect of another signal than its callable' = Get-Disconnect -Callable 'InputUser.cs::EventSignalMiddleman::ActionStarted' -Frames $teardownFrames
        'the teardown disconnect of a user no parity world makes' = Get-Disconnect -Who 'player (user 0.1@7)' -Frames $teardownFrames
        'the teardown disconnect twice in one log' = $teardown + $teardown
    }
    foreach ($case in $cases.Keys) {
        $file = Write-Log 'bad' @($cases[$case])
        MustFail $case { & $engineLog -Path $file -SourceRoot $checkout }
    }
    MustFail 'a missing test output' { & $engineLog -Path (Join-Path $logDir 'absent.log') }
    $stale = Join-Path $root 'stale-allowlist.txt'
    'GodotEnhancedInput.Tests.NoSuchTests | ^ERROR: anything$' | Set-Content -LiteralPath $stale
    MustFail 'an allow-list entry naming a test class that does not exist' { & $engineLog -Path $provoked -AllowList $stale -SourceRoot $checkout }

    # Select-TestReports.ps1: which report artifact "CI passed" reads for each platform. Runs are recorded data shaped as
    # the GitHub API returns them; the times of attempts 1 and 2 are those of run 50690148848 (12-20), where a re-run of
    # the failed Linux job left the attempt-1 report of Linux in the run beside the attempt-2 one, and the old download by
    # name pattern read the stale one.
    $select = Join-Path $PSScriptRoot 'Select-TestReports.ps1'
    $sha = 'ec83e7e9ed3971b4f48f52ca50e04b0aa07b4231'
    $linux1 = @{ os = 'ubuntu-latest'; started = '2026-12-20T22:43:14Z'; completed = '2026-12-20T22:48:30Z'; conclusion = 'failure' }
    $linux2 = @{ os = 'ubuntu-latest'; started = '2026-12-20T22:56:13Z'; completed = '2026-12-20T23:02:58Z'; conclusion = 'success' }
    $windows1 = @{ os = 'windows-latest'; started = '2026-12-20T22:43:10Z'; completed = '2026-12-20T22:52:10Z'; conclusion = 'success' }
    $runCount = 0
    # -Attempts: one list of jobs per attempt. -Artifacts: @{ name; attempt (identity); os; sha; run; extra; noIdentity; expired; runOf }.
    function New-Run([object[]]$Attempts, [object[]]$Artifacts) {
        $script:runCount++
        $dir = Join-Path $root "select-$($script:runCount)"
        New-Item -ItemType Directory -Path (Join-Path $dir 'artifacts') | Out-Null
        for ($n = 1; $n -le $Attempts.Count; $n++) {
            $jobs = @(foreach ($j in $Attempts[$n - 1]) {
                @{ name = "Tests / Test ($($j.os))"; status = 'completed'; conclusion = $j.conclusion; started_at = $j.started; completed_at = $j.completed; run_attempt = $n }
            })
            @{ jobs = $jobs } | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $dir "attempt-$n-jobs.json")
        }
        $id = 1000
        $list = @(foreach ($a in $Artifacts) {
            $id++
            $files = Join-Path $dir "artifacts/$id"
            New-Item -ItemType Directory -Path $files | Out-Null
            "report of $($a.name)" | Set-Content (Join-Path $files 'tests.json')
            if (!$a.noIdentity) {
                $lines = @("run_id=$(if ($a.run) { $a.run } else { '50690148848' })", "run_attempt=$($a.attempt)",
                           "platform=$(if ($a.os) { $a.os } else { ($a.name -replace '^test-results-(.+)-attempt-\d+$', '$1') })",
                           "commit=$(if ($a.sha) { $a.sha } else { $sha })")
                if ($a.extra) { $lines += $a.extra }
                $lines | Set-Content (Join-Path $files 'report-identity.txt')
            }
            @{ id = $id; name = $a.name; expired = [bool]$a.expired; workflow_run = @{ id = $(if ($a.runOf) { $a.runOf } else { 50690148848 }) } }
        })
        @{ artifacts = $list } | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $dir 'artifacts.json')
        return $dir
    }
    function Invoke-Select([string]$Dir, [int]$Attempt, [string]$Platforms = '["ubuntu-latest", "windows-latest"]') {
        $out = Join-Path $Dir 'out'
        & $select -Platforms $Platforms -RunId 50690148848 -Attempt $Attempt -Sha $sha -OutDir $out -DataDir $Dir | Out-Null
        return $out
    }
    function Assert-Picked([string]$Out, [string]$Os, [string]$Name) {
        $text = Get-Content -Raw (Join-Path $Out "test-results-$Os/tests.json")
        if ($text.Trim() -ne "report of $Name") { throw "Expected $Os to read $Name, read: $text" }
        if (Test-Path (Join-Path $Out "test-results-$Os/report-identity.txt")) { throw 'The identity file was left among the reports.' }
    }
    $l1 = @{ name = 'test-results-ubuntu-latest-attempt-1'; attempt = 1 }
    $l2 = @{ name = 'test-results-ubuntu-latest-attempt-2'; attempt = 2 }
    $w1 = @{ name = 'test-results-windows-latest-attempt-1'; attempt = 1 }
    $w2 = @{ name = 'test-results-windows-latest-attempt-2'; attempt = 2 }
    $windows2 = @{ os = 'windows-latest'; started = '2026-12-20T22:56:20Z'; completed = '2026-12-20T23:05:01Z'; conclusion = 'success' }

    $out = Invoke-Select (New-Run @(, @($linux1, $windows1)) @($l1, $w1)) 1
    Assert-Picked $out 'ubuntu-latest' $l1.name; Assert-Picked $out 'windows-latest' $w1.name
    Write-Output 'Accepted: one attempt, each platform its own report'
    # The case of run 50690148848: attempt 2 re-ran only Linux; Windows carries over attempt 1's execution.
    $out = Invoke-Select (New-Run @(@($linux1, $windows1), @($linux2, $windows1)) @($l1, $w1, $l2)) 2
    Assert-Picked $out 'ubuntu-latest' $l2.name; Assert-Picked $out 'windows-latest' $w1.name
    Write-Output 'Accepted: a re-run of the failed Linux job reads the new Linux report and the carried-over Windows one'
    $out = Invoke-Select (New-Run @(@($linux1, $windows1), @($linux2, $windows2)) @($l1, $w1, $l2, $w2)) 2
    Assert-Picked $out 'ubuntu-latest' $l2.name; Assert-Picked $out 'windows-latest' $w2.name
    Write-Output 'Accepted: a re-run of every job reads only the new reports'
    $out = Invoke-Select (New-Run @(@($linux1, $windows1), @($linux2, $windows1), @($linux2, $windows1)) @($l1, $w1, $l2)) 3
    Assert-Picked $out 'ubuntu-latest' $l2.name; Assert-Picked $out 'windows-latest' $w1.name
    Write-Output 'Accepted: a third attempt that re-ran nothing of Tests carries both executions over'

    $partial = @(@($linux1, $windows1), @($linux2, $windows1))
    $unfinished = @{ os = 'ubuntu-latest'; started = '2026-12-20T22:56:13Z'; completed = $null; conclusion = $null }
    $controls = [ordered]@{
        'a stale report: the re-run Linux job uploaded nothing, only attempt 1''s report is there' = @{ attempts = $partial; artifacts = @($l1, $w1); attempt = 2 }
        'a partial re-run whose carried-over Windows report is missing' = @{ attempts = $partial; artifacts = @($l1, $l2); attempt = 2 }
        'a failed upload in a single attempt' = @{ attempts = @(, @($linux1, $windows1)); artifacts = @($w1); attempt = 1 }
        'two reports with the same name' = @{ attempts = $partial; artifacts = @($l1, $w1, $l2, $l2); attempt = 2 }
        'a report of another commit' = @{ attempts = $partial; artifacts = @($l1, $w1, @{ name = $l2.name; attempt = 2; sha = '0000000000000000000000000000000000000000' }); attempt = 2 }
        'a report whose identity names another attempt' = @{ attempts = $partial; artifacts = @($l1, $w1, @{ name = $l2.name; attempt = 1 }); attempt = 2 }
        'a report whose identity names another platform' = @{ attempts = $partial; artifacts = @($l1, $w1, @{ name = $l2.name; attempt = 2; os = 'windows-latest' }); attempt = 2 }
        'a report whose identity names another run' = @{ attempts = $partial; artifacts = @($l1, $w1, @{ name = $l2.name; attempt = 2; run = '1' }); attempt = 2 }
        'a report from another run' = @{ attempts = $partial; artifacts = @($l1, $w1, @{ name = $l2.name; attempt = 2; runOf = 1 }); attempt = 2 }
        'a report without an identity' = @{ attempts = $partial; artifacts = @($l1, $w1, @{ name = $l2.name; noIdentity = $true }); attempt = 2 }
        'an identity with a field the check does not know' = @{ attempts = $partial; artifacts = @($l1, $w1, @{ name = $l2.name; attempt = 2; extra = 'verdict=pass' }); attempt = 2 }
        'an identity naming a field twice' = @{ attempts = $partial; artifacts = @($l1, $w1, @{ name = $l2.name; attempt = 2; extra = 'commit=' + $sha }); attempt = 2 }
        'an expired report' = @{ attempts = $partial; artifacts = @($l1, $w1, @{ name = $l2.name; attempt = 2; expired = $true }); attempt = 2 }
        'a report from a later attempt than the latest execution' = @{ attempts = $partial; artifacts = @($l1, $w1, $l2, @{ name = 'test-results-windows-latest-attempt-2'; attempt = 2 }); attempt = 2 }
        'an old report named without its attempt' = @{ attempts = $partial; artifacts = @($l1, $w1, $l2, @{ name = 'test-results-windows-latest'; attempt = 1; os = 'windows-latest' }); attempt = 2 }
        'a Tests job still running in this attempt' = @{ attempts = @(@($linux1, $windows1), @($unfinished, $windows1)); artifacts = @($l1, $w1); attempt = 2 }
        'a scheduled platform with no Tests job' = @{ attempts = @(, @($linux1)); artifacts = @($l1); attempt = 1 }
    }
    foreach ($case in $controls.Keys) {
        $c = $controls[$case]
        $dir = New-Run $c.attempts $c.artifacts
        MustFail "report selection: $case" { Invoke-Select $dir $c.attempt }
    }
    MustFail 'report selection: no platforms' { Invoke-Select (New-Run @(, @($linux1)) @($l1)) 1 '[]' }
    # With -RequireSuccess (the Tests job reported success) every selected execution must have succeeded.
    $dir = New-Run @(, @($linux1, $windows1)) @($l1, $w1)
    MustFail 'report selection: a failed latest execution when success is required' {
        & $select -Platforms '["ubuntu-latest", "windows-latest"]' -RunId 50690148848 -Attempt 1 -Sha $sha -OutDir (Join-Path $dir 'out') -DataDir $dir -RequireSuccess | Out-Null
    }
    $dir = New-Run @(@($linux1, $windows1), @($linux2, $windows1)) @($l1, $w1, $l2)
    & $select -Platforms '["ubuntu-latest", "windows-latest"]' -RunId 50690148848 -Attempt 2 -Sha $sha -OutDir (Join-Path $dir 'out') -DataDir $dir -RequireSuccess | Out-Null
    Assert-Picked (Join-Path $dir 'out') 'ubuntu-latest' $l2.name
    Write-Output 'Accepted: success required, and every latest execution succeeded'
    Write-Output 'CI evidence negative controls passed.'
} finally {
    Remove-Item -LiteralPath $root -Recurse -Force
}
