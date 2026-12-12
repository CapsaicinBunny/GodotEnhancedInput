# Compares one platform's benchmark outputs in one directory: candidate-1 and candidate-2 (measured in this run) against
# baseline-1 and baseline-2 (the two runs of a stored earlier measurement), writes comparison.md and results.json there,
# and throws on a correctness or allocation failure of the candidate, or an incomplete or unreadable result. Timing
# changes only warn. With -CandidateOnly it checks the candidate's gates alone. A workload only one side has (added or
# removed since the baseline) is listed, not compared. environment.txt holds the baseline commit (or "none") and the
# candidate commit. The workflow's report job merges every platform's results.json into one summary and one HTML report
# (New-BenchmarkReport.ps1); pass -StepSummary to also write this table to a summary yourself.
param(
    [Parameter(Mandatory)] [string] $Directory,
    [string] $StepSummary,
    [switch] $Diagnostic,
    [switch] $IsolatedLatency,
    [switch] $CandidateOnly
)

$ErrorActionPreference = 'Stop'
$culture = [Globalization.CultureInfo]::InvariantCulture
$runs = if ($CandidateOnly) { @('candidate-1', 'candidate-2') } else { @('baseline-1', 'baseline-2', 'candidate-1', 'candidate-2') }
$results = @{}
$notes = [System.Collections.Generic.List[string]]::new()
$failures = [System.Collections.Generic.List[string]]::new()
$warnings = [System.Collections.Generic.List[string]]::new()
$mode = if ($Diagnostic) { 'tiering-disabled' } elseif ($IsolatedLatency) { 'isolated-latency' } else { 'shared-process' }
$title = if ($Diagnostic) {
    'Runtime benchmark comparison with tiering disabled'
} elseif ($IsolatedLatency) {
    'Wall-clock latency in separate default-JIT processes'
} else {
    'Runtime benchmark comparison'
}
$revisions = @()

try {
    foreach ($run in $runs) {
        $files = @(Get-ChildItem -LiteralPath $Directory -Filter "$run-*.txt")
        if ($files.Count -eq 0) { throw "No results for $run" }
        if ($run -like 'candidate-*') {
            $expected = if ($IsolatedLatency) {
                @('Latency_WallClock-idle', 'Latency_WallClock-steady-motion', 'Latency_WallClock-burst-of-32-key-events', 'Latency_WallClock-context-switch-every-tick')
            } elseif ($Diagnostic) {
                @('Scaling_WithBindings', 'Scaling_WithUsers', 'Latency_EventToAction', 'Latency_WallClock', 'Numeric_Steady')
            } else {
                @('Scaling_WithBindings', 'Scaling_WithUsers', 'ContextSwitch_Recompile', 'Latency_EventToAction', 'Latency_WallClock',
                  'Numeric_Steady', 'Numeric_EventBursts', 'Numeric_RecordingAndReplay', 'Numeric_Profiling', 'Structured_Steady',
                  'XR_PosesAt1kHz', 'Skeletons_TwoHandsAndABodyAt90Hz')
            }
            foreach ($fixture in $expected) {
                $file = Join-Path $Directory "$run-$fixture.txt"
                if (!(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-Item -LiteralPath $file).Length -eq 0) {
                    throw "Missing required fixture $run-$fixture"
                }
            }
        }
        $sameTick = $wallClockCases = 0
        foreach ($line in $files | Get-Content -Encoding utf8) {
            if ($line -notmatch '^(?<name>.*): (?<median>[\d.]+) µs per tick \(.*\), (?<bytes>\d+) bytes per tick$') {
                # Every line a benchmark writes has this shape; anything else (NaN, ∞, another unit) is a broken result,
                # not one to leave out of the comparison.
                if ($line.Trim()) { $failures.Add("Unreadable result line in ${run}: $line") }
                continue
            }
            $name = $Matches.name
            $median = [double]::Parse($Matches.median, $culture)
            $bytes = [long]$Matches.bytes
            $p95 = $p99 = $worst = $missed = $null
            if ($name -match '^(?<name>latency \[.+?\] .+?): median [\d.]+ µs, p95 (?<p95>[\d.]+), p99 (?<p99>[\d.]+), worst (?<worst>[\d.]+)$') {
                $name = $Matches.name
                $p95 = [double]::Parse($Matches.p95, $culture)
                $p99 = [double]::Parse($Matches.p99, $culture)
                $worst = [double]::Parse($Matches.worst, $culture)
            } elseif ($name -match '^latency(?: \[(?<label>initial|warmed)\])?: press to triggered, (?<seen>\d+)/(?<total>\d+) in the same tick;.* p99 (?<p99>[\d.]+) µs') {
                $label = $Matches.label
                $name = if ($label) { "Event to action visibility ($label)" } else { 'Event to action visibility' }
                $missed = [int]$Matches.total - [int]$Matches.seen
                $p99 = [double]::Parse($Matches.p99, $culture)
                $sameTick++
            } elseif ($name -match '^(?<name>latency \[.+?\]): (?<missed>\d+)/\d+ missed updates') {
                $name = "$($Matches.name) pressed tick"
                $missed = [int]$Matches.missed
                $median = $null
                $wallClockCases++
            } else {
                $name = $name -replace ' \([\d.]+ (ns per binding|µs per user)\)', ''
                $name = $name -replace ', \d+ bytes per committed snapshot', ''
            }
            # The baseline's own gates were checked when it was measured.
            if ($null -ne $missed -and $missed -lt 0) { throw "Invalid negative missed count for $name" }
            if ($missed -gt 0 -and $run -like 'candidate-*') { $failures.Add("$run missed $missed updates in $name") }
            if (!$results.ContainsKey($name)) { $results[$name] = @{} }
            if ($results[$name].ContainsKey($run)) { throw "Duplicate result for $name in $run" }
            $results[$name][$run] = @{ Median = $median; P95 = $p95; P99 = $p99; Worst = $worst; Bytes = $bytes; Missed = $missed }
        }
        if ($run -like 'candidate-*') {
            if ((!$IsolatedLatency -and $sameTick -lt 1) -or $wallClockCases -ne 4) { throw "Incomplete latency results for $run" }
            foreach ($workload in @('idle', 'steady motion', 'burst of 32 key events', 'context switch every tick')) {
                foreach ($stage in @('intake', 'event to Started callback', 'tick (evaluation + dispatch)', 'frame publication', 'pressed tick')) {
                    $key = "latency [$workload] $stage"
                    if (!$results.ContainsKey($key) -or !$results[$key].ContainsKey($run)) { throw "Missing $key in $run" }
                }
            }
        }
    }

    $revisions = @(Get-Content -LiteralPath (Join-Path $Directory 'environment.txt') -TotalCount 2)
    if ($revisions.Count -ne 2) { throw 'Missing baseline or candidate commit information' }

    foreach ($name in $results.Keys) {
        $row = $results[$name]
        # Each side's two runs must agree on what they measured; the sides may differ when workloads were added or removed.
        if ($row.ContainsKey('candidate-1') -ne $row.ContainsKey('candidate-2')) { throw "Incomplete candidate results for $name" }
        if (!$CandidateOnly -and $row.ContainsKey('baseline-1') -ne $row.ContainsKey('baseline-2')) { throw "Incomplete baseline results for $name" }
        if ($CandidateOnly) { continue }
        if (!$row.ContainsKey('baseline-1')) { $notes.Add("New since the baseline (not compared): $name"); continue }
        if (!$row.ContainsKey('candidate-1')) { $notes.Add("Only in the baseline (not compared): $name"); continue }
        $a, $b, $c, $d = $row['baseline-1'], $row['baseline-2'], $row['candidate-1'], $row['candidate-2']
        foreach ($metric in @('Median', 'P95', 'P99')) {
            if ($a[$metric] -gt 0 -and $b[$metric] -gt 0 -and $null -ne $c[$metric] -and $null -ne $d[$metric] -and
                [math]::Min($c[$metric], $d[$metric]) -gt [math]::Max($a[$metric], $b[$metric]) * 1.10) {
                $warnings.Add("$name $metric exceeded the slower baseline by over 10% in both candidate runs.")
            }
        }
    }

    if (!$IsolatedLatency) {
        if (!$results.ContainsKey('numeric steady')) { throw 'Missing numeric steady-state allocation results' }
        $steady = $results['numeric steady']
        if (!$steady.ContainsKey('candidate-1')) { throw 'Missing numeric steady-state allocation results' }
        if (!$Diagnostic -and $steady['candidate-1'].Bytes -gt 0 -and $steady['candidate-2'].Bytes -gt 0) {
            $failures.Add('Both candidate runs allocated in the warmed numeric steady-state fixture.')
        }
    }
} catch {
    $failures.Add($_.Exception.Message)
}

# Machine-readable results for the report job, written whatever happened above so a failure still shows what ran.
$workloads = foreach ($name in ($results.Keys | Sort-Object)) {
    $perRun = [ordered]@{}
    foreach ($run in $runs) {
        if ($results[$name].ContainsKey($run)) {
            $r = $results[$name][$run]
            $perRun[$run] = [ordered]@{ median = $r.Median; p95 = $r.P95; p99 = $r.P99; worst = $r.Worst; bytes = $r.Bytes; missed = $r.Missed }
        }
    }
    [ordered]@{ name = $name; runs = $perRun }
}
[ordered]@{
    schema = 1
    mode = $mode
    title = $title
    candidateOnly = [bool]$CandidateOnly
    baseline = if ($revisions.Count -ge 1 -and $revisions[0] -ne 'none') { $revisions[0] } else { $null }
    candidate = if ($revisions.Count -ge 2) { $revisions[1] } else { $null }
    workloads = @($workloads)
    warnings = @($warnings)
    failures = @($failures)
    notes = @($notes)
} | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $Directory 'results.json') -Encoding utf8

function Format-Range($first, $second) {
    if ($null -eq $first -or $null -eq $second) { return '—' }
    if ($first -eq $second) { return "$first" }
    return "$([math]::Min($first, $second))–$([math]::Max($first, $second))"
}

$report = [System.Collections.Generic.List[string]]::new()
$report.AddRange([string[]]@(
    "## $title", '',
    "Baseline $($revisions[0]) and candidate $($revisions[1])", '',
    'Ranges show both runs. Times are in µs. Allocation shows the larger reported B/tick.',
    'Pressed-tick allocation is a per-sample maximum. The other allocation rows are per-tick averages.', '',
    '| Workload | Baseline median | Candidate median | Baseline p95 / p99 | Candidate p95 / p99 | Worst baseline → candidate | Allocated baseline → candidate | Missed baseline → candidate |',
    '| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |'
))
foreach ($name in ($results.Keys | Sort-Object)) {
    $row = $results[$name]
    $a, $b, $c, $d = $row['baseline-1'], $row['baseline-2'], $row['candidate-1'], $row['candidate-2']
    if ($null -eq $a) { $a = $b = @{} }
    if ($null -eq $c) { $c = $d = @{} }
    $baseTime = Format-Range $a.Median $b.Median
    $newTime = Format-Range $c.Median $d.Median
    $baseTail = "$(Format-Range $a.P95 $b.P95) / $(Format-Range $a.P99 $b.P99)"
    $newTail = "$(Format-Range $c.P95 $d.P95) / $(Format-Range $c.P99 $d.P99)"
    $worst = "$(Format-Range $a.Worst $b.Worst) → $(Format-Range $c.Worst $d.Worst)"
    $bytes = "$(if ($null -ne $a.Bytes) { [math]::Max($a.Bytes, $b.Bytes) } else { '—' }) → $(if ($null -ne $c.Bytes) { [math]::Max($c.Bytes, $d.Bytes) } else { '—' })"
    $missed = if ($null -eq $a.Missed -and $null -eq $c.Missed) { '—' } else { "$($a.Missed + $b.Missed) → $($c.Missed + $d.Missed)" }
    $report.Add("| $name | $baseTime | $newTime | $baseTail | $newTail | $worst | $bytes | $missed |")
}
if ($warnings.Count -gt 0) {
    $report.AddRange([string[]]@('', '### Timing warnings', ''))
    foreach ($warning in $warnings) {
        Write-Output "::warning::$warning"
        $report.Add("- $warning")
    }
}
if ($failures.Count -gt 0) {
    $report.AddRange([string[]]@('', '### Correctness and allocation failures', ''))
    foreach ($failure in $failures) { $report.Add("- $failure") }
}
$report | Set-Content -LiteralPath (Join-Path $Directory 'comparison.md') -Encoding utf8
if ($StepSummary) { $report | Add-Content -LiteralPath $StepSummary -Encoding utf8 }
if ($failures.Count -gt 0) { throw ($failures -join [Environment]::NewLine) }
