# Deletes finished GitHub Actions workflow runs (with their logs and artifacts) of one repository, keeping by default the
# runs that hold stored benchmark results (unexpired benchmark-runs-* artifacts, which later benchmark runs compare
# with) and the runs of tagged releases (run on a tag, or on a commit a tag points to). Run by
# .github/workflows/cleanup-actions.yml; locally with the GitHub CLI signed in:
#
#   pwsh .github/scripts/Remove-ActionsRuns.ps1 -Repo owner/name -DryRun
#
# Never deletes a run that has not finished (queued, in progress, waiting) or the run executing this script.
param(
    [Parameter(Mandatory)] [string] $Repo,
    [switch] $DryRun = $true,
    [int] $OlderThanDays = 30,
    [string] $Workflows = '',
    [ValidateSet('any', 'success', 'failure', 'cancelled', 'skipped', 'timed_out', 'startup_failure')] [string] $Conclusion = 'any',
    [bool] $KeepBenchmarkResults = $true,
    [bool] $KeepTaggedReleases = $true,
    [bool] $DeleteCaches = $false,
    [int] $MaxDeletions = 1000,
    [long] $CurrentRunId = 0,
    [string] $Summary
)

$ErrorActionPreference = 'Stop'

function Get-GhList([string] $path, [string] $jq) {
    $lines = & gh api --paginate $path --jq $jq
    if ($LASTEXITCODE) { throw "gh api $path failed ($LASTEXITCODE)" }
    return @($lines | Where-Object { $_ } | ForEach-Object { $_ | ConvertFrom-Json })
}

Write-Output "Listing workflow runs of $Repo…"
$runs = Get-GhList "repos/$Repo/actions/runs?per_page=100" '.workflow_runs[] | {id, name, path, event, head_branch, head_sha, status, conclusion, created_at}'
$tags = if ($KeepTaggedReleases) { Get-GhList "repos/$Repo/tags?per_page=100" '.[] | {name, sha: .commit.sha}' } else { @() }
$benchmarkRuns = [System.Collections.Generic.HashSet[long]]::new()
if ($KeepBenchmarkResults) {
    $ids = Get-GhList "repos/$Repo/actions/artifacts?per_page=100" '.artifacts[] | select(.expired | not) | select(.name | startswith("benchmark-runs-")) | {id: .workflow_run.id}'
    foreach ($a in $ids) { [void]$benchmarkRuns.Add([long]$a.id) }
}
$tagNames = [System.Collections.Generic.HashSet[string]]::new([string[]]@($tags | ForEach-Object name))
$tagShas = [System.Collections.Generic.HashSet[string]]::new([string[]]@($tags | ForEach-Object sha))
$only = @($Workflows -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$cutoff = [DateTimeOffset]::UtcNow.AddDays(-$OlderThanDays)

# The first reason that applies keeps a run; a run no reason keeps is deleted.
function Get-Decision($run) {
    if ([long]$run.id -eq $CurrentRunId) { return 'keep: this cleanup run' }
    if ($run.status -ne 'completed') { return 'keep: not finished' }
    if ($recent.Contains([long]$run.id)) { return 'keep: latest success or failure' }
    if ($OlderThanDays -gt 0 -and [DateTimeOffset]::Parse($run.created_at) -gt $cutoff) { return "keep: newer than $OlderThanDays day(s)" }
    if ($only.Count -and $only -notcontains [IO.Path]::GetFileName($run.path)) { return 'keep: another workflow' }
    if ($Conclusion -ne 'any' -and $run.conclusion -ne $Conclusion) { return "keep: not $Conclusion" }
    if ($KeepBenchmarkResults -and $benchmarkRuns.Contains([long]$run.id)) { return 'keep: stored benchmark results' }
    if ($KeepTaggedReleases -and (($run.head_branch -and $tagNames.Contains($run.head_branch)) -or $tagShas.Contains($run.head_sha))) { return 'keep: tagged release' }
    return 'delete'
}

$recent = [System.Collections.Generic.HashSet[long]]::new()
foreach ($group in ($runs | Where-Object { $_.status -eq 'completed' -and $_.conclusion -in 'success', 'failure' } | Group-Object path, conclusion)) {
    $latest = $group.Group | Sort-Object created_at -Descending | Select-Object -First 1
    [void]$recent.Add([long]$latest.id)
}

$plan = foreach ($run in $runs) { [pscustomobject]@{ Run = $run; Decision = Get-Decision $run } }
$toDelete = @($plan | Where-Object Decision -eq 'delete' | Select-Object -First $MaxDeletions)
$over = @($plan | Where-Object Decision -eq 'delete').Count - $toDelete.Count

$deleted = 0; $failed = [System.Collections.Generic.List[string]]::new()
foreach ($item in $toDelete) {
    $r = $item.Run
    if ($DryRun) { continue }
    & gh api -X DELETE "repos/$Repo/actions/runs/$($r.id)" --silent
    if ($LASTEXITCODE) { $failed.Add("$($r.id) ($($r.name))") } else { $deleted++ }
}

$cachesDeleted = 0; $cacheCount = 0
if ($DeleteCaches) {
    $caches = Get-GhList "repos/$Repo/actions/caches?per_page=100" '.actions_caches[] | {id, key}'
    $cacheCount = $caches.Count
    if (!$DryRun) {
        foreach ($c in $caches) {
            & gh api -X DELETE "repos/$Repo/actions/caches/$($c.id)" --silent
            if ($LASTEXITCODE) { $failed.Add("cache $($c.key)") } else { $cachesDeleted++ }
        }
    }
}

# Report
$md = [System.Collections.Generic.List[string]]::new()
$verb = if ($DryRun) { 'Would delete' } else { 'Deleted' }
$md.Add("## Clean up Actions$(if ($DryRun) { ' (dry run: nothing deleted)' })")
$md.Add('')
$md.Add("$verb **$(if ($DryRun) { $toDelete.Count } else { $deleted })** of $($runs.Count) workflow runs$(if ($DeleteCaches) { " and $(if ($DryRun) { $cacheCount } else { $cachesDeleted }) caches" }).$(if ($over -gt 0) { " $over more match but are over the limit of $MaxDeletions; run it again." })")
$md.Add('')
$md.Add("Options: older than $(if ($OlderThanDays -gt 0) { "$OlderThanDays days" } else { 'any age' }) · workflows: $(if ($only.Count) { $only -join ', ' } else { 'all' }) · conclusion: $Conclusion · keep stored benchmark results: $KeepBenchmarkResults · keep tagged releases: $KeepTaggedReleases · delete caches: $DeleteCaches")
$md.Add('')
$md.Add('| Decision | Runs |')
$md.Add('| --- | ---: |')
foreach ($g in $plan | Group-Object Decision | Sort-Object Name) { $md.Add("| $($g.Name) | $($g.Count) |") }
if ($failed.Count) {
    $md.Add('')
    $md.Add("### Failed to delete ($($failed.Count))")
    $md.Add('')
    foreach ($f in $failed) { $md.Add("- $f") }
}
if ($toDelete.Count) {
    $md.Add('')
    $md.Add("<details><summary>$verb ($($toDelete.Count))</summary>")
    $md.Add('')
    $md.Add('| Run | Workflow | Event | Branch or tag | Commit | Result | Created |')
    $md.Add('| ---: | --- | --- | --- | --- | --- | --- |')
    foreach ($item in $toDelete | Select-Object -First 500) {
        $r = $item.Run
        $md.Add("| $($r.id) | $($r.name) | $($r.event) | $($r.head_branch) | ``$($r.head_sha.Substring(0, 7))`` | $($r.conclusion) | $(([DateTimeOffset]::Parse($r.created_at)).ToString('yyyy-MM-dd')) |")
    }
    $md.Add('')
    $md.Add('</details>')
}
$kept = @($plan | Where-Object { $_.Decision -in 'keep: stored benchmark results', 'keep: tagged release' })
if ($kept.Count) {
    $md.Add('')
    $md.Add("<details><summary>Kept for benchmark results or a tagged release ($($kept.Count))</summary>")
    $md.Add('')
    $md.Add('| Run | Workflow | Branch or tag | Commit | Why |')
    $md.Add('| ---: | --- | --- | --- | --- |')
    foreach ($item in $kept) { $r = $item.Run; $md.Add("| $($r.id) | $($r.name) | $($r.head_branch) | ``$($r.head_sha.Substring(0, 7))`` | $($item.Decision -replace '^keep: ', '') |") }
    $md.Add('')
    $md.Add('</details>')
}
$md | Write-Output
if ($Summary) { $md | Add-Content -LiteralPath $Summary -Encoding utf8 }
if ($failed.Count) { throw "$($failed.Count) deletions failed (listed above)." }
