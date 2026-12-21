# Picks, for each platform the Tests job ran on, the report artifact of that job's latest execution in this workflow
# run, downloads it into <OutDir>/test-results-<os>, and checks that it is that execution's: fails closed otherwise.
#
#   pwsh .github/scripts/Select-TestReports.ps1 -Platforms '["ubuntu-latest", ...]' -RunId <id> -Attempt <n> `
#        -Sha <commit> -OutDir test-results -Repository owner/repo          (on GitHub: needs GH_TOKEN, actions: read)
#   ... -DataDir <folder>                                                   (negative controls: Test-CIGates.ps1)
#   -RequireSuccess also fails when the latest execution of a platform's job did not succeed.
#
# Each Tests job uploads test-results-<os>-attempt-<n>, n being the run attempt that executed it, with a
# report-identity.txt inside (run id, attempt, platform, commit). A re-run of failed jobs makes a new attempt in which
# the jobs that were not re-run are listed again with the start and end times of the execution they carry over; so the
# latest execution of a platform's job is the earliest attempt from which its times stay the same. Its artifact must
# exist exactly once, no later attempt may have one for that platform, and its identity must match: a missing,
# duplicated, mismatched or newer-but-absent report fails, and an older report is never used in its place.
#
# -DataDir holds what the GitHub API would return: attempt-<n>-jobs.json (the jobs of each attempt, 1..Attempt, as
# {"jobs": [...]}), artifacts.json (as {"artifacts": [...]}) and artifacts/<artifact id>/ (each artifact's files).
param(
    [Parameter(Mandatory)] [string]$Platforms,
    [Parameter(Mandatory)] [string]$RunId,
    [Parameter(Mandatory)] [int]$Attempt,
    [Parameter(Mandatory)] [string]$Sha,
    [Parameter(Mandatory)] [string]$OutDir,
    [string]$Repository,
    [string]$DataDir,
    [string]$JobPrefix = 'Tests / Test',
    # Every selected execution must have succeeded (used when the Tests job as a whole reports success).
    [switch]$RequireSuccess
)
$ErrorActionPreference = 'Stop'
if ([bool]$Repository -eq [bool]$DataDir) { throw 'Give exactly one of -Repository (GitHub) or -DataDir (recorded data).' }
if ($Attempt -lt 1) { throw "Attempt $Attempt is not a run attempt." }

function Get-Json([string]$Path, [string]$Api) {
    if ($DataDir) {
        $file = Join-Path $DataDir $Path
        if (!(Test-Path -LiteralPath $file)) { throw "Missing recorded data: $Path" }
        return Get-Content -Raw -LiteralPath $file | ConvertFrom-Json
    }
    $pages = @()
    for ($page = 1; ; $page++) {
        $text = gh api "$Api$(if ($Api.Contains('?')) { '&' } else { '?' })per_page=100&page=$page"
        if ($LASTEXITCODE -ne 0) { throw "GitHub API call failed: $Api" }
        $json = $text | ConvertFrom-Json
        $items = @($json.jobs) + @($json.artifacts) | Where-Object { $_ }
        $pages += $items
        if ($items.Count -lt 100) { break }
    }
    return [pscustomobject]@{ jobs = $pages; artifacts = $pages }
}

$platformList = @($Platforms | ConvertFrom-Json)
if ($platformList.Count -eq 0) { throw 'No platforms given.' }

$jobs = @{}
for ($n = 1; $n -le $Attempt; $n++) {
    $jobs[$n] = @((Get-Json "attempt-$n-jobs.json" "repos/$Repository/actions/runs/$RunId/attempts/$n/jobs").jobs)
}
$artifacts = @((Get-Json 'artifacts.json' "repos/$Repository/actions/runs/$RunId/artifacts").artifacts)

function Get-Job([int]$n, [string]$name) {
    $found = @($jobs[$n] | Where-Object { $_.name -eq $name })
    if ($found.Count -gt 1) { throw "Attempt $n lists $($found.Count) jobs named '$name'." }
    return $found | Select-Object -First 1
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$rows = @()
foreach ($os in $platformList) {
    $name = "$JobPrefix ($os)"
    $job = Get-Job $Attempt $name
    if (!$job) { throw "Attempt $Attempt has no job '$name'." }
    if (!$job.started_at -or !$job.completed_at) { throw "'$name' did not run to an end in attempt $Attempt (status $($job.status), conclusion $($job.conclusion))." }
    if ($RequireSuccess -and $job.conclusion -ne 'success') { throw "'$name' ended '$($job.conclusion)' in its latest execution, yet success was required." }
    # The attempt that executed it: step back while the previous attempt lists the same execution.
    $executed = $Attempt
    while ($executed -gt 1) {
        $previous = Get-Job ($executed - 1) $name
        if (!$previous -or $previous.started_at -ne $job.started_at -or $previous.completed_at -ne $job.completed_at) { break }
        $executed--
    }
    $wanted = "test-results-$os-attempt-$executed"
    $mine = @($artifacts | Where-Object { $_.name -eq $wanted })
    if ($mine.Count -eq 0) { throw "No report for $os from its latest execution (attempt $executed): $wanted is missing. An older report is never used instead." }
    if ($mine.Count -gt 1) { throw "$($mine.Count) artifacts are named $wanted; the report is ambiguous." }
    $artifact = $mine[0]
    if ($artifact.expired) { throw "$wanted has expired." }
    $later = @($artifacts | Where-Object { $_.name -match "^test-results-$([regex]::Escape($os))-attempt-(\d+)$" -and [int]$Matches[1] -gt $executed })
    if ($later.Count -gt 0) { throw "$os has a report from a later attempt ($($later.name -join ', ')) than its latest execution (attempt $executed)." }
    $stray = @($artifacts | Where-Object { $_.name -eq "test-results-$os" })
    if ($stray.Count -gt 0) { throw "$os has a report without an attempt in its name (test-results-$os); it cannot be told apart." }
    if ($artifact.workflow_run -and $artifact.workflow_run.id -and "$($artifact.workflow_run.id)" -ne "$RunId") { throw "$wanted belongs to run $($artifact.workflow_run.id), not $RunId." }

    $target = Join-Path $OutDir "test-results-$os"
    if (Test-Path -LiteralPath $target) { throw "$target already exists." }
    New-Item -ItemType Directory -Path $target | Out-Null
    if ($DataDir) {
        $source = Join-Path (Join-Path $DataDir 'artifacts') "$($artifact.id)"
        if (!(Test-Path -LiteralPath $source)) { throw "Missing recorded artifact $($artifact.id)." }
        Copy-Item -Path (Join-Path $source '*') -Destination $target -Recurse
    }
    else {
        $zip = Join-Path ([IO.Path]::GetTempPath()) "gei-report-$($artifact.id).zip"
        $api = if ($env:GITHUB_API_URL) { $env:GITHUB_API_URL } else { 'https://api.github.com' }
        # The zip URL redirects to storage; PowerShell drops the Authorization header on that redirect.
        Invoke-WebRequest -Uri "$api/repos/$Repository/actions/artifacts/$($artifact.id)/zip" -OutFile $zip `
            -Headers @{ Authorization = "Bearer $env:GH_TOKEN"; Accept = 'application/vnd.github+json' }
        Expand-Archive -LiteralPath $zip -DestinationPath $target
        Remove-Item -LiteralPath $zip
    }

    $identityFile = Join-Path $target 'report-identity.txt'
    if (!(Test-Path -LiteralPath $identityFile)) { throw "$wanted has no report-identity.txt." }
    $identity = @{}
    foreach ($line in Get-Content -LiteralPath $identityFile) {
        $key, $value = $line -split '=', 2
        if ($identity.ContainsKey($key)) { throw "$wanted's identity names $key twice." }
        $identity[$key] = $value
    }
    $expected = [ordered]@{ run_id = "$RunId"; run_attempt = "$executed"; platform = $os; commit = $Sha }
    foreach ($key in $expected.Keys) {
        if ($identity[$key] -ne $expected[$key]) { throw "$wanted is not the report of $os, run $RunId attempt $executed, commit ${Sha}: its $key is '$($identity[$key])'." }
    }
    if ($identity.Count -ne $expected.Count) { throw "$wanted's identity has fields this check does not know." }
    Remove-Item -LiteralPath $identityFile
    $rows += "| $os | $executed | $($artifact.id) | $($job.conclusion) |"
}
'| Platform | Attempt of its latest execution | Artifact | Job |', '| --- | ---: | ---: | --- |' + $rows | Write-Output
