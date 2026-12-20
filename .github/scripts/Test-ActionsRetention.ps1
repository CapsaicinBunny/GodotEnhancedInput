# Positive and negative controls for the Actions cleanup's retention rules (ActionsRetention.ps1) and for
# Remove-ActionsRuns.ps1 end to end against a mocked GitHub API: the pin list, pin expiry, every protection, the filters,
# reading every page, and stopping before any deletion when the API answers incompletely. Nothing calls GitHub: `gh` is
# a function here that serves made-up pages and records DELETE requests without sending them.
#   pwsh .github/scripts/Test-ActionsRetention.ps1
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ActionsRetention.ps1')
$remove = Join-Path $PSScriptRoot 'Remove-ActionsRuns.ps1'
$root = Join-Path ([IO.Path]::GetTempPath()) ("gei-retention-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path $root | Out-Null
$checks = 0
function Check([string] $name, [bool] $ok) {
    if (!$ok) { throw "Check failed: $name" }
    $script:checks++
    Write-Output "ok: $name"
}
function MustFail([string] $name, [scriptblock] $block, [string] $like = '*') {
    $message = $null
    try { & $block *> $null } catch { $message = $_.Exception.Message }
    Check "rejected: $name" ($null -ne $message -and $message -like $like)
}
function Write-Pins([string[]] $lines) { $f = Join-Path $root "pins-$([guid]::NewGuid()).txt"; $lines | Set-Content -LiteralPath $f -Encoding utf8; return $f }

$now = [DateTimeOffset]::Parse('2027-03-01T12:00:00Z', [Globalization.CultureInfo]::InvariantCulture)
function Run([long] $id, [int] $daysOld = 60, [string] $file = 'tests.yml', [string] $branch = 'feature', [string] $sha = ('a' * 40), [string] $status = 'completed', [string] $conclusion = 'success') {
    [pscustomobject]@{ id = $id; name = $file; path = ".github/workflows/$file"; event = 'push'; head_branch = $branch; head_sha = $sha
        status = $status; conclusion = $conclusion; created_at = $now.AddDays(-$daysOld).ToString('o') }
}
function Context([hashtable] $over = @{}) {
    $c = [pscustomobject]@{
        CurrentRunId = 999; Now = $now; OlderThanDays = 0; Workflows = @(); Conclusion = 'any'
        BenchmarkRuns = [System.Collections.Generic.HashSet[long]]::new([long[]]@(20))
        TagNames = [System.Collections.Generic.HashSet[string]]::new([string[]]@('v1.0.0-alpha.6'))
        TagShas = [System.Collections.Generic.HashSet[string]]::new([string[]]@('b' * 40))
        Pins = @{}
    }
    foreach ($k in $over.Keys) { $c.$k = $over[$k] }
    return $c
}

try {
    # ---- The pin list -----------------------------------------------------------------------------------------------
    $pins = Read-RetentionPins (Write-Pins @('# comment', '', '30 forever kept for good', '31 2027-02-28 expired yesterday  # trailing comment', '32 2027-03-01 last day today', '33 2027-12-31 later'))
    Check 'pin list: four pins read, comments and blank lines skipped' ($pins.Count -eq 4)
    Check 'pin list: reason kept, trailing comment dropped' ($pins[[long]31].Reason -eq 'expired yesterday')
    Check 'pin list: forever has no end' ($null -eq $pins[[long]30].Until)
    MustFail 'pin list: missing file' { Read-RetentionPins (Join-Path $root 'nope.txt') } '*missing*'
    MustFail 'pin list: run id not a number' { Read-RetentionPins (Write-Pins @('12a forever why')) } '*expected*'
    MustFail 'pin list: no reason' { Read-RetentionPins (Write-Pins @('12 forever')) } '*expected*'
    MustFail 'pin list: no date' { Read-RetentionPins (Write-Pins @('12 because')) } '*expected*'
    MustFail 'pin list: impossible date' { Read-RetentionPins (Write-Pins @('12 2027-02-30 why')) } '*not a date*'
    MustFail 'pin list: run pinned twice' { Read-RetentionPins (Write-Pins @('12 forever a', '12 2027-01-01 b')) } '*twice*'

    # ---- Pin expiry -------------------------------------------------------------------------------------------------
    $ctx = Context @{ Pins = $pins }
    Check 'expiry: a forever pin protects' ((Get-RunDecision (Run 30) $ctx).Action -eq 'keep')
    $d = Get-RunDecision (Run 31) $ctx
    Check 'expiry: a pin that ended yesterday no longer protects' ($d.Action -eq 'delete')
    Check 'expiry: the expired pin is still explained' (@($d.Reasons | Where-Object { $_ -like 'pin expired 2027-02-28*' }).Count -eq 1)
    Check 'expiry: a pin protects through its last day' ((Get-RunDecision (Run 32) $ctx).Action -eq 'keep')
    Check 'expiry: a pin until a later date protects' ((Get-RunDecision (Run 33) $ctx).Reasons -contains 'pinned until 2027-12-31: later')
    $ctxLater = Context @{ Pins = $pins; Now = [DateTimeOffset]::Parse('2027-03-02T00:00:01Z', [Globalization.CultureInfo]::InvariantCulture) }
    Check 'expiry: the day after its last day, the pin ends' ((Get-RunDecision (Run 32 61) $ctxLater).Action -eq 'delete')

    # ---- Every protection keeps a run that would otherwise be deleted -----------------------------------------------
    $ctx = Context
    $d = Get-RunDecision (Run 1) $ctx
    Check 'an old finished run that nothing protects is deleted' ($d.Action -eq 'delete' -and $d.Reasons[0] -like 'finished 60 days ago, no protection applies')
    $cases = @(
        @{ Name = 'the cleanup run itself'; Run = (Run 999); Reason = 'this cleanup run' }
        @{ Name = 'a run in progress'; Run = (Run 2 -status 'in_progress'); Reason = 'not finished (in_progress)' }
        @{ Name = 'a run 29 days old'; Run = (Run 3 29); Reason = 'younger than 30 days (29 days old)' }
        @{ Name = 'a cleanup workflow run'; Run = (Run 4 -file 'cleanup-actions.yml'); Reason = 'a cleanup run (record of what was deleted)' }
        @{ Name = 'a controlled benchmark run'; Run = (Run 5 400 'controlled-benchmarks.yml'); Reason = 'a controlled benchmark run' }
        @{ Name = 'a run with stored benchmark results'; Run = (Run 20); Reason = 'holds stored benchmark results (unexpired benchmark-runs-*)' }
        @{ Name = 'a run on a release tag'; Run = (Run 6 -branch 'v1.0.0-alpha.6'); Reason = 'a tagged release (run on v1.0.0-alpha.6)' }
        @{ Name = 'a run on a tagged commit'; Run = (Run 7 -sha ('b' * 40)); Reason = 'a tagged release (commit bbbbbbb is tagged)' }
    )
    foreach ($case in $cases) {
        $d = Get-RunDecision $case.Run $ctx
        Check "protected: $($case.Name)" ($d.Action -eq 'keep' -and $d.Protected -and $d.Reasons -contains $case.Reason)
    }
    $d = Get-RunDecision (Run 20 3 'controlled-benchmarks.yml' 'v1.0.0-alpha.6') (Context @{ Pins = $pins })
    Check 'every reason that applies is listed' ($d.Reasons.Count -eq 4)
    Check 'a 30-day minimum applies with no age filter' ((Get-RunDecision (Run 8 10) (Context @{ OlderThanDays = 0 })).Action -eq 'keep')
    Check 'a longer age filter raises the minimum' ((Get-RunDecision (Run 9 45) (Context @{ OlderThanDays = 60 })).Reasons -contains 'younger than 60 days (45 days old)')
    Check 'a shorter age filter never lowers it' ((Get-RunDecision (Run 10 20) (Context @{ OlderThanDays = 7 })).Action -eq 'keep')
    $d = Get-RunDecision (Run 11) (Context @{ Workflows = @('ci.yml') })
    Check 'filter: another workflow is not selected' ($d.Action -eq 'keep' -and !$d.Protected -and $d.Reasons -contains 'not selected: tests.yml is another workflow')
    Check 'filter: the selected workflow is' ((Get-RunDecision (Run 12) (Context @{ Workflows = @('tests.yml') })).Action -eq 'delete')
    Check 'filter: another result is not selected' ((Get-RunDecision (Run 13) (Context @{ Conclusion = 'failure' })).Action -eq 'keep')
    Check 'filter: the selected result is' ((Get-RunDecision (Run 14 -conclusion 'failure') (Context @{ Conclusion = 'failure' })).Action -eq 'delete')
    foreach ($field in 'status', 'created_at', 'path', 'head_sha') {
        $broken = Run 15; $broken.$field = $null
        MustFail "a run without $field is not decided" { Get-RunDecision $broken (Context) } "*has no $field*"
    }

    # ---- Reading every page -----------------------------------------------------------------------------------------
    $all = 1..250 | ForEach-Object { [pscustomobject]@{ id = $_ } }
    $pageOf = { param($items, $page, $total) [pscustomobject]@{ total_count = $total; things = @($items | Select-Object -Skip (($page - 1) * 100) -First 100) } }
    $got = Get-AllPages -What 'things' -ItemsProperty 'things' -FetchPage { param($p) & $pageOf $all $p 250 }
    Check 'paging: 250 items over three pages' ($got.Count -eq 250 -and $got[249].id -eq 250)
    $got = Get-AllPages -What 'things' -ItemsProperty 'things' -FetchPage { param($p) & $pageOf @($all | Select-Object -First 200) $p 200 }
    Check 'paging: an exact multiple of the page size ends on an empty page' ($got.Count -eq 200)
    $got = Get-AllPages -What 'tags' -ItemsProperty '' -FetchPage { param($p) , @($all | Select-Object -Skip (($p - 1) * 100) -First 100) }
    Check 'paging: a plain array endpoint' ($got.Count -eq 250)
    MustFail 'paging: a failed page' { Get-AllPages -What 'things' -ItemsProperty 'things' -FetchPage { param($p) if ($p -eq 2) { throw 'HTTP 502' }; & $pageOf $all $p 250 } } '*502*'
    MustFail 'paging: no response' { Get-AllPages -What 'things' -ItemsProperty 'things' -FetchPage { param($p) if ($p -eq 2) { return $null }; & $pageOf $all $p 250 } } '*no response*'
    MustFail 'paging: fewer items than the total' { Get-AllPages -What 'things' -ItemsProperty 'things' -FetchPage { param($p) & $pageOf $all $p 300 } } '*incomplete*'
    MustFail 'paging: the total changes while reading' { Get-AllPages -What 'things' -ItemsProperty 'things' -FetchPage { param($p) & $pageOf $all $p (249 + $p) } } '*changed*'
    MustFail 'paging: a page without the items' { Get-AllPages -What 'things' -ItemsProperty 'things' -FetchPage { param($p) [pscustomobject]@{ total_count = 1 } } } '*no things*'
    MustFail 'paging: a page without a total' { Get-AllPages -What 'things' -ItemsProperty 'things' -FetchPage { param($p) [pscustomobject]@{ things = @() } } } '*total_count*'
    $dup = { param($p) $page = & $pageOf $all $p 250; if ($p -eq 2) { $page.things[0] = [pscustomobject]@{ id = 100 } }; $page }
    MustFail 'paging: a record repeated across pages, with the total still adding up' { Get-AllPages -What 'things' -ItemsProperty 'things' -FetchPage $dup } '*came back twice*'
    MustFail 'paging: a record repeated within one page' { Get-AllPages -What 'things' -ItemsProperty 'things' -FetchPage { param($p) [pscustomobject]@{ total_count = 2; things = @([pscustomobject]@{ id = 7 }, [pscustomobject]@{ id = 7 }) } } } '*came back twice*'
    MustFail 'paging: an item without its key' { Get-AllPages -What 'things' -ItemsProperty 'things' -FetchPage { param($p) [pscustomobject]@{ total_count = 1; things = @([pscustomobject]@{ name = 'x' }) } } } '*has no id*'
    MustFail 'paging: a tag repeated across pages of a plain array' { Get-AllPages -What 'tags' -ItemsProperty '' -KeyProperty 'name' -FetchPage { param($p) if ($p -eq 1) { , @(1..100 | ForEach-Object { [pscustomobject]@{ name = "t$_" } }) } else { , @([pscustomobject]@{ name = 't1' }) } } } '*name t1 came back twice*'
    MustFail 'paging: a list that never ends' { Get-AllPages -What 'things' -ItemsProperty 'things' -MaxPages 5 -FetchPage { param($p) & $pageOf (1..600 | ForEach-Object { [pscustomobject]@{ id = $_ } }) $p 600 } } '*did not end*'

    # ---- Remove-ActionsRuns.ps1 end to end, against a mocked API ----------------------------------------------------
    $global:GeiMock_api = @{}
    $global:GeiMock_deletes = [System.Collections.Generic.List[string]]::new()
    $global:GeiMock_fail = @{}
    function global:gh {
        $path = $args[1]
        if ($args -contains '-X' -and $args -contains 'DELETE') { $global:GeiMock_deletes.Add($args[3]); $global:LASTEXITCODE = 0; return }
        $base = $path -replace '[?&]per_page=\d+&page=(\d+)$', ''
        $page = if ($path -match 'page=(\d+)$') { [int]$Matches[1] } else { 1 }
        if ($global:GeiMock_fail.ContainsKey($base)) { $global:LASTEXITCODE = 1; return }
        $global:LASTEXITCODE = 0
        ConvertTo-Json -InputObject (& $global:GeiMock_api[$base] $page) -Depth 6 -Compress
    }
    $runs = @(
        (Run 101), (Run 102 5), (Run 103 -file 'controlled-benchmarks.yml'), (Run 104), (Run 105 -branch 'v1.0.0-alpha.6'),
        (Run 106), (Run 107 -file 'cleanup-actions.yml')
    )
    # Remove-ActionsRuns.ps1 decides against the real clock: the same ages, from now.
    foreach ($r in $runs) { $r.created_at = [DateTimeOffset]::UtcNow.AddDays(-($now - [DateTimeOffset]::Parse($r.created_at)).TotalDays).ToString('o') }
    function Set-Api([object[]] $runList, [int] $runTotal = -1, [int] $refs = 1, [string[]] $refNames = @(), [object[]] $tagList = $null) {
        $t = if ($runTotal -ge 0) { $runTotal } else { $runList.Count }
        $global:GeiMock_api['repos/o/r/actions/runs'] = { param($p) [pscustomobject]@{ total_count = $t; workflow_runs = @($runList | Select-Object -Skip (($p - 1) * 100) -First 100) } }.GetNewClosure()
        $global:GeiMock_api['repos/o/r/actions/artifacts'] = { param($p) [pscustomobject]@{ total_count = 2; artifacts = @(if ($p -eq 1) {
            [pscustomobject]@{ id = 1; name = 'benchmark-runs-ubuntu-latest-abc'; expired = $false; workflow_run = [pscustomobject]@{ id = 104 } }
            [pscustomobject]@{ id = 2; name = 'benchmark-runs-ubuntu-latest-def'; expired = $true; workflow_run = [pscustomobject]@{ id = 106 } } }) } }
        $tl = if ($null -ne $tagList) { $tagList } else { @([pscustomobject]@{ name = 'v1.0.0-alpha.6'; commit = [pscustomobject]@{ sha = 'c' * 40 } }) }
        $global:GeiMock_api['repos/o/r/tags'] = { param($p) , @(if ($p -eq 1) { $tl }) }.GetNewClosure()
        $rn = if ($refNames.Count) { $refNames } else { @('v1.0.0-alpha.6') + @(2..$refs | Where-Object { $refs -ge 2 } | ForEach-Object { "v0.$_" }) }
        $global:GeiMock_api['repos/o/r/git/matching-refs/tags'] = { param($p) , @($rn | ForEach-Object { [pscustomobject]@{ ref = "refs/tags/$_" } }) }.GetNewClosure()
    }
    $pinFile = Write-Pins @('101 forever pinned for the test')
    $summary = Join-Path $root 'summary.md'
    $invoke = { param([switch] $Dry) $global:GeiMock_deletes.Clear(); & $remove -Repo 'o/r' -DryRun:$Dry -PinsFile $pinFile -CurrentRunId 1 -Summary $summary *> $null }

    Set-Api $runs
    & $invoke -Dry
    $text = Get-Content -LiteralPath $summary -Raw
    Check 'end to end: a dry run sends no DELETE' ($global:GeiMock_deletes.Count -eq 0)
    Check 'end to end: the dry run counts only the unprotected run' ($text -match 'Would delete \*\*1\*\* of 7 workflow runs')
    Check 'end to end: every run is listed with its reasons' (([regex]::Matches($text, '(?m)^\| 10[1-7] \|')).Count -eq 7)
    Check 'end to end: the pinned run is explained' ($text -match '\| 101 \|.*pinned until forever: pinned for the test')
    Check 'end to end: the run with an expired artifact is not protected by it' ($text -match '\| 106 \|.*would delete')
    Remove-Item -LiteralPath $summary
    & $invoke
    Check 'end to end: without dry run, only the unprotected run is deleted (mocked)' ($global:GeiMock_deletes.Count -eq 1 -and $global:GeiMock_deletes[0] -eq 'repos/o/r/actions/runs/106')
    Remove-Item -LiteralPath $summary

    $failures = @(
        @{ Name = 'the runs cannot be listed'; Setup = { Set-Api $runs; $global:GeiMock_fail['repos/o/r/actions/runs'] = $true } }
        @{ Name = 'the artifacts cannot be listed'; Setup = { Set-Api $runs; $global:GeiMock_fail['repos/o/r/actions/artifacts'] = $true } }
        @{ Name = 'the tags cannot be listed'; Setup = { Set-Api $runs; $global:GeiMock_fail['repos/o/r/tags'] = $true } }
        @{ Name = 'the tag refs cannot be listed'; Setup = { Set-Api $runs; $global:GeiMock_fail['repos/o/r/git/matching-refs/tags'] = $true } }
        @{ Name = 'fewer runs than the total'; Setup = { Set-Api $runs 8 } }
        @{ Name = 'fewer tags than tag refs'; Setup = { Set-Api $runs -1 2 } }
        @{ Name = 'as many tags as tag refs but other names'; Setup = { Set-Api $runs -refNames @('v9.9.9') } }
        @{ Name = 'tag names that differ only in case'; Setup = { Set-Api $runs -refNames @('V1.0.0-ALPHA.6') } }
        @{ Name = 'a tag without its commit'; Setup = { Set-Api $runs -tagList @([pscustomobject]@{ name = 'v1.0.0-alpha.6'; commit = $null }) } }
        @{ Name = 'the same run on two pages'; Setup = { $many = @(1..100 | ForEach-Object { Run (1000 + $_) 2 }) + @(Run 1001 2); Set-Api $many } }
        @{ Name = 'a run without its creation time'; Setup = { $broken = @($runs | ForEach-Object { $_.PSObject.Copy() }); $broken[3].created_at = $null; Set-Api $broken } }
    )
    foreach ($case in $failures) {
        $global:GeiMock_fail = @{}
        & $case.Setup
        $threw = $false
        try { & $invoke } catch { $threw = $true }
        Check "end to end: stops before deleting anything when $($case.Name)" ($threw -and $global:GeiMock_deletes.Count -eq 0)
    }
    $global:GeiMock_fail = @{}
    Set-Api $runs
    $global:GeiMock_api['repos/o/r/actions/artifacts'] = { param($p) [pscustomobject]@{ total_count = 1; artifacts = @(if ($p -eq 1) { [pscustomobject]@{ id = 1; name = 'benchmark-runs-x-abc'; expired = $false } }) } }
    $threw = $false
    try { & $invoke } catch { $threw = $true }
    Check 'end to end: stops when a stored benchmark artifact does not name its run' ($threw -and $global:GeiMock_deletes.Count -eq 0)
    Set-Api $runs
    $badPins = Write-Pins @('101 someday why')
    $threw = $false
    try { $global:GeiMock_deletes.Clear(); & $remove -Repo 'o/r' -PinsFile $badPins -CurrentRunId 1 *> $null } catch { $threw = $true }
    Check 'end to end: stops when the pin list does not parse' ($threw -and $global:GeiMock_deletes.Count -eq 0)

    # The committed pin list parses.
    $committed = Read-RetentionPins (Join-Path $PSScriptRoot '../actions-retention-pins.txt')
    Check "the committed pin list parses ($($committed.Count) pins)" ($committed.Count -gt 0)

    Write-Output "Actions retention: $checks checks passed."
} finally {
    Remove-Item function:global:gh -ErrorAction SilentlyContinue
    Remove-Variable GeiMock_api, GeiMock_deletes, GeiMock_fail -Scope Global -ErrorAction SilentlyContinue
    if (!$env:GEI_KEEP_TEMP) { Remove-Item -Recurse -Force -LiteralPath $root -ErrorAction SilentlyContinue }
}
