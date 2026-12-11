param(
    [Parameter(Mandatory)] [string] $Directory,
    [string] $StepSummary = $env:GITHUB_STEP_SUMMARY,
    [switch] $Diagnostic,
    [switch] $IsolatedLatency
)

$ErrorActionPreference = 'Stop'
$culture = [Globalization.CultureInfo]::InvariantCulture
$runs = @('baseline-1', 'baseline-2', 'candidate-1', 'candidate-2')
$results = @{}
$failures = [System.Collections.Generic.List[string]]::new()
$warnings = [System.Collections.Generic.List[string]]::new()

foreach ($run in $runs) {
    $files = @(Get-ChildItem -LiteralPath $Directory -Filter "$run-*.txt")
    $sameTick = $wallClockCases = 0
    foreach ($line in $files | Get-Content -Encoding utf8) {
        if ($line -notmatch '^(?<name>.*): (?<median>[\d.]+) µs per tick \(.*\), (?<bytes>\d+) bytes per tick$') { continue }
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
        if ($missed -gt 0) { $failures.Add("$run missed $missed updates in $name") }
        if (!$results.ContainsKey($name)) { $results[$name] = @{} }
        if ($results[$name].ContainsKey($run)) { throw "Duplicate result for $name in $run" }
        $results[$name][$run] = @{ Median = $median; P95 = $p95; P99 = $p99; Worst = $worst; Bytes = $bytes; Missed = $missed }
    }
    if ((!$IsolatedLatency -and $sameTick -lt 1) -or $wallClockCases -ne 4) { throw "Incomplete latency results for $run" }
}

function Format-Range($first, $second) {
    if ($null -eq $first -or $null -eq $second) { return '—' }
    if ($first -eq $second) { return "$first" }
    return "$([math]::Min($first, $second))–$([math]::Max($first, $second))"
}

$revisions = @(Get-Content -LiteralPath (Join-Path $Directory 'environment.txt') -TotalCount 2)
if ($revisions.Count -ne 2) { throw 'Missing baseline or candidate commit information' }
$report = [System.Collections.Generic.List[string]]::new()
$title = if ($Diagnostic) {
    '## Runtime benchmark comparison with tiering disabled'
} elseif ($IsolatedLatency) {
    '## Wall-clock latency in separate default-JIT processes'
} else {
    '## Runtime benchmark comparison'
}
$report.AddRange([string[]]@(
    $title, '',
    "Baseline $($revisions[0]) and candidate $($revisions[1])", '',
    'Ranges show both runs. Times are in µs. Allocation shows the larger reported B/tick.',
    'Pressed-tick allocation is a per-sample maximum. The other allocation rows are per-tick averages.', '',
    '| Workload | Baseline median | Candidate median | Baseline p95 / p99 | Candidate p95 / p99 | Worst baseline → candidate | Allocated baseline → candidate | Missed baseline → candidate |',
    '| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |'
))

foreach ($name in ($results.Keys | Sort-Object)) {
    $row = $results[$name]
    if ($row.Count -ne $runs.Count) { throw "Incomplete comparison for $name" }
    $a, $b, $c, $d = $row['baseline-1'], $row['baseline-2'], $row['candidate-1'], $row['candidate-2']
    $baseTime = Format-Range $a.Median $b.Median
    $newTime = Format-Range $c.Median $d.Median
    $baseTail = "$(Format-Range $a.P95 $b.P95) / $(Format-Range $a.P99 $b.P99)"
    $newTail = "$(Format-Range $c.P95 $d.P95) / $(Format-Range $c.P99 $d.P99)"
    $worst = "$(Format-Range $a.Worst $b.Worst) → $(Format-Range $c.Worst $d.Worst)"
    $bytes = "$([math]::Max($a.Bytes, $b.Bytes)) → $([math]::Max($c.Bytes, $d.Bytes))"
    $missed = if ($null -eq $a.Missed) { '—' } else { "$($a.Missed + $b.Missed) → $($c.Missed + $d.Missed)" }
    $report.Add("| $name | $baseTime | $newTime | $baseTail | $newTail | $worst | $bytes | $missed |")
    foreach ($metric in @('Median', 'P95', 'P99')) {
        if ($a[$metric] -gt 0 -and [math]::Min($c[$metric], $d[$metric]) -gt [math]::Max($a[$metric], $b[$metric]) * 1.10) {
            $warnings.Add("$name $metric exceeded the slower baseline by over 10% in both candidate runs.")
        }
    }
}

# A chart of each workload's median, candidate against baseline (the mean of each side's two runs): a square for every
# 10 % faster (green) or slower (red), up to ten; a change under 5 % counts as the same. Emoji squares, because a job
# summary shows Markdown but no images or scripts.
function Get-Mean($first, $second) { if ($null -eq $first -or $null -eq $second) { return $null }; return ($first + $second) / 2 }
$changes = foreach ($name in $results.Keys) {
    $row = $results[$name]
    $before = Get-Mean $row['baseline-1'].Median $row['baseline-2'].Median
    $after = Get-Mean $row['candidate-1'].Median $row['candidate-2'].Median
    if ($null -eq $before -or $null -eq $after -or $before -le 0) { continue }
    [pscustomobject]@{ Name = $name; Before = $before; After = $after; Change = $after / $before - 1 }
}
if ($changes) {
    $faster = @($changes | Where-Object Change -le -0.05).Count
    $slower = @($changes | Where-Object Change -ge 0.05).Count
    $glance = [System.Collections.Generic.List[string]]::new()
    $glance.AddRange([string[]]@(
        '### At a glance', '',
        "Median time per workload, candidate against baseline: $faster faster, $slower slower, $(@($changes).Count - $faster - $slower) within 5 %.",
        'Each square is 10 % (at most ten): 🟩 faster, 🟥 slower, ⬜ within 5 %.', '',
        '| Workload | Baseline → candidate (µs) | Change | |',
        '| --- | ---: | ---: | --- |'
    ))
    foreach ($item in ($changes | Sort-Object Change)) {
        $percent = [math]::Round($item.Change * 100)
        $squares = [math]::Min(10, [math]::Max(1, [math]::Round([math]::Abs($item.Change) * 10)))
        $bar = if ([math]::Abs($item.Change) -lt 0.05) { '⬜' } elseif ($item.Change -lt 0) { '🟩' * $squares } else { '🟥' * $squares }
        $sign = if ($percent -gt 0) { '+' } else { '' }
        $times = '{0} → {1}' -f [math]::Round($item.Before, 2).ToString($culture), [math]::Round($item.After, 2).ToString($culture)
        $glance.Add("| $($item.Name) | $times | $sign$percent % | $bar |")
    }
    $glance.AddRange([string[]]@('', '### All measurements', ''))
    $report.InsertRange(4, $glance)   # after the title and the commits, before the full table
}

if (!$IsolatedLatency) {
    if (!$results.ContainsKey('numeric steady')) { throw 'Missing numeric steady-state allocation results' }
    $steady = $results['numeric steady']
    if (!$Diagnostic -and $steady['candidate-1'].Bytes -gt 0 -and $steady['candidate-2'].Bytes -gt 0) {
        $failures.Add('Both candidate runs allocated in the warmed numeric steady-state fixture.')
    }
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
