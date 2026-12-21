# Validates a Tests job's reports (CTRF JSON and JUnit XML of the full suite, of the release measure and of the
# differential baseline) on their own evidence, independently of the runner's exit code:
# - both reports exist and parse, and list the same tests;
# - nothing failed, and at least -MinimumPassed tests of the full suite passed;
# - nothing was skipped: the only tests allowed not to run are the explicit (opt-in) ones, which the runner reports as
#   pending; with -SourceRoot each of those must be declared `Explicit = true` at the line the report names;
# - the release measure (#169, run in its own process) ran only ScriptCollectionReleaseTests, at least -MinimumRelease of
#   them, and the full suite none of them;
# - the differential baseline ran exactly one test, ComparePreCutoverCorpus, and it passed.
#
# The default floor is the suite's size, the one number tests.yml and ci.yml both rely on. Raise it when tests are
# added; lower it only in the change that removes tests on purpose. A discovery or filter problem that runs fewer tests,
# or a test turned explicit or skipped, then fails instead of passing.
#
#   pwsh .github/scripts/Test-TestReports.ps1 -Directory test-results [-SourceRoot .] [-MinimumPassed <n>] [-MinimumRelease <n>]
param(
    [Parameter(Mandatory)] [string] $Directory,
    [int] $MinimumPassed = 6368,
    [int] $MinimumRelease = 1014,
    [string] $SourceRoot
)
$ErrorActionPreference = 'Stop'

# The source line of a test that the report names by its absolute path on the machine it ran on (any OS), in this
# checkout.
function Get-DeclarationLine($test) {
    if ("$($test.filePath)" -notmatch '(?:^|[\\/])(GodotEnhancedInput\.Tests[\\/].+)$') { return $null }
    $file = Join-Path $SourceRoot ($Matches[1] -replace '[\\/]', [IO.Path]::DirectorySeparatorChar)
    if (!(Test-Path -LiteralPath $file -PathType Leaf) -or "$($test.line)" -notmatch '^\d+$') { return $null }
    $lines = @(Get-Content -LiteralPath $file)
    $index = [int]$test.line - 1
    if ($index -lt 0 -or $index -ge $lines.Count) { return $null }
    $lines[$index]
}

$releaseClass = 'GodotEnhancedInput.Tests.Users.ScriptCollectionReleaseTests.'
foreach ($suite in @('tests', 'release', 'differential')) {
    $jsonPath = Join-Path $Directory "$suite.json"
    $xmlPath = Join-Path $Directory "$suite.xml"
    foreach ($path in @($jsonPath, $xmlPath)) {
        if (!(Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -eq 0) {
            throw "Missing or empty required report: $path"
        }
    }
    $report = Get-Content -LiteralPath $jsonPath -Raw | ConvertFrom-Json
    $summary = $report.results.summary
    if ($null -eq $summary) { throw "Missing CTRF summary: $jsonPath" }
    $count = @{}
    foreach ($key in @('tests', 'passed', 'failed', 'pending', 'skipped', 'other')) {
        # A report may leave out pending, skipped and other; absent means none.
        $value = if ($null -eq $summary.$key -and $key -in 'pending', 'skipped', 'other') { 0 } else { $summary.$key }
        if ("$value" -notmatch '^\d+$') { throw "Invalid CTRF count $key in ${jsonPath}: $value" }
        $count[$key] = [int]$value
    }
    $compact = $summary | ConvertTo-Json -Compress
    $minimum = switch ($suite) { 'tests' { $MinimumPassed } 'release' { $MinimumRelease } default { 1 } }
    if ($count.failed -ne 0) { throw "Failed tests in ${jsonPath}: $compact" }
    if ($count.passed -lt $minimum) { throw "Too few tests passed in ${jsonPath}: $($count.passed), at least $minimum expected: $compact" }
    if ($count.skipped -ne 0 -or $count.other -ne 0) { throw "Skipped or unclassified tests in ${jsonPath}: $compact" }
    if ($count.tests -ne $count.passed + $count.pending) { throw "Test counts do not add up in ${jsonPath}: $compact" }

    $entries = @($report.results.tests | Where-Object { $null -ne $_ })
    $passed = @($entries | Where-Object status -eq 'passed')
    $pending = @($entries | Where-Object status -eq 'pending')
    if ($entries.Count -ne $count.tests -or $passed.Count -ne $count.passed -or $pending.Count -ne $count.pending) {
        throw "CTRF entries disagree with summary: $jsonPath"
    }
    # Theory rows can share a (truncated) display name, so names are compared as a multiset, not required unique.
    $names = @($entries | ForEach-Object { "$($_.name)" })

    # The release measure runs apart from the full suite: each of its tests in exactly one of the two.
    if ($suite -eq 'release') {
        $other = @($entries | Where-Object { "$($_.name)" -notlike "$releaseClass*" })
        if ($other.Count -ne 0) { throw "The release measure ran other tests: $($other[0].name) in $jsonPath" }
    } elseif ($suite -eq 'tests') {
        $measured = @($entries | Where-Object { "$($_.name)" -like "$releaseClass*" })
        if ($measured.Count -ne 0) { throw "The full suite ran release-measure tests, which run in their own process: $($measured[0].name) in $jsonPath" }
    }

    if ($suite -eq 'differential') {
        if ($entries.Count -ne 1 -or $passed.Count -ne 1 -or $passed[0].name -notlike '*ComparePreCutoverCorpus*') {
            throw "Differential corpus did not pass alone: $jsonPath"
        }
    } elseif ($SourceRoot) {
        # Explicit tests are the only ones allowed not to run.
        foreach ($test in $pending) {
            $declaration = Get-DeclarationLine $test
            if ("$declaration" -notmatch '\[(Fact|Theory)\(.*\bExplicit\s*=\s*true\b') {
                throw "A test did not run and is not declared explicit: $($test.name) at $($test.filePath):$($test.line)"
            }
        }
    }

    [xml]$junit = Get-Content -LiteralPath $xmlPath -Raw
    $cases = @($junit.SelectNodes('//testcase'))
    if ($junit.SelectNodes('//testcase/failure | //testcase/error | //testcase/skipped').Count -ne 0) {
        throw "Failing or skipped JUnit results: $xmlPath"
    }
    # Both reporters saw the same tests: one that only one of them lists was lost between discovery and the result.
    $junitNames = @($cases | ForEach-Object { $_.GetAttribute('name') })
    if ($cases.Count -ne $count.tests -or @(Compare-Object -CaseSensitive @($junitNames) @($names)).Count -ne 0) {
        throw "JUnit and CTRF reports list different tests ($($cases.Count) and $($count.tests)): $xmlPath"
    }
    $explicitNote = if ($suite -eq 'tests' -and $SourceRoot) { ', each declared Explicit' } else { '' }
    Write-Output "Verified $suite reports: $($count.passed) passed (at least $minimum), $($count.pending) explicit not run$explicitNote, none skipped or failed."
}
