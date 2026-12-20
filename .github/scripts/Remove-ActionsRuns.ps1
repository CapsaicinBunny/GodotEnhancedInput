# Deletes finished GitHub Actions workflow runs (with their logs and artifacts) of one repository that no retention
# rule protects (ActionsRetention.ps1: the cleanup's own runs, runs younger than 30 days, controlled benchmark runs,
# runs with stored benchmark results, tagged releases, and runs pinned in .github/actions-retention-pins.txt). Run by
# .github/workflows/cleanup-actions.yml; locally with the GitHub CLI signed in:
#
#   pwsh .github/scripts/Remove-ActionsRuns.ps1 -Repo owner/name -DryRun
#
# The report lists every run with its decision and every reason for it. When the runs, artifacts or tags cannot be
# listed completely, or the pin list does not parse, it stops before deleting anything.
param(
    [Parameter(Mandatory)] [string] $Repo,
    [switch] $DryRun,
    [int] $OlderThanDays = 0,
    [string] $Workflows = '',
    [ValidateSet('any', 'success', 'failure', 'cancelled', 'skipped', 'timed_out', 'startup_failure')] [string] $Conclusion = 'any',
    [bool] $DeleteCaches = $false,
    [int] $MaxDeletions = 1000,
    [long] $CurrentRunId = 0,
    [string] $PinsFile = (Join-Path $PSScriptRoot '../actions-retention-pins.txt'),
    [string] $Summary
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ActionsRetention.ps1')

function Invoke-GhJson([string] $path) {
    $out = & gh api $path
    if ($LASTEXITCODE) { throw "gh api $path failed ($LASTEXITCODE)." }
    $text = ($out -join "`n").Trim()
    if (!$text) { throw "gh api $path returned nothing." }
    return ConvertFrom-Json -InputObject $text -NoEnumerate
}
function Get-Listed([string] $path, [string] $what, [string] $items, [string] $key = 'id') {
    $sep = if ($path.Contains('?')) { '&' } else { '?' }
    Get-AllPages -What $what -ItemsProperty $items -KeyProperty $key -FetchPage { param($page) Invoke-GhJson "$path${sep}per_page=$($script:PageSize)&page=$page" }
}

$pins = Read-RetentionPins $PinsFile
Write-Output "Listing workflow runs, artifacts and tags of $Repo…"
$runs = Get-Listed "repos/$Repo/actions/runs" 'workflow runs' 'workflow_runs'
$artifacts = Get-Listed "repos/$Repo/actions/artifacts" 'artifacts' 'artifacts'
$tags = Get-Listed "repos/$Repo/tags" 'tags' '' 'name'
# The tags list has no total: check it against the tag refs, name by name, so neither a short read nor a list of the
# same length holding other tags can unprotect a release.
$tagRefs = Invoke-GhJson "repos/$Repo/git/matching-refs/tags"
$refNames = @($tagRefs | ForEach-Object { [string]$_.ref } | Where-Object { $_.StartsWith('refs/tags/') } | ForEach-Object { $_.Substring(10) })
$tagDiff = @(Compare-Object -ReferenceObject @($refNames | Sort-Object) -DifferenceObject @($tags | ForEach-Object { [string]$_.name } | Sort-Object) -CaseSensitive)
if ($refNames.Count -ne $tags.Count -or $tagDiff.Count) {
    $onlyRefs = @($tagDiff | Where-Object SideIndicator -eq '<=' | ForEach-Object InputObject) -join ', '
    $onlyTags = @($tagDiff | Where-Object SideIndicator -eq '=>' | ForEach-Object InputObject) -join ', '
    throw "Listing tags: $($tags.Count) tags and $($refNames.Count) tag refs do not match (only in refs: $(if ($onlyRefs) { $onlyRefs } else { 'none' }); only in tags: $(if ($onlyTags) { $onlyTags } else { 'none' })); incomplete."
}
foreach ($t in $tags) { if (!$t.commit -or !$t.commit.sha) { throw "Listing tags: tag $($t.name) has no commit." } }

$benchmarkRuns = [System.Collections.Generic.HashSet[long]]::new()
foreach ($a in $artifacts) {
    if ($a.expired -or !([string]$a.name).StartsWith('benchmark-runs-')) { continue }
    if ($null -eq $a.workflow_run -or !$a.workflow_run.id) { throw "Artifact $($a.name) ($($a.id)) does not name its run: cannot protect it." }
    [void]$benchmarkRuns.Add([long]$a.workflow_run.id)
}
$context = [pscustomobject]@{
    CurrentRunId = $CurrentRunId
    Now = [DateTimeOffset]::UtcNow
    OlderThanDays = $OlderThanDays
    Workflows = @($Workflows -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    Conclusion = $Conclusion
    BenchmarkRuns = $benchmarkRuns
    TagNames = [System.Collections.Generic.HashSet[string]]::new([string[]]@($tags | ForEach-Object name))
    TagShas = [System.Collections.Generic.HashSet[string]]::new([string[]]@($tags | ForEach-Object { $_.commit.sha }))
    Pins = $pins
}

# Every run is decided before anything is deleted, so a run the rules cannot read stops the whole cleanup.
$plan = @(foreach ($run in $runs) { $d = Get-RunDecision $run $context; [pscustomobject]@{ Run = $run; Action = $d.Action; Reasons = $d.Reasons } })
$toDelete = @($plan | Where-Object Action -eq 'delete' | Select-Object -First $MaxDeletions)
$over = @($plan | Where-Object Action -eq 'delete').Count - $toDelete.Count
$listedIds = [System.Collections.Generic.HashSet[long]]::new([long[]]@($runs | ForEach-Object { [long]$_.id }))
$missingPins = @($pins.Values | Where-Object { !$listedIds.Contains($_.Run) } | Sort-Object Run)

$deleted = 0; $failed = [System.Collections.Generic.List[string]]::new()
if (!$DryRun) {
    foreach ($item in $toDelete) {
        $r = $item.Run
        & gh api -X DELETE "repos/$Repo/actions/runs/$($r.id)" --silent
        if ($LASTEXITCODE) { $failed.Add("$($r.id) ($($r.name))") } else { $deleted++ }
    }
}

$cachesDeleted = 0; $cacheCount = 0
if ($DeleteCaches) {
    $caches = Get-Listed "repos/$Repo/actions/caches" 'caches' 'actions_caches'
    $cacheCount = $caches.Count
    if (!$DryRun) {
        foreach ($c in $caches) {
            & gh api -X DELETE "repos/$Repo/actions/caches/$($c.id)" --silent
            if ($LASTEXITCODE) { $failed.Add("cache $($c.key)") } else { $cachesDeleted++ }
        }
    }
}

# Report
function Cell([string] $s) { $s -replace '\|', '\|' }
$md = [System.Collections.Generic.List[string]]::new()
$verb = if ($DryRun) { 'Would delete' } else { 'Deleted' }
$md.Add("## Clean up Actions$(if ($DryRun) { ' (dry run: nothing deleted)' })")
$md.Add('')
$md.Add("$verb **$(if ($DryRun) { $toDelete.Count } else { $deleted })** of $($runs.Count) workflow runs$(if ($DeleteCaches) { " and $(if ($DryRun) { $cacheCount } else { $cachesDeleted }) caches" }).$(if ($over -gt 0) { " $over more match but are over the limit of $MaxDeletions; run it again." })")
$md.Add('')
$md.Add("Read completely: $($runs.Count) runs, $($artifacts.Count) artifacts ($($benchmarkRuns.Count) runs with stored benchmark results), $($tags.Count) tags, $($pins.Count) pins. Options: older than $(if ($OlderThanDays -gt 0) { "$OlderThanDays days" } else { 'any age' }) (never younger than $script:MinimumAgeDays days) · workflows: $(if ($context.Workflows.Count) { $context.Workflows -join ', ' } else { 'all' }) · conclusion: $Conclusion · delete caches: $DeleteCaches")
$md.Add('')
$md.Add('| Reason | Runs |')
$md.Add('| --- | ---: |')
$counts = @{}
foreach ($item in $plan) {
    $keys = if ($item.Action -eq 'delete') { @('delete: no protection applies') } else { @($item.Reasons | Where-Object { $_ -notlike 'pin expired*' } | ForEach-Object { 'keep: ' + ($_ -replace ' \(.*$', '' -replace ':.*$', '') }) }
    foreach ($k in $keys) { $counts[$k] = 1 + [int]$counts[$k] }
}
foreach ($k in $counts.Keys | Sort-Object) { $md.Add("| $(Cell $k) | $($counts[$k]) |") }
$md.Add('')
$md.Add('A run kept for several reasons is counted under each.')
if ($missingPins.Count) {
    $md.Add('')
    $md.Add("Pinned but not among the runs ($($missingPins.Count)): $(($missingPins | ForEach-Object { "$($_.Run) ($(Cell $_.Reason))" }) -join '; ').")
}
if ($failed.Count) {
    $md.Add('')
    $md.Add("### Failed to delete ($($failed.Count))")
    $md.Add('')
    foreach ($f in $failed) { $md.Add("- $f") }
}
$md.Add('')
$md.Add("<details><summary>Every run and why ($($plan.Count))</summary>")
$md.Add('')
$md.Add('| Run | Workflow | Event | Branch or tag | Commit | Result | Created | Decision | Why |')
$md.Add('| ---: | --- | --- | --- | --- | --- | --- | --- | --- |')
foreach ($item in $plan | Sort-Object { $_.Action -ne 'delete' }, { [long]$_.Run.id }) {
    $r = $item.Run
    $decision = if ($item.Action -eq 'delete') { if ($DryRun) { 'would delete' } else { 'delete' } } else { 'keep' }
    $md.Add("| $($r.id) | $(Cell $r.name) | $($r.event) | $(Cell $r.head_branch) | ``$(([string]$r.head_sha).Substring(0, 7))`` | $($r.conclusion) | $(([DateTimeOffset]::Parse([string]$r.created_at, [Globalization.CultureInfo]::InvariantCulture)).ToString('yyyy-MM-dd')) | $decision | $(Cell ($item.Reasons -join '; ')) |")
}
$md.Add('')
$md.Add('</details>')
$md | Write-Output
if ($Summary) { $md | Add-Content -LiteralPath $Summary -Encoding utf8 }
if ($failed.Count) { throw "$($failed.Count) deletions failed (listed above)." }
