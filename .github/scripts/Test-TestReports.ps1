# Validate actual runner evidence independently of the process exit code.
param(
    [Parameter(Mandatory)] [string] $Directory,
    [int] $MinimumPassed = 1478
)
$ErrorActionPreference = 'Stop'
foreach ($suite in @('tests', 'differential')) {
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
    foreach ($key in @('tests', 'passed', 'failed')) {
        if ($null -eq $summary.$key -or "$($summary.$key)" -notmatch '^\d+$') {
            throw "Invalid CTRF count $key in $jsonPath"
        }
    }
    $minimum = if ($suite -eq 'tests') { $MinimumPassed } else { 1 }
    if ($summary.passed -lt $minimum -or $summary.failed -ne 0 -or $summary.tests -lt $summary.passed) {
        throw "Unexpected test counts in ${jsonPath}: $($summary | ConvertTo-Json -Compress)"
    }
    $entries = @($report.results.tests | Where-Object { $null -ne $_ })
    if (@($entries | Where-Object status -eq 'passed').Count -ne $summary.passed -or
        @($entries | Where-Object status -eq 'failed').Count -ne 0) {
        throw "CTRF entries disagree with summary: $jsonPath"
    }
    if ($suite -eq 'differential' -and !($entries | Where-Object { $_.status -eq 'passed' -and $_.name -like '*ComparePreCutoverCorpus*' })) {
        throw "Differential corpus did not pass: $jsonPath"
    }
    [xml]$junit = Get-Content -LiteralPath $xmlPath -Raw
    $cases = @($junit.SelectNodes('//testcase'))
    if ($cases.Count -lt $minimum -or $junit.SelectNodes('//testcase/failure | //testcase/error').Count -ne 0) {
        throw "Invalid or failing JUnit results: $xmlPath"
    }
    Write-Output "Verified $suite reports: $($summary.passed) passed."
}
