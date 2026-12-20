# The retention rules of Remove-ActionsRuns.ps1, kept apart so Test-ActionsRetention.ps1 checks them with mocked API
# data. Dot-source it: . ./.github/scripts/ActionsRetention.ps1
#
# A run is deleted only when it is finished, old enough, selected by the filters, and no protection applies:
#   - the cleanup run itself, and every run of the cleanup workflow (the record of what was deleted)
#   - a run younger than 30 days (or than the older-than filter, when that is longer)
#   - a run of controlled-benchmarks.yml (same-runner measurements, the evidence for performance decisions)
#   - a run holding stored benchmark results (an unexpired benchmark-runs-* artifact)
#   - a run of a tagged release: on a v* tag, or on a commit a tag points to
#   - a run pinned in .github/actions-retention-pins.txt, until its date
# Every decision lists every reason that applies, so a dry run explains each run. Anything the API does not return
# completely (a failed page, a total that does not match, a run without the fields the rules read) stops the cleanup
# with an error instead of deciding on partial information.

$script:MinimumAgeDays = 30
$script:PageSize = 100

# Reads the committed run-pin list: "<run id> <until: YYYY-MM-DD or forever> <reason>" per line, # comments. A line that
# does not parse, a duplicate run or a pin without a reason is an error, so a typo never silently unpins a run.
function Read-RetentionPins([string] $Path) {
    if (!(Test-Path -LiteralPath $Path)) { throw "The run-pin list $Path is missing." }
    $pins = @{}
    $n = 0
    foreach ($line in Get-Content -LiteralPath $Path -Encoding utf8) {
        $n++
        $text = ($line -replace '#.*$', '').Trim()
        if (!$text) { continue }
        if ($text -notmatch '^(\d+)\s+(\d{4}-\d{2}-\d{2}|forever)\s+(\S.*)$') {
            throw "${Path}:${n}: expected '<run id> <YYYY-MM-DD or forever> <reason>', got '$text'."
        }
        $id = [long]$Matches[1]
        if ($pins.ContainsKey($id)) { throw "${Path}:${n}: run $id is pinned twice." }
        $until = $null
        if ($Matches[2] -ne 'forever') {
            $parsed = [DateTimeOffset]::MinValue
            if (![DateTimeOffset]::TryParseExact($Matches[2], 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture,
                    [Globalization.DateTimeStyles]::AssumeUniversal, [ref]$parsed)) {
                throw "${Path}:${n}: '$($Matches[2])' is not a date."
            }
            $until = $parsed.AddDays(1)   # pinned through the whole day
        }
        $pins[$id] = [pscustomobject]@{ Run = $id; Until = $until; UntilText = $Matches[2]; Reason = $Matches[3].Trim() }
    }
    return $pins
}

# Reads every page of a list endpoint. $FetchPage takes a page number and returns the parsed JSON of that page (an
# object with $ItemsProperty and total_count, or an array when $ItemsProperty is empty). Throws when a page cannot be
# read, when the total changes between pages (the list changed while being read), when the same record ($KeyProperty)
# comes back twice (pages shifted while being read, so another record may have been skipped although the count adds
# up), when an item has no $KeyProperty, when the items read do not add up to the total, or after $MaxPages pages.
function Get-AllPages([scriptblock] $FetchPage, [string] $What, [string] $ItemsProperty, [string] $KeyProperty = 'id', [int] $MaxPages = 200) {
    $seen = [System.Collections.Generic.HashSet[string]]::new()
    $items = [System.Collections.Generic.List[object]]::new()
    $total = $null
    for ($page = 1; ; $page++) {
        if ($page -gt $MaxPages) { throw "Listing $What did not end within $MaxPages pages." }
        $response = & $FetchPage $page
        if ($null -eq $response) { throw "Listing $What failed on page $page (no response)." }
        if ($ItemsProperty) {
            if (!($response.PSObject.Properties.Name -contains $ItemsProperty) -or !($response.PSObject.Properties.Name -contains 'total_count')) {
                throw "Listing $What failed on page ${page}: the response has no $ItemsProperty or total_count."
            }
            $pageItems = @($response.$ItemsProperty)
            if ($null -eq $total) { $total = [long]$response.total_count }
            elseif ([long]$response.total_count -ne $total) { throw "Listing ${What}: the total changed from $total to $($response.total_count) while reading; run it again." }
        } else {
            $pageItems = @($response)
        }
        foreach ($item in $pageItems) {
            $key = if ($null -ne $item -and $item.PSObject.Properties.Name -contains $KeyProperty) { [string]$item.$KeyProperty } else { '' }
            if (!$key) { throw "Listing ${What}: an item on page $page has no $KeyProperty." }
            if (!$seen.Add($key)) { throw "Listing ${What}: $KeyProperty $key came back twice (page $page); the list moved while being read, run it again." }
            $items.Add($item)
        }
        if ($pageItems.Count -lt $script:PageSize) { break }
    }
    if ($null -ne $total -and $items.Count -ne $total) { throw "Listing ${What}: read $($items.Count) of $total; incomplete." }
    return , $items.ToArray()
}

function Test-RunFields($run) {
    foreach ($field in 'id', 'status', 'created_at', 'path', 'head_sha') {
        if (!($run.PSObject.Properties.Name -contains $field) -or $null -eq $run.$field -or "$($run.$field)" -eq '') {
            throw "Run $($run.id) has no ${field}: cannot decide whether to keep it."
        }
    }
}

# The decision for one run: Action 'keep' or 'delete', and every reason. $Context holds CurrentRunId, Now
# (DateTimeOffset), OlderThanDays, Workflows (file names; empty: all), Conclusion ('any' or one), BenchmarkRuns (run ids
# with stored results), TagNames, TagShas and Pins (from Read-RetentionPins).
function Get-RunDecision($run, $Context) {
    Test-RunFields $run
    $id = [long]$run.id
    $file = [IO.Path]::GetFileName([string]$run.path)
    $created = [DateTimeOffset]::Parse([string]$run.created_at, [Globalization.CultureInfo]::InvariantCulture)
    $ageDays = ($Context.Now - $created).TotalDays
    $minimum = [math]::Max($script:MinimumAgeDays, [int]$Context.OlderThanDays)
    $protected = [System.Collections.Generic.List[string]]::new()
    $info = [System.Collections.Generic.List[string]]::new()
    if ($id -eq [long]$Context.CurrentRunId) { $protected.Add('this cleanup run') }
    if ($run.status -ne 'completed') { $protected.Add("not finished ($($run.status))") }
    if ($ageDays -lt $minimum) { $protected.Add("younger than $minimum days ($([math]::Floor($ageDays)) days old)") }
    if ($file -eq 'cleanup-actions.yml') { $protected.Add('a cleanup run (record of what was deleted)') }
    if ($file -eq 'controlled-benchmarks.yml') { $protected.Add('a controlled benchmark run') }
    if ($Context.BenchmarkRuns.Contains($id)) { $protected.Add('holds stored benchmark results (unexpired benchmark-runs-*)') }
    if ($run.head_branch -and $Context.TagNames.Contains([string]$run.head_branch)) { $protected.Add("a tagged release (run on $($run.head_branch))") }
    elseif ($Context.TagShas.Contains([string]$run.head_sha)) { $protected.Add("a tagged release (commit $(([string]$run.head_sha).Substring(0, 7)) is tagged)") }
    if ($Context.Pins.ContainsKey($id)) {
        $pin = $Context.Pins[$id]
        if ($null -eq $pin.Until -or $Context.Now -lt $pin.Until) { $protected.Add("pinned until $($pin.UntilText): $($pin.Reason)") }
        else { $info.Add("pin expired $($pin.UntilText): $($pin.Reason)") }
    }
    $filtered = [System.Collections.Generic.List[string]]::new()
    if ($Context.Workflows.Count -and $Context.Workflows -notcontains $file) { $filtered.Add("not selected: $file is another workflow") }
    if ($Context.Conclusion -ne 'any' -and $run.conclusion -ne $Context.Conclusion) { $filtered.Add("not selected: result $($run.conclusion), not $($Context.Conclusion)") }
    $reasons = @($protected) + @($filtered) + @($info)
    if ($protected.Count -or $filtered.Count) { return [pscustomobject]@{ Action = 'keep'; Protected = $protected.Count -gt 0; Reasons = $reasons } }
    return [pscustomobject]@{ Action = 'delete'; Protected = $false; Reasons = @("finished $([math]::Floor($ageDays)) days ago, no protection applies") + @($info) }
}
