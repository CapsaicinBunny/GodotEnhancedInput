# Merges every platform's benchmark results (results.json, written by Compare-RuntimeBenchmarks.ps1) into one job
# summary (Markdown) and one self-contained HTML report with a tab per platform. The HTML has no scripts and no external
# files: tabs are CSS, charts are SVG drawn here, so it opens anywhere, including GitHub's in-browser artifact view.
#
#   pwsh New-BenchmarkReport.ps1 -Root <folder holding one folder per platform> -Html report.html -Summary summary.md
#
# Each platform folder (benchmark-raw-<os>, as runtime-benchmarks.yml uploads it) holds:
#   machine.txt, measured.txt     key=value lines: the runner, and the measured revision (sha, tree, ref, fixtures hash)
#   candidate/                    this run's gates alone (results.json, isolated-latency/, tiering-disabled/)
#   vs-main/, vs-release/         baseline.txt (name, ref, sha; skipped=<reason>; incompatible=<what differs> and
#                                 incompatible-keys=<keys> when the stored run is not comparable; missing=true and command=<how to measure
#                                 it> when no stored results exist; run, artifact, exact=true|false when found, and
#                                 source=artifact|archive with archive=<folder> for a committed baseline),
#                                 stored/measured.txt (the stored measurement's revision and runner) and the results.
# A platform folder that holds results.json itself (an older layout) is read as one comparison.
param(
    [Parameter(Mandatory)] [string] $Root,
    [Parameter(Mandatory)] [string] $Html,
    [Parameter(Mandatory)] [string] $Summary,
    [string[]] $ExpectedPlatforms = @('Linux', 'Windows', 'macOS'),
    [string] $RunUrl,
    [string] $RepoUrl
)

$ErrorActionPreference = 'Stop'
$inv = [Globalization.CultureInfo]::InvariantCulture
$Threshold = 0.10   # both candidate runs beyond the slower (faster) baseline by this much: slower (faster)
$NoiseBand = 0.05   # drawn around zero in the charts

$Modes = @(
    @{ Key = 'shared-process'; Path = '.'; Label = 'Shared process'; Note = 'Each fixture in its own process, workloads of a fixture together, default JIT.' }
    @{ Key = 'isolated-latency'; Path = 'isolated-latency'; Label = 'Isolated latency'; Note = 'Each wall-clock latency workload in a fresh default-JIT process.' }
    @{ Key = 'tiering-disabled'; Path = 'tiering-disabled'; Label = 'Tiering disabled'; Note = 'Diagnostic: one fixed JIT tier (DOTNET_TieredCompilation=0). Not a gate for allocation.' }
)
$PlatformStyle = @{
    Linux   = @{ Color = '#0072B2'; Shape = 'circle' }
    Windows = @{ Color = '#E69F00'; Shape = 'square' }
    macOS   = @{ Color = '#CC79A7'; Shape = 'diamond' }
}

function Get-PlatformName([string] $folder) {
    switch -regex ($folder) {
        'self-hosted-(?<label>.+)$' { return "Self-hosted ($($Matches.label))" }
        'ubuntu|linux' { return 'Linux' }
        'windows' { return 'Windows' }
        'macos|osx' { return 'macOS' }
        default { return $folder }
    }
}
function Short([string] $sha) { if ($sha) { $sha.Substring(0, [math]::Min(7, $sha.Length)) } else { '?' } }
function Read-KeyValues([string] $file) {
    $map = [ordered]@{}
    if (Test-Path -LiteralPath $file) {
        foreach ($line in Get-Content -LiteralPath $file -Encoding utf8) {
            if ($line -match '^(?<k>[^=]+)=(?<v>.*)$') { $map[$Matches.k.Trim()] = $Matches.v.Trim() }
        }
    }
    return $map
}
function Read-Modes([string] $dir) {
    $found = @{}
    foreach ($mode in $Modes) {
        $file = Join-Path $dir (Join-Path $mode.Path 'results.json')
        $skip = Join-Path $dir (Join-Path $mode.Path 'not-measured.txt')
        if (Test-Path -LiteralPath $file) { $found[$mode.Key] = Get-Content -LiteralPath $file -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable }
        elseif (Test-Path -LiteralPath $skip) { $found[$mode.Key] = @{ notMeasured = (Get-Content -LiteralPath $skip -Raw).Trim() } }
    }
    return $found
}

# ---- Load ----------------------------------------------------------------------------------------------------------
# $data[platform] = @{ Machine; Measured; Gates = @{ modeKey = results }; Comparisons = @{ key = @{ Info; Stored; Modes } } }
$data = [ordered]@{}
foreach ($platform in $ExpectedPlatforms) { $data[$platform] = @{ Machine = [ordered]@{}; Measured = [ordered]@{}; Gates = @{}; Comparisons = @{} } }
foreach ($folder in Get-ChildItem -LiteralPath $Root -Directory | Sort-Object Name) {
    $entry = @{
        Machine = Read-KeyValues (Join-Path $folder.FullName 'machine.txt')
        Measured = Read-KeyValues (Join-Path $folder.FullName 'measured.txt')
        Gates = Read-Modes (Join-Path $folder.FullName 'candidate')
        Comparisons = @{}
    }
    $dirs = @(Get-ChildItem -LiteralPath $folder.FullName -Directory -Filter 'vs-*')
    if ((Test-Path -LiteralPath (Join-Path $folder.FullName 'results.json')) -and $dirs.Count -eq 0) {
        $entry.Comparisons['baseline'] = @{ Info = [ordered]@{ name = 'baseline' }; Stored = [ordered]@{}; Modes = Read-Modes $folder.FullName }
    }
    foreach ($dir in $dirs) {
        $key = $dir.Name.Substring(3)
        $info = Read-KeyValues (Join-Path $dir.FullName 'baseline.txt')
        if (!$info.Contains('name')) { $info['name'] = $key }
        $entry.Comparisons[$key] = @{ Info = $info; Stored = Read-KeyValues (Join-Path $dir.FullName 'stored/measured.txt'); Modes = Read-Modes $dir.FullName }
    }
    if ($entry.Machine.Count -eq 0 -and $entry.Comparisons.Count -eq 0 -and $entry.Gates.Count -eq 0) { continue }
    $data[(Get-PlatformName $folder.Name)] = $entry
}
$platforms = @($data.Keys)

# What each comparison is (the same on every platform) and how it went on each.
$comparisonInfo = [ordered]@{}
foreach ($platform in $platforms) {
    foreach ($key in $data[$platform].Comparisons.Keys) {
        $info = $data[$platform].Comparisons[$key].Info
        if (!$comparisonInfo.Contains($key)) { $comparisonInfo[$key] = [ordered]@{} }
        foreach ($k in 'name', 'ref', 'sha', 'command', 'measured-is') { if ($info[$k] -and !$comparisonInfo[$key][$k]) { $comparisonInfo[$key][$k] = $info[$k] } }
    }
}
function Get-ComparisonState([string] $platform, [string] $key) {
    $c = $data[$platform].Comparisons[$key]
    if (!$c) { return 'absent' }
    if ($c.Info['incompatible']) { return 'not-comparable' }
    if ($c.Info['skipped']) { return 'skipped' }
    if ($c.Info['missing']) { return 'not-stored' }
    return 'compared'
}
$order = @{ main = 0; release = 1; baseline = 2 }
$comparisonKeys = @($comparisonInfo.Keys | Sort-Object { if ($order.ContainsKey($_)) { $order[$_] } else { 9 } }, { $_ })
function Get-ComparisonLabel([string] $key) {
    $info = $comparisonInfo[$key]
    # The baseline input can name main or the latest release too: say which comparison it is. A full commit id is
    # shortened; the full one is in the stored-measurement row.
    if ($key -eq 'baseline' -and $info['ref']) {
        $ref = if ($info['ref'] -match '^[0-9a-f]{40}$') { "commit $(Short $info['ref'])" } else { $info['ref'] }
        return "$ref (baseline input)"
    }
    if ($info['ref']) { return $info['ref'] }
    return $key
}
# Compared on at least one platform: gets a view. Skipped everywhere (same code, no tag): a note. Not stored somewhere: a prompt.
$measured = @($comparisonKeys | Where-Object { $k = $_; @($platforms | Where-Object { (Get-ComparisonState $_ $k) -eq 'compared' }).Count -gt 0 })
$skippedNotes = @(foreach ($key in $comparisonKeys) {
    if ($measured -contains $key) { continue }
    # Not comparable names what differs on each platform; any other skip has one reason for all.
    $reasons = @($platforms | ForEach-Object {
        $c = $data[$_].Comparisons[$key]
        if ($c -and $c.Info['incompatible']) { "not comparable on $($_) ($($c.Info['incompatible']))" }
        elseif ($c -and $c.Info['skipped']) { $c.Info['skipped'] }
    } | Select-Object -Unique)
    if ($reasons.Count) { "Not compared with $(Get-ComparisonLabel $key): $($reasons -join '; ')." }
})
$prompts = @(foreach ($key in $comparisonKeys) {
    $where = @($platforms | Where-Object { (Get-ComparisonState $_ $key) -eq 'not-stored' })
    if ($where.Count) { @{ Key = $key; Label = Get-ComparisonLabel $key; Sha = $comparisonInfo[$key]['sha']; Platforms = $where; Command = $comparisonInfo[$key]['command'] } }
})

# Why a stored measurement may not compare cleanly with this run on one platform.
function Get-BaselineNotes([string] $platform, [string] $key) {
    $c = $data[$platform].Comparisons[$key]; $here = $data[$platform].Measured
    if (!$c -or (Get-ComparisonState $platform $key) -ne 'compared') { return @() }
    $stored = $c.Stored
    @(
        if ($c.Info['exact'] -eq 'false') { "stale: measured at $(Short $stored['sha']), not $(Short $c.Info['sha'])" }
        if ($stored['cpu'] -and $here['cpu'] -and $stored['cpu'] -ne $here['cpu']) { "different CPU ($($stored['cpu'])): timings not comparable" }
        if ($stored['fixtures'] -and $here['fixtures'] -and $stored['fixtures'] -ne $here['fixtures']) { 'measurement code (fixtures) changed since' }
        if ($stored['dotnet'] -and $here['dotnet'] -and $stored['dotnet'] -ne $here['dotnet']) { ".NET SDK $($stored['dotnet']) then, $($here['dotnet']) now" }
        if ($stored['godot-sdk'] -and $here['godot-sdk'] -and $stored['godot-sdk'] -ne $here['godot-sdk']) { "Godot.NET.Sdk $($stored['godot-sdk']) then, $($here['godot-sdk']) now" }
    )
}
function Get-StoredRunText([string] $platform, [string] $key, [switch] $Markdown) {
    $c = $data[$platform].Comparisons[$key]
    switch (Get-ComparisonState $platform $key) {
        'skipped' { return "not compared: $($c.Info['skipped'])" }
        'not-comparable' { return "not comparable: $($c.Info['incompatible'])" }
        'not-stored' { return 'no stored results' }
        'absent' { return '—' }
    }
    $sha = Short $c.Stored['sha']; $run = $c.Info['run']; $date = $c.Stored['date']
    $runText = if ($run -and $RepoUrl) { if ($Markdown) { "[run $run]($RepoUrl/actions/runs/$run)" } else { "<a href='$(Enc "$RepoUrl/actions/runs/$run")'>run $run</a>" } } elseif ($run) { "run $run" } else { '' }
    $exact = if ($c.Info['exact'] -eq 'true') { 'measured at this commit' } elseif ($c.Info['exact'] -eq 'false') { 'older main commit (this one never measured)' } else { '' }
    $shaText = if ($Markdown) { "``$sha``" } else { "<code>$sha</code>" }
    # Where the stored results came from: the run's artifact, or the committed baseline archive kept after it expired.
    $archive = [string]$c.Info['archive']
    $archiveText = if ($Markdown) { '`' + $archive + '`' } else { '<code>' + (Enc $archive) + '</code>' }
    $source = if ($c.Info['source'] -eq 'archive') { "committed baseline $archiveText" } elseif ($run) { 'stored artifact' } else { '' }
    return (@($shaText, $exact, $source, $runText, $date) | Where-Object { $_ }) -join ' · '
}

# A view is one comparison in one mode: "main/shared-process".
$Views = foreach ($key in $measured) {
    foreach ($mode in $Modes) {
        @{ Key = "$key/$($mode.Key)"; Comparison = $key; Mode = $mode; Label = "against $(Get-ComparisonLabel $key) · $($mode.Label)" }
    }
}
# A mode no platform measured (the fast suite has no tiering-disabled pass) gets no view.
$Views = @($Views | Where-Object { $v = $_; @($platforms | Where-Object { $c = $data[$_].Comparisons[$v.Comparison]; $c -and $c.Modes[$v.Mode.Key] -and $c.Modes[$v.Mode.Key].workloads }).Count -gt 0 })
# The modes this platform's run measured, by its suite.
function Get-ExpectedModes([string] $platform) {
    if ($data[$platform].Measured['suite'] -eq 'fast') { return @($Modes | Where-Object Key -ne 'tiering-disabled') }
    return $Modes
}
function Get-ViewResult([string] $platform, $view) {
    $c = $data[$platform].Comparisons[$view.Comparison]
    if ($c) { return $c.Modes[$view.Mode.Key] }
    return $null
}

# ---- Statistics ----------------------------------------------------------------------------------------------------
# One metric of one workload: the mean of each side's two runs, the change, the range of change the four runs allow,
# and whether both candidate runs sit beyond both baseline runs by the threshold.
function Get-Stat($runs, [string] $metric) {
    $v = [double[]]::new(4)
    $i = 0
    foreach ($run in 'baseline-1', 'baseline-2', 'candidate-1', 'candidate-2') {
        if (!$runs.ContainsKey($run) -or $null -eq $runs[$run][$metric]) { return $null }
        $v[$i++] = [double] $runs[$run][$metric]
    }
    $b1, $b2, $c1, $c2 = $v
    $before = ($b1 + $b2) / 2; $after = ($c1 + $c2) / 2
    if ([double]::IsNaN($before) -or [double]::IsInfinity($before) -or [double]::IsNaN($after) -or [double]::IsInfinity($after)) { return $null }
    $stat = @{ Before = $before; After = $after; Runs = $v; Change = $null; Low = $null; High = $null; Status = 'na' }
    $bLow = [math]::Min($b1, $b2); $bHigh = [math]::Max($b1, $b2); $cLow = [math]::Min($c1, $c2); $cHigh = [math]::Max($c1, $c2)
    if ($bLow -le 0) { return $stat }   # a zero baseline has no meaningful percentage
    $stat.Change = $after / $before - 1
    $stat.Low = $cLow / $bHigh - 1
    $stat.High = $cHigh / $bLow - 1
    $stat.Status = if ($cLow -gt $bHigh * (1 + $Threshold)) { 'slower' } elseif ($cHigh -lt $bLow * (1 - $Threshold)) { 'faster' } else { 'noise' }
    return $stat
}

function Get-Group([string] $name) {
    if ($name -match '^(latency \[[^\]]+\])') { return $Matches[1] }
    if ($name -match '^Event to action') { return 'event to action' }
    if ($name -match '^([^:(]+?)(:| \()') { return $Matches[1].Trim() }
    return $name
}

function Get-Rows($result) {
    if ($null -eq $result) { return @() }
    foreach ($w in $result.workloads) {
        $runs = $w.runs
        $row = [ordered]@{
            Name = $w.name; Group = Get-Group $w.name; Runs = $runs
            Median = Get-Stat $runs 'median'; P95 = Get-Stat $runs 'p95'; P99 = Get-Stat $runs 'p99'
            BytesBefore = $null; BytesAfter = $null; MissedBefore = $null; MissedAfter = $null
        }
        $bytes = foreach ($run in 'baseline-1', 'baseline-2', 'candidate-1', 'candidate-2') { if ($runs.ContainsKey($run)) { $runs[$run].bytes } else { $null } }
        if ($null -ne $bytes[0] -and $null -ne $bytes[1]) { $row.BytesBefore = [math]::Max([long]$bytes[0], [long]$bytes[1]) }
        if ($null -ne $bytes[2] -and $null -ne $bytes[3]) { $row.BytesAfter = [math]::Max([long]$bytes[2], [long]$bytes[3]) }
        $missed = foreach ($run in 'baseline-1', 'baseline-2', 'candidate-1', 'candidate-2') { if ($runs.ContainsKey($run)) { $runs[$run].missed } else { $null } }
        if ($null -ne $missed[0]) { $row.MissedBefore = [int]$missed[0] + [int]$missed[1] }
        if ($null -ne $missed[2]) { $row.MissedAfter = [int]$missed[2] + [int]$missed[3] }
        $statuses = @($row.Median, $row.P95, $row.P99) | Where-Object { $_ } | ForEach-Object Status
        $row.Status = if ($row.MissedAfter -gt 0) { 'failed' }
            elseif ($statuses -contains 'slower') { 'slower' }
            elseif ($row.Median -and $row.Median.Status -eq 'faster') { 'faster' }
            elseif ($statuses -contains 'noise' -or $statuses -contains 'faster') { 'noise' }
            else { 'na' }
        [pscustomobject] $row
    }
}

# This run's own measurements (candidate/, one mode), whatever the baselines: what a platform shows when nothing compares
# (the measured revision is the same code as main and the release, or no comparable stored run exists).
function Get-OwnRows([string] $platform, [string] $modeKey) {
    $result = $data[$platform].Gates[$modeKey]
    if ($null -eq $result -or $result.notMeasured) { return @() }
    foreach ($w in $result.workloads) {
        $runs = @(foreach ($run in 'candidate-1', 'candidate-2') { if ($w.runs.ContainsKey($run)) { $w.runs[$run] } })
        $value = { param($metric) $v = @($runs | ForEach-Object { $_[$metric] } | Where-Object { $null -ne $_ }); if ($v.Count) { [double[]]$v } else { $null } }
        $bytes = @($runs | ForEach-Object { $_['bytes'] } | Where-Object { $null -ne $_ })
        $missed = @($runs | ForEach-Object { $_['missed'] } | Where-Object { $null -ne $_ })
        [pscustomobject]@{
            Name = $w.name; Group = Get-Group $w.name
            Median = & $value 'median'; P95 = & $value 'p95'; P99 = & $value 'p99'
            Bytes = if ($bytes.Count) { [long[]]$bytes } else { $null }
            Missed = if ($missed.Count) { [long[]]$missed } else { $null }
        }
    }
}
# Both runs of one metric, as "1,234 / 1,240" (µs), or of a count, as "0 / 0".
function Format-Runs($values) {
    if ($null -eq $values) { return '—' }
    return (@($values | ForEach-Object { Format-Us $_ }) -join ' / ')
}
function Format-Counts($values) {
    if ($null -eq $values) { return '—' }
    return (@($values | ForEach-Object { $_.ToString('#,0', $inv) }) -join ' / ')
}
$ownModes = @{}
foreach ($platform in $platforms) {
    $ownModes[$platform] = @($Modes | Where-Object { @(Get-OwnRows $platform $_.Key).Count -gt 0 })
}

$rows = @{}
foreach ($platform in $platforms) {
    $rows[$platform] = @{}
    foreach ($view in $Views) { $rows[$platform][$view.Key] = @(Get-Rows (Get-ViewResult $platform $view)) }
}

function Get-PlatformState([string] $platform) {
    # Gate failures of this run (candidate/) first, then comparison failures not already listed (the same candidate check
    # runs in every comparison).
    $seen = [System.Collections.Generic.HashSet[string]]::new()
    $failures = [System.Collections.Generic.List[string]]::new()
    foreach ($mode in $Modes) {
        $r = $data[$platform].Gates[$mode.Key]
        if ($r) { foreach ($f in $r.failures) { if ($seen.Add($f)) { $failures.Add("$($mode.Label): $f") } } }
    }
    foreach ($view in $Views) {
        $r = Get-ViewResult $platform $view
        if ($r) { foreach ($f in $r.failures) { if ($seen.Add($f)) { $failures.Add("$($view.Label): $f") } } }
    }
    $missing = @(
        foreach ($mode in Get-ExpectedModes $platform) { if (!$data[$platform].Gates[$mode.Key]) { "this run's gates · $($mode.Label)" } }
        $expected = @(Get-ExpectedModes $platform | ForEach-Object Key)
        foreach ($view in $Views) { if ((Get-ComparisonState $platform $view.Comparison) -eq 'compared' -and $expected -contains $view.Mode.Key -and !(Get-ViewResult $platform $view)) { $view.Label } }
    )
    $warnings = @(foreach ($view in $Views) { $r = Get-ViewResult $platform $view; if ($r) { $r.warnings } })
    $counts = @{}
    foreach ($key in $measured) {
        $shared = $rows[$platform]["$key/shared-process"]
        $counts[$key] = @{
            State = Get-ComparisonState $platform $key
            Slower = @($shared | Where-Object Status -eq 'slower').Count
            Faster = @($shared | Where-Object Status -eq 'faster').Count
            Noise = @($shared | Where-Object Status -eq 'noise').Count
        }
    }
    $nothing = $data[$platform].Gates.Count -eq 0 -and @($Views | Where-Object { Get-ViewResult $platform $_ }).Count -eq 0
    @{
        Missing = $missing; Failures = @($failures); Warnings = $warnings; Counts = $counts
        State = if ($nothing) { 'missing' } elseif ($failures.Count -gt 0 -or $missing.Count -gt 0) { 'failed' } elseif ($warnings.Count -gt 0) { 'warned' } else { 'passed' }
    }
}
$state = @{}
foreach ($platform in $platforms) { $state[$platform] = Get-PlatformState $platform }

# A newer baseline being slower than an older measured revision is a regression of that baseline: said in the headline,
# since the measured revision's own result (passed) would otherwise read as good news about it.
$baselineRegressions = @(foreach ($key in $measured) {
    if ($comparisonInfo[$key]['measured-is'] -ne 'older') { continue }
    $n = ($platforms | ForEach-Object { $state[$_].Counts[$key].Faster } | Measure-Object -Sum).Sum
    if ($n) { @{ Key = $key; Count = $n } }
})
$candidateSha = @($platforms | ForEach-Object { $data[$_].Measured['sha'] } | Where-Object { $_ } | Select-Object -Unique)
$candidateRef = @($platforms | ForEach-Object { $data[$_].Measured['ref'] } | Where-Object { $_ } | Select-Object -Unique) -join ', '
# The measured revision by name everywhere, so no table leaves the reader to work out which side is which.
$candidateName = if ($candidateRef) { $candidateRef } elseif ($candidateSha.Count) { Short ($candidateSha -join ',') } else { 'the measured revision' }
# Which way one comparison runs: the measured revision is newer than, older than, or diverged from the stored one.
function Get-Relation([string] $key) { $comparisonInfo[$key]['measured-is'] }
function Get-DirectionText([string] $key) {
    $base = Get-ComparisonLabel $key
    $text = "Percentages are $candidateName relative to $($base): ▲ slower means $candidateName took longer than $base, ▼ faster means it took less time."
    switch (Get-Relation $key) {
        'older' { $text += " $candidateName is OLDER than $($base): ▼ faster here means $base became slower since $candidateName (a regression of $base), not an improvement." }
        'diverged' { $text += " Neither revision contains the other: a difference is not a change made by either one alone." }
        'unknown' { $text += " Which of the two is newer could not be determined." }
    }
    return $text
}
$overall = if (@($platforms | Where-Object { $state[$_].State -in 'failed', 'missing' }).Count) { 'failed' }
    elseif (@($platforms | Where-Object { $state[$_].State -eq 'warned' }).Count) { 'warned' } else { 'passed' }

# ---- Formatting ----------------------------------------------------------------------------------------------------
function Format-Us($v) {
    if ($null -eq $v) { return '—' }
    $v = [double]$v
    if ($v -lt 10) { return $v.ToString('0.00', $inv) }
    if ($v -lt 100) { return $v.ToString('0.0', $inv) }
    return $v.ToString('#,0', $inv)
}
function Format-Pct($v) {
    if ($null -eq $v) { return '—' }
    $p = [math]::Round($v * 100)
    if ($p -gt 0) { return "+$p %" } elseif ($p -lt 0) { return "−$([math]::Abs($p)) %" } else { return '0 %' }
}
function Format-Bytes($before, $after) {
    if ($null -eq $before -and $null -eq $after) { return '—' }
    if ($before -eq $after) { return "$after" }
    return "$before → $after"
}
function Get-Squares($stat) {
    if ($null -eq $stat -or $null -eq $stat.Change) { return '' }
    $n = [math]::Min(5, [math]::Max(1, [math]::Ceiling([math]::Abs($stat.Change) * 10)))
    switch ($stat.Status) { 'slower' { '🟥' * $n } 'faster' { '🟩' * $n } default { '⬜' } }
}
$StatusText = @{ slower = '▲ slower'; faster = '▼ faster'; noise = '≈ within noise'; failed = '✖ failed'; na = '— not comparable' }
$StateText = @{ passed = '✅ passed'; warned = '⚠️ performance warning'; failed = '❌ failed'; missing = '❌ no results' }
# How one comparison went on one platform, in the words the summary and the report share.
function Get-ComparisonCell([string] $platform, [string] $key) {
    $c = $state[$platform].Counts[$key]
    switch ($c.State) {
        'compared' { return "$($c.Slower) / $($c.Faster) / $($c.Noise)" }
        'not-comparable' { return "≠ not comparable ($($data[$platform].Comparisons[$key].Info['incompatible-keys']))" }
        'not-stored' { return '∅ missing baseline' }
        'skipped' { return 'same code' }
        default { return '—' }
    }
}
$StatusLegend = 'Result: ✅ passed (the measured revision''s correctness and allocation gates passed) · ⚠️ performance warning (gates passed; the measured revision is over 10 % slower than a comparable baseline on a timing) · ❌ failed (a gate failed, or the measured revision''s results are missing: the job failed or was cancelled). Comparisons: slower / faster / noise counts, ≠ not comparable (the stored baseline ran on a different CPU, SDK or measurement code: timings are not compared, gates still are), ∅ missing baseline (no stored measurement yet), same code (nothing to compare).'
function Enc([string] $s) { [System.Net.WebUtility]::HtmlEncode($s) }
function Format-MdCell([string] $s) { $s -replace '\|', '\|' }
function Get-BaselineText([string] $key, [switch] $Markdown) {
    $label = Get-ComparisonLabel $key; $sha = Short $comparisonInfo[$key]['sha']
    # Only a newer measured revision is "a change" on top of its baseline.
    $what = if ((Get-Relation $key) -eq 'newer') { switch ($key) { 'main' { 'what this change does' } 'release' { 'change since the latest release' } default { 'change since it' } } }
        elseif ((Get-Relation $key) -eq 'older') { "newer than $candidateName" } else { '' }
    if ($Markdown) { return "**$label** ``$sha``$(if ($what) { " ($what)" })" }
    return "<b>$(Enc $label)</b> <code>$sha</code>$(if ($what) { " <span class='muted'>($what)</span>" })"
}

# Every comparison here is with a measurement from another runner session; only Controlled benchmarks measures both
# revisions on one runner, alternating (ABBA). Equivalent measurement code is not evidence of equivalent runtime behavior.
$KindText = '**Kind of comparison: stored historical.** Each baseline was measured in an earlier runner session (a stored artifact, or a committed baseline archive), not alongside this run, so runner hardware and load can differ even with the same CPU model. It can show that something may have changed, not what caused it: attribute a change with the Controlled benchmarks workflow (both revisions on one runner, alternating). The same measurement code on both sides makes the numbers comparable, not the runtime behavior of the two revisions the same.'

# ---- Markdown summary ----------------------------------------------------------------------------------------------
$md = [System.Collections.Generic.List[string]]::new()
$headline = switch ($overall) { 'failed' { '❌ a correctness gate failed or results are missing' } 'warned' { "⚠️ $candidateName over 10 % slower than a baseline on some timings (see below)" } default { "✅ no failures; $candidateName nowhere over 10 % slower than a baseline" } }
foreach ($b in $baselineRegressions) { $headline += " · ⚠️ $(Get-ComparisonLabel $b.Key) is over 10 % slower than the older $candidateName on $($b.Count) timing(s)" }
if ($prompts.Count) { $headline += ' · ⚠️ baselines without stored results' }
$md.Add("## Runtime benchmarks: $headline")
$md.Add('')
$md.Add("Measured ``$(Short ($candidateSha -join ','))``$(if ($candidateRef) { " ($(Format-MdCell $candidateRef))" }) twice on each platform$(if ($measured.Count) { ", compared with stored measurements of $(($measured | ForEach-Object { Get-BaselineText $_ -Markdown }) -join ' and ')" }).")
$md.Add('')
$md.Add($KindText)
foreach ($key in $measured) { $md.Add(''); $md.Add("**Direction, against $(Format-MdCell (Get-ComparisonLabel $key))**: $(Format-MdCell (Get-DirectionText $key))") }
foreach ($note in $skippedNotes) { $md.Add(''); $md.Add($note) }
if ($prompts.Count) {
    $md.Add('')
    $md.Add('### ⚠️ Baselines without stored results')
    $md.Add('')
    $md.Add('These were not compared. Measure each once (from the Actions tab: Runtime benchmarks › Run workflow, or the command), then re-run this workflow:')
    $md.Add('')
    foreach ($p in $prompts) { $md.Add("- **$(Format-MdCell $p.Label)** ``$(Short $p.Sha)`` on $($p.Platforms -join ', '): ``$($p.Command)``") }
}
$md.Add('')
$countHeads = ($measured | ForEach-Object { "Against $(Get-ComparisonLabel $_): slower / faster / noise" }) -join ' | '
$md.Add("| Platform | Result |$(if ($measured.Count) { " $countHeads |" }) Runner |")
$md.Add("| --- | --- |$(' ---: |' * $measured.Count) --- |")
foreach ($platform in $platforms) {
    $s = $state[$platform]; $m = $data[$platform].Machine
    $runner = @($m['cpu'], $m['arch'], $(if ($m['cores']) { "$($m['cores']) cores" })) | Where-Object { $_ }
    $counts = ($measured | ForEach-Object { Format-MdCell (Get-ComparisonCell $platform $_) }) -join ' | '
    $md.Add("| $platform | $($StateText[$s.State]) |$(if ($measured.Count) { " $counts |" }) $(Format-MdCell ($runner -join ', ')) |")
}
$md.Add('')
$md.Add($StatusLegend)
if ($measured.Count) {
    $md.Add('')
    $md.Add('| Platform | Against | Stored measurement | Notes |')
    $md.Add('| --- | --- | --- | --- |')
    foreach ($platform in $platforms) {
        foreach ($key in $measured) {
            $notes = Get-BaselineNotes $platform $key
            $md.Add("| $platform | $(Format-MdCell (Get-ComparisonLabel $key)) | $(Get-StoredRunText $platform $key -Markdown) | $(if ($notes) { '⚠️ ' + (Format-MdCell ($notes -join '; ')) } else { '' }) |")
        }
    }
    $md.Add('')
    $md.Add("🟥 slower / 🟩 faster: both runs of $candidateName beyond both stored baseline runs by over $([math]::Round($Threshold * 100)) %; each square is 10 % (at most five). ⬜ within noise. Percentages compare the mean of two runs on each side. The baseline was measured in an earlier run, so runner hardware can differ: check the notes.")
}

function Add-CrossPlatformTable([string] $viewKey, [string] $metric) {
    $names = [System.Collections.Generic.SortedSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($platform in $platforms) { foreach ($r in $rows[$platform][$viewKey]) { if ($r.$metric -and $null -ne $r.$metric.Change) { [void]$names.Add($r.Name) } } }
    if ($names.Count -eq 0) { $md.Add(''); $md.Add('_No comparable results._'); return }
    $md.Add('')
    $md.Add("| Workload | $($platforms -join ' | ') |")
    $md.Add("| --- |$(' ---: |' * $platforms.Count)")
    foreach ($name in $names) {
        $cells = foreach ($platform in $platforms) {
            $r = $rows[$platform][$viewKey] | Where-Object Name -eq $name | Select-Object -First 1
            if (!$r -or !$r.$metric -or $null -eq $r.$metric.Change) { '—' }
            else { "$(Get-Squares $r.$metric) $(Format-Pct $r.$metric.Change)".Trim() }
        }
        $md.Add("| $(Format-MdCell $name) | $($cells -join ' | ') |")
    }
}

foreach ($key in $measured) {
    $label = Get-ComparisonLabel $key
    $md.Add('')
    $md.Add("### Median time of $(Format-MdCell $candidateName) against $label (shared process)")
    $md.Add('')
    $md.Add((Format-MdCell (Get-DirectionText $key)))
    Add-CrossPlatformTable "$key/shared-process" 'Median'
    foreach ($extra in @(@{ Mode = 'isolated-latency'; Metric = 'Median'; Title = 'isolated latency, median' }, @{ Mode = 'isolated-latency'; Metric = 'P99'; Title = 'isolated latency, p99' }, @{ Mode = 'shared-process'; Metric = 'P99'; Title = 'shared process, p99' }, @{ Mode = 'tiering-disabled'; Metric = 'Median'; Title = 'tiering disabled (diagnostic), median' })) {
        $md.Add('')
        $md.Add("<details><summary><b>Against $label</b>: $($extra.Title), all platforms</summary>")
        Add-CrossPlatformTable "$key/$($extra.Mode)" $extra.Metric
        $md.Add('')
        $md.Add('</details>')
    }
}

# Largest slowdowns and speedups of the measured revision across every platform, comparison and mode, with absolute times for scale.
$ranked = foreach ($platform in $platforms) {
    foreach ($view in $Views) {
        foreach ($r in $rows[$platform][$view.Key]) {
            foreach ($metric in 'Median', 'P95', 'P99') {
                $s = $r.$metric
                if ($s -and $s.Status -in 'slower', 'faster') {
                    [pscustomobject]@{ Platform = $platform; Against = Get-ComparisonLabel $view.Comparison; Mode = $view.Mode.Label; Name = $r.Name; Metric = $metric.ToLowerInvariant(); Stat = $s }
                }
            }
        }
    }
}
# Named by what was measured against what: an older revision being faster is a slowdown of the baseline, not a gain.
$rankLists = @(@{ Title = "Where $candidateName is slower than the baseline"; Status = 'slower'; Desc = $true }, @{ Title = "Where $candidateName is faster than the baseline"; Status = 'faster'; Desc = $false })
foreach ($list in $rankLists) {
    $items = @($ranked | Where-Object { $_.Stat.Status -eq $list.Status } | Sort-Object { $_.Stat.Change } -Descending:$list.Desc | Select-Object -First 8)
    if ($items.Count -eq 0) { continue }
    $md.Add('')
    $md.Add("### $($list.Title)")
    $md.Add('')
    $md.Add("| | Platform | Against (baseline) | Mode | Workload | Metric | Baseline → $(Format-MdCell $candidateName) (µs) |")
    $md.Add('| ---: | --- | --- | --- | --- | --- | ---: |')
    foreach ($i in $items) {
        $md.Add("| $(Format-Pct $i.Stat.Change) | $($i.Platform) | $(Format-MdCell $i.Against) | $($i.Mode) | $(Format-MdCell $i.Name) | $($i.Metric) | $(Format-Us $i.Stat.Before) → $(Format-Us $i.Stat.After) |")
    }
}

$problems = @(foreach ($platform in $platforms) {
    $s = $state[$platform]
    foreach ($m in $s.Missing) { "- **$platform**: no results for $m (the job failed or was cancelled before comparing)." }
    foreach ($f in $s.Failures) { "- **$platform**: $f" }
})
if ($problems) {
    $md.Add('')
    $md.Add('### Failures')
    $md.Add('')
    foreach ($p in $problems) { $md.Add((Format-MdCell $p)) }
}

foreach ($platform in $platforms) {
    $md.Add('')
    $md.Add("<details><summary><b>$platform</b>: every measurement</summary>")
    foreach ($mode in $ownModes[$platform]) {
        $md.Add('')
        $md.Add("**$(Format-MdCell $candidateName) (measured) · $($mode.Label)**: $($mode.Note) Both runs, separated by /.")
        $md.Add('')
        $md.Add('| Workload | Median (µs) | p95 | p99 | Allocated (B) | Missed |')
        $md.Add('| --- | ---: | ---: | ---: | ---: | ---: |')
        foreach ($r in (Get-OwnRows $platform $mode.Key | Sort-Object Group, Name)) {
            $md.Add("| $(Format-MdCell $r.Name) | $(Format-Runs $r.Median) | $(Format-Runs $r.P95) | $(Format-Runs $r.P99) | $(Format-Counts $r.Bytes) | $(Format-Counts $r.Missed) |")
        }
    }
    if (!$ownModes[$platform].Count -and !$Views.Count) { $md.Add(''); $md.Add('_No results._') }
    foreach ($view in $Views) {
        $list = $rows[$platform][$view.Key]
        $md.Add('')
        $md.Add("**$(Format-MdCell ($view.Label.Substring(0, 1).ToUpperInvariant() + $view.Label.Substring(1)))**: $($view.Mode.Note)")
        if ($list.Count -eq 0) { $md.Add(''); $md.Add('_No results._'); continue }
        $md.Add('')
        $md.Add("| Workload | Median (µs), baseline → $(Format-MdCell $candidateName) | p95 | p99 | Allocated (B) | Missed | $(Format-MdCell $candidateName) is |")
        $md.Add('| --- | ---: | ---: | ---: | ---: | ---: | --- |')
        foreach ($r in $list) {
            $cell = { param($s) if ($s) { "$(Format-Us $s.Before) → $(Format-Us $s.After) ($(Format-Pct $s.Change))" } else { '—' } }
            $missed = if ($null -ne $r.MissedBefore) { "$($r.MissedBefore) → $($r.MissedAfter)" } else { '—' }
            $md.Add("| $(Format-MdCell $r.Name) | $(& $cell $r.Median) | $(& $cell $r.P95) | $(& $cell $r.P99) | $(Format-Bytes $r.BytesBefore $r.BytesAfter) | $missed | $($StatusText[$r.Status]) |")
        }
    }
    $md.Add('')
    $md.Add('</details>')
}
$md | Set-Content -LiteralPath $Summary -Encoding utf8

# ---- SVG charts ----------------------------------------------------------------------------------------------------
function Format-Num([double] $v) { $v.ToString('0.##', $inv) }
function Get-Scale([double[]] $values) {
    $m = ($values | ForEach-Object { [math]::Abs($_) } | Measure-Object -Maximum).Maximum
    foreach ($step in 0.15, 0.25, 0.5, 1.0) { if ($m -le $step) { return $step } }
    return 1.0
}
function Get-Marker([string] $platform, [double] $x, [double] $y) {
    $style = $PlatformStyle[$platform]; if (!$style) { $style = @{ Color = '#555'; Shape = 'circle' } }
    switch ($style.Shape) {
        'square' { "<rect x='$(Format-Num ($x - 4.5))' y='$(Format-Num ($y - 4.5))' width='9' height='9' fill='$($style.Color)'/>" }
        'diamond' { "<path d='M$(Format-Num $x) $(Format-Num ($y - 6))L$(Format-Num ($x + 6)) $(Format-Num $y)L$(Format-Num $x) $(Format-Num ($y + 6))L$(Format-Num ($x - 6)) $(Format-Num $y)Z' fill='$($style.Color)'/>" }
        default { "<circle cx='$(Format-Num $x)' cy='$(Format-Num $y)' r='5' fill='$($style.Color)'/>" }
    }
}
function Get-Label([string] $text, [int] $max = 58) { if ($text.Length -le $max) { return $text }; return $text.Substring(0, $max - 1) + '…' }

# Grid shared by both change charts: noise band, threshold lines, zero line and the percentage axis.
function Get-ChangeAxes([double] $plotX, [double] $plotW, [double] $top, [double] $bottom, [double] $scale) {
    $x = { param($v) $plotX + $plotW / 2 + [math]::Max(-$scale, [math]::Min($scale, $v)) / $scale * $plotW / 2 }
    $sb = [Text.StringBuilder]::new()
    [void]$sb.Append("<rect class='band' x='$(Format-Num (& $x (-$NoiseBand)))' y='$top' width='$(Format-Num ((& $x $NoiseBand) - (& $x (-$NoiseBand))))' height='$(Format-Num ($bottom - $top))'/>")
    foreach ($t in -$Threshold, $Threshold) { [void]$sb.Append("<line class='threshold' x1='$(Format-Num (& $x $t))' x2='$(Format-Num (& $x $t))' y1='$top' y2='$bottom'/>") }
    foreach ($tick in -$scale, (-$scale / 2), 0, ($scale / 2), $scale) {
        $tx = & $x $tick
        [void]$sb.Append("<line class='$(if ($tick -eq 0) { 'zero' } else { 'grid' })' x1='$(Format-Num $tx)' x2='$(Format-Num $tx)' y1='$top' y2='$bottom'/>")
        [void]$sb.Append("<text class='tick' x='$(Format-Num $tx)' y='$(Format-Num ($top - 6))' text-anchor='middle'>$(Format-Pct $tick)</text>")
    }
    return $sb.ToString()
}

# Change of one metric per workload on one platform: a bar to the mean change, a whisker over the range the four runs
# allow, coloured by status, with the absolute times beside it.
function Get-DivergingChart($list, [string] $metric, [string] $caption) {
    $items = @($list | Where-Object { $_.$metric -and $null -ne $_.$metric.Change } | Sort-Object { $_.$metric.Change } -Descending)
    if ($items.Count -eq 0) { return "<p class='muted'>No comparable $($metric.ToLowerInvariant()) results.</p>" }
    $labelW = 380; $plotX = $labelW + 12; $plotW = 400; $valueX = $plotX + $plotW + 14; $W = $valueX + 210
    $rowH = 22; $top = 30; $H = $top + $items.Count * $rowH + 8
    $scale = Get-Scale @($items | ForEach-Object { $_.$metric.Low; $_.$metric.High; $_.$metric.Change })
    $x = { param($v) $plotX + $plotW / 2 + [math]::Max(-$scale, [math]::Min($scale, $v)) / $scale * $plotW / 2 }
    $sb = [Text.StringBuilder]::new()
    [void]$sb.Append("<figure><svg class='chart' viewBox='0 0 $W $H' width='$W' role='img' aria-label='$(Enc $caption)'>")
    [void]$sb.Append((Get-ChangeAxes $plotX $plotW $top ($H - 4) $scale))
    $y = $top
    foreach ($r in $items) {
        $s = $r.$metric; $cy = $y + $rowH / 2
        $x0 = & $x 0; $x1 = & $x $s.Change
        [void]$sb.Append("<g><title>$(Enc "$($r.Name)`n$($metric.ToLowerInvariant()): $(Format-Us $s.Before) → $(Format-Us $s.After) µs ($(Format-Pct $s.Change), runs allow $(Format-Pct $s.Low) to $(Format-Pct $s.High))`nbaseline $((@($s.Runs[0], $s.Runs[1]) | ForEach-Object { Format-Us $_ }) -join ', '); candidate $((@($s.Runs[2], $s.Runs[3]) | ForEach-Object { Format-Us $_ }) -join ', ')`n$($StatusText[$s.Status])")</title>")
        [void]$sb.Append("<text class='label' x='$labelW' y='$(Format-Num ($cy + 4))' text-anchor='end'>$(Enc (Get-Label $r.Name))</text>")
        [void]$sb.Append("<rect class='bar $($s.Status)' x='$(Format-Num ([math]::Min($x0, $x1)))' y='$(Format-Num ($cy - 6))' width='$(Format-Num ([math]::Max(1, [math]::Abs($x1 - $x0))))' height='12'/>")
        [void]$sb.Append("<line class='whisker' x1='$(Format-Num (& $x $s.Low))' x2='$(Format-Num (& $x $s.High))' y1='$cy' y2='$cy'/>")
        if ([math]::Abs($s.Change) -gt $scale) { [void]$sb.Append("<text class='clip' x='$(Format-Num ($x1 + [math]::Sign($s.Change) * 4))' y='$(Format-Num ($cy + 4))' text-anchor='$(if ($s.Change -gt 0) { 'start' } else { 'end' })'>»</text>") }
        $glyph = switch ($s.Status) { 'slower' { '▲ ' } 'faster' { '▼ ' } default { '' } }
        [void]$sb.Append("<text class='value $($s.Status)' x='$valueX' y='$(Format-Num ($cy + 4))'>$glyph$(Format-Pct $s.Change)</text>")
        [void]$sb.Append("<text class='abs' x='$($valueX + 62)' y='$(Format-Num ($cy + 4))'>$(Format-Us $s.Before) → $(Format-Us $s.After) µs</text></g>")
        $y += $rowH
    }
    [void]$sb.Append("</svg><figcaption>$(Enc $caption)</figcaption></figure>")
    return $sb.ToString()
}

# One row per workload, one marker per platform: the median change on every platform at a glance.
function Get-PlatformDotChart([string] $modeKey) {
    $names = [System.Collections.Generic.Dictionary[string, double]]::new()
    foreach ($platform in $platforms) {
        foreach ($r in $rows[$platform][$modeKey]) {
            if ($r.Median -and $null -ne $r.Median.Change) {
                $c = $r.Median.Change
                if (!$names.ContainsKey($r.Name) -or $c -gt $names[$r.Name]) { $names[$r.Name] = $c }
            }
        }
    }
    if ($names.Count -eq 0) { return "<p class='muted'>No comparable results.</p>" }
    $ordered = @($names.GetEnumerator() | Sort-Object Value -Descending | ForEach-Object Key)
    $labelW = 380; $plotX = $labelW + 12; $plotW = 520; $W = $plotX + $plotW + 20
    $rowH = 20; $top = 30; $H = $top + $ordered.Count * $rowH + 8
    $all = foreach ($platform in $platforms) { foreach ($r in $rows[$platform][$modeKey]) { if ($r.Median -and $null -ne $r.Median.Change) { $r.Median.Change } } }
    $scale = Get-Scale @($all)
    $x = { param($v) $plotX + $plotW / 2 + [math]::Max(-$scale, [math]::Min($scale, $v)) / $scale * $plotW / 2 }
    $sb = [Text.StringBuilder]::new()
    [void]$sb.Append("<figure><svg class='chart' viewBox='0 0 $W $H' width='$W' role='img' aria-label='Median change per workload on every platform'>")
    [void]$sb.Append((Get-ChangeAxes $plotX $plotW $top ($H - 4) $scale))
    $y = $top
    foreach ($name in $ordered) {
        $cy = $y + $rowH / 2
        [void]$sb.Append("<line class='row' x1='$plotX' x2='$($plotX + $plotW)' y1='$cy' y2='$cy'/>")
        [void]$sb.Append("<text class='label' x='$labelW' y='$(Format-Num ($cy + 4))' text-anchor='end'><title>$(Enc $name)</title>$(Enc (Get-Label $name))</text>")
        foreach ($platform in $platforms) {
            $r = $rows[$platform][$modeKey] | Where-Object Name -eq $name | Select-Object -First 1
            if (!$r -or !$r.Median -or $null -eq $r.Median.Change) { continue }
            $s = $r.Median
            [void]$sb.Append("<g><title>$(Enc "$platform · $name`n$(Format-Us $s.Before) → $(Format-Us $s.After) µs ($(Format-Pct $s.Change)), $($StatusText[$s.Status])")</title>$(Get-Marker $platform (& $x $s.Change) $cy)</g>")
        }
        $y += $rowH
    }
    [void]$sb.Append('</svg></figure>')
    return $sb.ToString()
}

# Workloads that differ only by a count ("scaling: 100 bindings, …" / "… 1000 bindings, …") make a scaling curve.
function Get-ScalingCharts($list) {
    $series = [ordered]@{}
    foreach ($r in $list) {
        if (!$r.Median -or $r.Name -notmatch '^(?<pre>[^:]+: )(?<n>\d+)(?<post>\b.*)$') { continue }
        $key = "$($Matches.pre)N$($Matches.post)"
        if (!$series.Contains($key)) { $series[$key] = [System.Collections.Generic.List[object]]::new() }
        $series[$key].Add(@{ N = [int]$Matches.n; Stat = $r.Median })
    }
    $charts = foreach ($key in $series.Keys) {
        $points = @($series[$key] | Sort-Object { $_.N })
        if ($points.Count -lt 3) { continue }
        $W = 340; $H = 200; $left = 52; $right = 14; $top = 16; $bottom = 34
        $max = ($points | ForEach-Object { $_.Stat.Before; $_.Stat.After } | Measure-Object -Maximum).Maximum * 1.1
        $px = { param($i) $left + $i * ($W - $left - $right) / ($points.Count - 1) }
        $py = { param($v) $H - $bottom - $v / $max * ($H - $top - $bottom) }
        $sb = [Text.StringBuilder]::new()
        [void]$sb.Append("<figure class='small'><svg class='chart' viewBox='0 0 $W $H' width='$W' role='img' aria-label='$(Enc $key)'>")
        foreach ($frac in 0, 0.5, 1) {
            $gy = & $py ($max * $frac)
            [void]$sb.Append("<line class='grid' x1='$left' x2='$($W - $right)' y1='$(Format-Num $gy)' y2='$(Format-Num $gy)'/><text class='tick' x='$($left - 6)' y='$(Format-Num ($gy + 4))' text-anchor='end'>$(if ($frac -eq 0) { '0' } else { Format-Us ($max * $frac) })</text>")
        }
        foreach ($side in @(@{ Key = 'Before'; Class = 'baseline' }, @{ Key = 'After'; Class = 'candidate' })) {
            $d = (0..($points.Count - 1) | ForEach-Object { "$(if ($_ -eq 0) { 'M' } else { 'L' })$(Format-Num (& $px $_)) $(Format-Num (& $py $points[$_].Stat[$side.Key]))" }) -join ''
            [void]$sb.Append("<path class='line $($side.Class)' d='$d'/>")
            for ($i = 0; $i -lt $points.Count; $i++) {
                $v = $points[$i].Stat[$side.Key]
                [void]$sb.Append("<circle class='point $($side.Class)' cx='$(Format-Num (& $px $i))' cy='$(Format-Num (& $py $v))' r='4'><title>$(Enc "$($side.Class) N=$($points[$i].N): $(Format-Us $v) µs")</title></circle>")
            }
        }
        for ($i = 0; $i -lt $points.Count; $i++) { [void]$sb.Append("<text class='tick' x='$(Format-Num (& $px $i))' y='$($H - $bottom + 16)' text-anchor='middle'>$($points[$i].N)</text>") }
        [void]$sb.Append("<text class='tick' x='$($W - $right)' y='$($H - 4)' text-anchor='end'>µs per tick</text>")
        [void]$sb.Append("</svg><figcaption>$(Enc $key)</figcaption></figure>")
        $sb.ToString()
    }
    if (!$charts) { return '' }
    return "<h4>Scaling (median, baseline dashed, candidate solid)</h4><div class='grid-charts'>$($charts -join '')</div>"
}

function Get-MeasurementTable($list) {
    if ($list.Count -eq 0) { return "<p class='muted'>No results.</p>" }
    $sb = [Text.StringBuilder]::new()
    [void]$sb.Append("<div class='table-wrap'><table><thead><tr><th>Workload</th><th>Result</th>")
    foreach ($h in 'Median', 'p95', 'p99') { [void]$sb.Append("<th colspan='2'>$h (µs): baseline runs → $(Enc $candidateName) runs</th>") }
    [void]$sb.Append('<th>Allocated (B)</th><th>Missed</th></tr></thead><tbody>')
    foreach ($r in ($list | Sort-Object Group, Name)) {
        [void]$sb.Append("<tr><td>$(Enc $r.Name)</td><td class='status $($r.Status)'>$($StatusText[$r.Status])</td>")
        foreach ($metric in 'Median', 'P95', 'P99') {
            $s = $r.$metric
            if (!$s) { [void]$sb.Append("<td class='num'>—</td><td></td>"); continue }
            $runs = "$(Format-Us $s.Runs[0]), $(Format-Us $s.Runs[1]) → $(Format-Us $s.Runs[2]), $(Format-Us $s.Runs[3])"
            [void]$sb.Append("<td class='num'>$runs</td><td class='num $($s.Status)'>$(Format-Pct $s.Change)</td>")
        }
        $missed = if ($null -ne $r.MissedBefore) { "$($r.MissedBefore) → $($r.MissedAfter)" } else { '—' }
        [void]$sb.Append("<td class='num'>$(Format-Bytes $r.BytesBefore $r.BytesAfter)</td><td class='num'>$missed</td></tr>")
    }
    [void]$sb.Append('</tbody></table></div>')
    return $sb.ToString()
}

function Get-OwnMeasurementsHtml([string] $platform) {
    if (!$ownModes[$platform].Count) { return "<p class='muted'>No measurements of $(Enc $candidateName).</p>" }
    $sb = [Text.StringBuilder]::new()
    foreach ($mode in $ownModes[$platform]) {
        [void]$sb.Append("<h3>$(Enc $candidateName) (measured) · $(Enc $mode.Label)</h3><p class='muted'>$(Enc $mode.Note) Both runs, separated by /.</p>")
        [void]$sb.Append("<div class='table-wrap'><table><thead><tr><th>Workload</th><th>Median (µs)</th><th>p95</th><th>p99</th><th>Allocated (B)</th><th>Missed</th></tr></thead><tbody>")
        foreach ($r in (Get-OwnRows $platform $mode.Key | Sort-Object Group, Name)) {
            $cls = if (@($r.Missed | Where-Object { $_ -gt 0 }).Count) { " class='failed'" } else { '' }
            [void]$sb.Append("<tr><td>$(Enc $r.Name)</td><td class='num'>$(Format-Runs $r.Median)</td><td class='num'>$(Format-Runs $r.P95)</td><td class='num'>$(Format-Runs $r.P99)</td><td class='num'>$(Format-Counts $r.Bytes)</td><td class='num'><span$cls>$(Format-Counts $r.Missed)</span></td></tr>")
        }
        [void]$sb.Append('</tbody></table></div>')
    }
    return $sb.ToString()
}

# ---- HTML ----------------------------------------------------------------------------------------------------------
function Get-Slug([string] $s) { ($s -replace '[^A-Za-z0-9]+', '-').ToLowerInvariant().Trim('-') }
$tabs = @('Overview') + $platforms
$css = [Text.StringBuilder]::new()
foreach ($t in $tabs) { [void]$css.Append("#tab-$(Get-Slug $t):checked~nav label[for=tab-$(Get-Slug $t)]{background:var(--accent);color:var(--accent-fg);border-color:var(--accent)}#tab-$(Get-Slug $t):checked~main #panel-$(Get-Slug $t){display:block}") }
foreach ($platform in $platforms) {
    foreach ($view in $Views) {
        $id = "view-$(Get-Slug $platform)-$(Get-Slug $view.Key)"
        [void]$css.Append("#${id}:checked~.subnav label[for=$id]{background:var(--surface-2);border-color:var(--accent);color:var(--fg)}#${id}:checked~.subpanels .sub-$(Get-Slug $view.Key){display:block}")
    }
}

$h = [Text.StringBuilder]::new()
function Add-Html([string] $s) { [void]$script:h.Append($s) }
Add-Html @"
<!DOCTYPE html>
<html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>GEI runtime benchmarks · $(Short ($candidateSha -join ','))</title>
<style>
:root{--bg:#fff;--fg:#1f2328;--muted:#59636e;--surface:#f6f8fa;--surface-2:#eef1f4;--border:#d1d9e0;--accent:#0969da;--accent-fg:#fff;
--slower:#cf222e;--faster:#1a7f37;--noise:#8c959f;--failed:#82071e;--band:rgba(140,149,159,.16);--baseline:#8c959f;--candidate:#0969da}
@media (prefers-color-scheme:dark){:root{--bg:#0d1117;--fg:#e6edf3;--muted:#9198a1;--surface:#151b23;--surface-2:#212830;--border:#3d444d;--accent:#4493f8;--accent-fg:#0d1117;
--slower:#f85149;--faster:#3fb950;--noise:#6e7681;--failed:#ff7b72;--band:rgba(110,118,129,.22);--baseline:#9198a1;--candidate:#4493f8}}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--fg);font:14px/1.5 -apple-system,BlinkMacSystemFont,"Segoe UI",Helvetica,Arial,sans-serif}
header{padding:20px 28px 8px}h1{font-size:22px;margin:0 0 4px}h2{font-size:18px;margin:28px 0 8px}h3{font-size:16px;margin:24px 0 6px}h4{font-size:14px;margin:18px 0 6px}
code{font:12px ui-monospace,SFMono-Regular,Menlo,Consolas,monospace;background:var(--surface);padding:1px 5px;border-radius:4px}
.muted{color:var(--muted)}a{color:var(--accent)}
.tab-input{position:absolute;opacity:0;pointer-events:none}
nav{display:flex;gap:6px;flex-wrap:wrap;padding:8px 28px;border-bottom:1px solid var(--border);position:sticky;top:0;background:var(--bg);z-index:2}
nav label,.subnav label{cursor:pointer;padding:6px 14px;border:1px solid var(--border);border-radius:999px;user-select:none}
.tab-input:focus-visible~nav,.tab-input:focus-visible~.subnav{outline:2px solid var(--accent);outline-offset:2px}
main{padding:4px 28px 40px}.panel{display:none}.sub{display:none}
.subnav{display:flex;gap:6px;flex-wrap:wrap;margin:14px 0 4px}.subnav label{border-radius:6px;color:var(--muted)}
.cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(230px,1fr));gap:12px;margin:12px 0}
.card{border:1px solid var(--border);border-radius:8px;padding:12px 14px;background:var(--surface)}.card h3{margin:0 0 4px}
.card .state{font-weight:600}.card dl{display:grid;grid-template-columns:auto auto;gap:2px 12px;margin:8px 0 0}.card dd{margin:0;text-align:right;font-variant-numeric:tabular-nums}
.legend{display:flex;gap:16px;flex-wrap:wrap;align-items:center;color:var(--muted);font-size:13px;margin:6px 0}
.swatch{display:inline-block;width:12px;height:12px;border-radius:2px;vertical-align:-1px;margin-right:4px}
figure{margin:8px 0 16px;overflow-x:auto}figcaption{color:var(--muted);font-size:12px}
.chart{max-width:100%;height:auto;font-size:12px}.chart text{fill:var(--fg)}.chart .tick{fill:var(--muted);font-size:11px}.chart .abs{fill:var(--muted)}
.chart .band{fill:var(--band)}.chart .threshold{stroke:var(--noise);stroke-dasharray:4 3}.chart .zero{stroke:var(--fg);stroke-width:1}.chart .grid{stroke:var(--border)}.chart .row{stroke:var(--border);stroke-dasharray:1 3}
.chart .bar.slower{fill:var(--slower)}.chart .bar.faster{fill:var(--faster)}.chart .bar.noise,.chart .bar.na{fill:var(--noise)}
.chart .whisker{stroke:var(--fg);stroke-width:1.5}.chart .clip{fill:var(--muted);font-weight:700}
.chart .value.slower{fill:var(--slower);font-weight:600}.chart .value.faster{fill:var(--faster);font-weight:600}
.chart .line{fill:none;stroke-width:2}.chart .line.baseline{stroke:var(--baseline);stroke-dasharray:5 4}.chart .line.candidate{stroke:var(--candidate)}
.chart .point.baseline{fill:var(--bg);stroke:var(--baseline);stroke-width:2}.chart .point.candidate{fill:var(--candidate)}
.grid-charts{display:flex;flex-wrap:wrap;gap:8px 24px}.small{margin:0}
.table-wrap{overflow-x:auto;border:1px solid var(--border);border-radius:8px}
table{border-collapse:collapse;width:100%;font-size:13px}th,td{padding:5px 10px;border-bottom:1px solid var(--border);text-align:left;vertical-align:top}
th{background:var(--surface);font-weight:600;white-space:nowrap}td.num{text-align:right;font-variant-numeric:tabular-nums;white-space:nowrap}
td:first-child{min-width:280px}tr:last-child td{border-bottom:0}.slower{color:var(--slower)}.faster{color:var(--faster)}.failed{color:var(--failed);font-weight:600}.status{white-space:nowrap}
.alert{border:1px solid var(--slower);border-left-width:4px;border-radius:6px;padding:8px 12px;margin:10px 0;background:var(--surface)}
.alert ul{margin:4px 0 0;padding-left:20px}details{margin:10px 0}summary{cursor:pointer;font-weight:600}
.subnav{flex-direction:column;align-items:flex-start}.subnav .row{display:flex;gap:6px;flex-wrap:wrap;align-items:center}.subnav .group{color:var(--muted);font-size:12px;font-weight:600;min-width:170px}.card dd{white-space:nowrap}
.note{border:1px solid var(--noise);border-left-width:4px;border-radius:6px;padding:8px 12px;margin:10px 0;background:var(--surface)}
.prompt{border-color:#bf8700}.prompt code{white-space:nowrap}
$($css.ToString())

</style></head><body>
"@
foreach ($t in $tabs) { Add-Html "<input class='tab-input' type='radio' name='tab' id='tab-$(Get-Slug $t)'$(if ($t -eq 'Overview') { ' checked' }) aria-label='$(Enc $t)'>" }
$overallText = switch ($overall) { 'failed' { '❌ A correctness gate failed or results are missing.' } 'warned' { "⚠️ No correctness failures; $(Enc $candidateName) is over 10 % slower than a baseline on some timings." } default { "✅ No correctness failures; $(Enc $candidateName) is nowhere over 10 % slower than a baseline." } }
$against = if ($measured.Count) { " · against $(($measured | ForEach-Object { Get-BaselineText $_ }) -join ' and ')" } elseif ($skippedNotes.Count) { " · $(Enc ($skippedNotes -join ' ')) Its own measurements are on each platform's tab." } else { ' · no stored baseline to compare with' }
foreach ($b in $baselineRegressions) { $overallText += " ⚠️ $(Enc (Get-ComparisonLabel $b.Key)) is over 10 % slower than the older $(Enc $candidateName) on $($b.Count) timing(s) (a regression of $(Enc (Get-ComparisonLabel $b.Key)))." }
if ($prompts.Count) { $overallText += ' ⚠️ Some baselines have no stored results (below).' }
Add-Html "<header><h1>Runtime benchmarks</h1><div>$overallText</div><div class='muted'>Measured <code>$(Enc (Short ($candidateSha -join ',')))</code>$(if ($candidateRef) { " ($(Enc $candidateRef))" })$against$(if ($RunUrl) { " · <a href='$(Enc $RunUrl)'>workflow run</a>" }) · generated $([DateTime]::UtcNow.ToString('yyyy-MM-dd HH:mm', $inv)) UTC</div><div class='note'>$((Enc $KindText) -replace '\*\*([^*]+)\*\*', '<b>$1</b>')</div></header>"
Add-Html '<nav aria-label="Platforms">'
foreach ($t in $tabs) {
    $badge = if ($t -ne 'Overview') { " $(@{ passed = '✅'; warned = '⚠️'; failed = '❌'; missing = '❌' }[$state[$t].State])" } else { '' }
    Add-Html "<label for='tab-$(Get-Slug $t)'>$(Enc $t)$badge</label>"
}
Add-Html '</nav><main>'

$legend = "<div class='legend'><span><span class='swatch' style='background:var(--slower)'></span>▲ slower: both runs of $(Enc $candidateName) over $([math]::Round($Threshold * 100)) % above both stored baseline runs</span><span><span class='swatch' style='background:var(--faster)'></span>▼ faster: both over $([math]::Round($Threshold * 100)) % below</span><span><span class='swatch' style='background:var(--noise)'></span>within noise</span><span><span class='swatch' style='background:var(--band)'></span>±$([math]::Round($NoiseBand * 100)) % band</span><span>dashed lines ±$([math]::Round($Threshold * 100)) % · whisker: range the four runs allow · » beyond the axis</span></div>"

function Get-PromptHtml {
    if (!$prompts.Count) { return '' }
    $items = ($prompts | ForEach-Object { "<li><b>$(Enc $_.Label)</b> <code>$(Short $_.Sha)</code> on $(Enc ($_.Platforms -join ', ')): <code>$(Enc $_.Command)</code></li>" }) -join ''
    return "<div class='note prompt'><b>⚠️ Baselines without stored results</b>: not compared. Measure each once (Actions › Runtime benchmarks › Run workflow, or the command), then re-run this workflow.<ul>$items</ul></div>"
}

# Overview
Add-Html "<section class='panel' id='panel-overview'>"
Add-Html (Get-PromptHtml)
foreach ($key in $measured) { Add-Html "<div class='note$(if ((Get-Relation $key) -eq 'older') { ' prompt' })'><b>Direction, against $(Enc (Get-ComparisonLabel $key))</b>: $(Enc (Get-DirectionText $key))</div>" }
foreach ($note in $skippedNotes) { Add-Html "<div class='note'>$(Enc $note)</div>" }
Add-Html "<div class='cards'>"
foreach ($platform in $platforms) {
    $s = $state[$platform]; $m = $data[$platform].Machine
    Add-Html "<div class='card'><h3>$(Enc $platform)</h3><div class='state'>$($StateText[$s.State])</div><dl>"
    foreach ($key in $measured) {
        $c = $s.Counts[$key]
        $text = if ($c.State -eq 'compared') { "<span class='slower'>▲ $($c.Slower)</span> · <span class='faster'>▼ $($c.Faster)</span> · ≈ $($c.Noise)" } else { Enc (Get-ComparisonCell $platform $key) }
        Add-Html "<dt>vs $(Enc (Get-ComparisonLabel $key))</dt><dd>$text</dd>"
    }
    Add-Html "<dt>Correctness failures</dt><dd>$($s.Failures.Count)</dd></dl>"
    $runner = @($m['cpu'], $m['arch'], $(if ($m['cores']) { "$($m['cores']) cores" }), $m['dotnet']) | Where-Object { $_ }
    if ($runner) { Add-Html "<div class='muted' style='margin-top:6px;font-size:12px'>$(Enc ($runner -join ' · '))</div>" }
    Add-Html '</div>'
}
Add-Html '</div>'
Add-Html "<p class='muted'>$(Enc $StatusLegend)</p>"
if ($problems) { Add-Html "<div class='alert'><b>Failures</b><ul>$(($problems | ForEach-Object { "<li>$(Enc ($_ -replace '^- ', '' -replace '\*\*', ''))</li>" }) -join '')</ul></div>" }

if ($measured.Count) {
    Add-Html "<h2>Stored baselines</h2><p class='muted'>Each comparison uses the stored measurement of the baseline on the same platform from an earlier run, so the runner can differ: a different CPU or measurement code is flagged here.</p>"
    Add-Html "<div class='table-wrap'><table><thead><tr><th>Platform</th><th>Against</th><th>Stored measurement</th><th>Notes</th></tr></thead><tbody>"
    foreach ($platform in $platforms) {
        foreach ($key in $measured) {
            $notes = Get-BaselineNotes $platform $key
            Add-Html "<tr><td>$(Enc $platform)</td><td>$(Enc (Get-ComparisonLabel $key))</td><td>$(Get-StoredRunText $platform $key)</td><td>$(if ($notes) { "<span class='slower'>⚠️ $(Enc ($notes -join '; '))</span>" } else { '<span class=''muted''>—</span>' })</td></tr>"
        }
    }
    Add-Html '</tbody></table></div>'
}
$platformLegend = ($platforms | ForEach-Object { "<span><svg width='14' height='14' viewBox='0 0 14 14'>$(Get-Marker $_ 7 7)</svg> $(Enc $_)</span>" }) -join ''
foreach ($key in $measured) {
    Add-Html "<h2>Median change of $(Enc $candidateName) against $(Enc (Get-ComparisonLabel $key)), every platform</h2><p class='muted'>$(Enc (Get-DirectionText $key)) Shared-process runs. Each platform is compared only with its own stored baseline; absolute times are not comparable across platforms.</p>"
    Add-Html "<div class='legend'>$platformLegend</div>$(Get-PlatformDotChart "$key/shared-process")"
}
foreach ($list in $rankLists) {
    if (!$measured.Count) { break }
    $items = @($ranked | Where-Object { $_.Stat.Status -eq $list.Status } | Sort-Object { $_.Stat.Change } -Descending:$list.Desc | Select-Object -First 12)
    Add-Html "<h3>$($list.Title)</h3>"
    if ($items.Count -eq 0) { Add-Html "<p class='muted'>None beyond the threshold.</p>"; continue }
    Add-Html "<div class='table-wrap'><table><thead><tr><th>Change</th><th>Platform</th><th>Against (baseline)</th><th>Mode</th><th>Workload</th><th>Metric</th><th>Baseline → $(Enc $candidateName) (µs)</th></tr></thead><tbody>"
    foreach ($i in $items) { Add-Html "<tr><td class='num $($list.Status)'>$(Format-Pct $i.Stat.Change)</td><td>$(Enc $i.Platform)</td><td>$(Enc $i.Against)</td><td>$(Enc $i.Mode)</td><td>$(Enc $i.Name)</td><td>$($i.Metric)</td><td class='num'>$(Format-Us $i.Stat.Before) → $(Format-Us $i.Stat.After)</td></tr>" }
    Add-Html '</tbody></table></div>'
}
Add-Html "<h3>Correctness gates of $(Enc $candidateName)</h3><div class='table-wrap'><table><thead><tr><th>Platform</th>$(($Modes | ForEach-Object { "<th>$($_.Label)</th>" }) -join '')</tr></thead><tbody>"
foreach ($platform in $platforms) {
    Add-Html "<tr><td>$(Enc $platform)</td>"
    foreach ($mode in $Modes) {
        $r = $data[$platform].Gates[$mode.Key]
        $expected = @(Get-ExpectedModes $platform | ForEach-Object Key) -contains $mode.Key
        $cell = if (!$r -and !$expected) { "<span class='muted'>— not in the $($data[$platform].Measured['suite']) suite</span>" } elseif (!$r) { "<span class='failed'>✖ no results</span>" } elseif ($r.failures.Count) { "<span class='failed'>✖ $($r.failures.Count) failure(s)</span>" } else { '✔ passed' }
        Add-Html "<td>$cell</td>"
    }
    Add-Html '</tr>'
}
Add-Html "</tbody></table></div><p class='muted'>Gates: no missed same-tick update, complete and readable results in both runs, and (shared process) no allocation in the warmed numeric steady state. Timing changes warn; they do not fail the run.</p></section>"

# One tab per platform; a sub-tab per comparison and mode.
foreach ($platform in $platforms) {
    $s = $state[$platform]; $m = $data[$platform].Machine
    Add-Html "<section class='panel' id='panel-$(Get-Slug $platform)'><h2>$(Enc $platform) <span class='muted' style='font-weight:400'>$($StateText[$s.State])</span></h2>"
    if ($m.Count) { Add-Html "<p class='muted'>$(Enc ((@($m.GetEnumerator() | ForEach-Object { "$($_.Key): $($_.Value)" })) -join ' · '))</p>" }
    $platformProblems = @($s.Missing | ForEach-Object { "No results for $_." }) + @($s.Failures)
    if ($platformProblems.Count) { Add-Html "<div class='alert'><b>Failures</b><ul>$(($platformProblems | ForEach-Object { "<li>$(Enc $_)</li>" }) -join '')</ul></div>" }
    if (!$Views.Count) {
        $why = @($skippedNotes)
        Add-Html "<p class='muted'>Not compared with a stored baseline$(if ($why.Count) { ": $(Enc ($why -join ' '))" } else { '.' }) The measurements of $(Enc $candidateName) follow; its gates are on the Overview tab.</p>$(Get-PromptHtml)"
        Add-Html (Get-OwnMeasurementsHtml $platform)
        Add-Html '</section>'
        continue
    }
    Add-Html "<details><summary>Measurements of $(Enc $candidateName) alone (both runs)</summary>$(Get-OwnMeasurementsHtml $platform)</details>"
    $first = $true
    foreach ($view in $Views) {
        Add-Html "<input class='tab-input' type='radio' name='view-$(Get-Slug $platform)' id='view-$(Get-Slug $platform)-$(Get-Slug $view.Key)'$(if ($first) { ' checked' }) aria-label='$(Enc $view.Label)'>"
        $first = $false
    }
    Add-Html "<div class='subnav'>"
    foreach ($key in $measured) {
        Add-Html "<div class='row'><span class='group'>Against $(Enc (Get-ComparisonLabel $key))</span>"
        foreach ($view in @($Views | Where-Object { $_.Comparison -eq $key })) { Add-Html "<label for='view-$(Get-Slug $platform)-$(Get-Slug $view.Key)'>$($view.Mode.Label)</label>" }
        Add-Html '</div>'
    }
    Add-Html "</div><div class='subpanels'>"
    foreach ($view in $Views) {
        $list = $rows[$platform][$view.Key]; $r = Get-ViewResult $platform $view
        $compState = Get-ComparisonState $platform $view.Comparison
        Add-Html "<div class='sub sub-$(Get-Slug $view.Key)'><p class='muted'>$(Enc $view.Mode.Note) Baseline: $(Get-StoredRunText $platform $view.Comparison).</p><div class='note$(if ((Get-Relation $view.Comparison) -eq 'older') { ' prompt' })'>$(Enc (Get-DirectionText $view.Comparison))</div>"
        if ($compState -eq 'not-stored') { Add-Html "$(Get-PromptHtml)</div>"; continue }
        if ($compState -ne 'compared') { Add-Html "<p class='muted'>Not compared on this platform: $(Enc $data[$platform].Comparisons[$view.Comparison].Info['skipped']).</p></div>"; continue }
        if ($r -and $r.notMeasured) { Add-Html "<p class='muted'>Not compared: $(Enc $r.notMeasured).</p></div>"; continue }
        if (!$r -and @(Get-ExpectedModes $platform | ForEach-Object Key) -notcontains $view.Mode.Key) { Add-Html "<p class='muted'>Not measured: this platform ran the $(Enc $data[$platform].Measured['suite']) suite.</p></div>"; continue }
        if (!$r) { Add-Html "<p class='failed'>No results: the comparison did not run or did not finish.</p></div>"; continue }
        $notes = Get-BaselineNotes $platform $view.Comparison
        if ($notes) { Add-Html "<div class='note'>⚠️ $(Enc ($notes -join '; '))</div>" }
        Add-Html $legend
        Add-Html "<h3>Median change</h3>$(Get-DivergingChart $list 'Median' "$platform · $($view.Label): median time per tick, $candidateName against the stored baseline, sorted by change")"
        $tail = @($list | Where-Object { $_.P99 })
        if ($tail.Count) {
            Add-Html "<h3>Tail latency</h3><div class='grid-charts'><div><h4>p95</h4>$(Get-DivergingChart $tail 'P95' "$platform · $($view.Label): p95")</div><div><h4>p99</h4>$(Get-DivergingChart $tail 'P99' "$platform · $($view.Label): p99")</div></div>"
        }
        Add-Html (Get-ScalingCharts $list)
        if ($r.notes.Count) { Add-Html "<details><summary>Workloads only one side has ($($r.notes.Count))</summary><ul>$(($r.notes | ForEach-Object { "<li>$(Enc $_)</li>" }) -join '')</ul></details>" }
        if ($r.warnings.Count) { Add-Html "<details><summary>Timing warnings ($($r.warnings.Count))</summary><ul>$(($r.warnings | ForEach-Object { "<li>$(Enc $_)</li>" }) -join '')</ul></details>" }
        Add-Html "<h3>Every measurement</h3><p class='muted'>Per-run values: baseline-1, baseline-2 (the stored measurement of $(Enc (Get-ComparisonLabel $view.Comparison))) → the two runs of $(Enc $candidateName).</p>$(Get-MeasurementTable $list)</div>"
    }
    Add-Html '</div></section>'
}
Add-Html "</main><footer class='muted' style='padding:0 28px 24px;font-size:12px'>Raw outputs, logs and per-platform results.json are in the workflow's benchmark-raw-* artifacts; this run's measurements are stored as benchmark-runs-&lt;os&gt;-&lt;tree&gt; for later comparisons.</footer></body></html>"
$h.ToString() | Set-Content -LiteralPath $Html -Encoding utf8
Write-Output "Wrote $Html and $Summary ($overall)."
# For the workflow: a failed report fails its job, so it never sits behind a green run.
if ($env:GITHUB_OUTPUT) { "overall=$overall" | Add-Content -LiteralPath $env:GITHUB_OUTPUT -Encoding utf8 }
