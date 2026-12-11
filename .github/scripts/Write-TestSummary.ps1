# Writes a job summary from the test runner's CTRF reports (--report-ctrf): counts per platform and suite, every failed
# test, and the skipped (explicit, opt-in) tests. Used by each Tests job for its own platform and by CI's "CI passed" job
# for all of them. A report's platform is the folder above it when it is test-results-<os>, else -Platform.
#
#   pwsh .github/scripts/Write-TestSummary.ps1 -Path <a .json report or a folder of them> [-Platform Linux] [-Summary file]
param(
    [Parameter(Mandatory)] [string[]] $Path,
    [string] $Platform,
    [string] $Title = 'Test results',
    [string] $Summary
)

$ErrorActionPreference = 'Stop'
function Get-PlatformName([string] $text) {
    switch -regex ($text) { 'ubuntu|linux' { 'Linux'; break } 'windows' { 'Windows'; break } 'macos' { 'macOS'; break } default { $text } }
}

$files = @(foreach ($p in $Path) {
    if (Test-Path -LiteralPath $p -PathType Container) { Get-ChildItem -LiteralPath $p -Recurse -Filter '*.json' } elseif (Test-Path -LiteralPath $p) { Get-Item -LiteralPath $p }
})
$reports = foreach ($file in $files | Sort-Object FullName) {
    $json = Get-Content -LiteralPath $file.FullName -Raw -Encoding utf8 | ConvertFrom-Json
    if (!$json.results) { continue }
    $folder = Split-Path -Leaf (Split-Path -Parent $file.FullName)
    [pscustomobject]@{
        Platform = if ($folder -like 'test-results-*') { Get-PlatformName $folder.Substring(13) } elseif ($Platform) { $Platform } else { $folder }
        Suite = [IO.Path]::GetFileNameWithoutExtension($file.Name)
        Summary = $json.results.summary
        Tests = @($json.results.tests)
    }
}

$md = [System.Collections.Generic.List[string]]::new()
$md.Add("## $Title")
$md.Add('')
if (!$reports) {
    $md.Add('❌ No test report was found: the tests did not run or did not finish.')
} else {
    $failedTotal = ($reports | ForEach-Object { [int]$_.Summary.failed } | Measure-Object -Sum).Sum
    $md.Add($(if ($failedTotal) { "❌ $failedTotal failed." } else { '✅ No test failed.' }))
    $md.Add('')
    $md.Add('| Platform | Suite | Total | Passed | Failed | Skipped | Time |')
    $md.Add('| --- | --- | ---: | ---: | ---: | ---: | ---: |')
    foreach ($r in $reports) {
        $s = $r.Summary
        $seconds = [math]::Round(([long]$s.stop - [long]$s.start) / 1000)
        # The runner reports explicit (not run) tests as pending.
        $notRun = [int]$s.skipped + [int]$s.pending
        $md.Add("| $($r.Platform) | $($r.Suite) | $($s.tests) | $($s.passed) | $(if ($s.failed) { "**$($s.failed)**" } else { 0 }) | $notRun | ${seconds} s |")
    }
    $failed = @(foreach ($r in $reports) { foreach ($t in $r.Tests | Where-Object status -eq 'failed') { [pscustomobject]@{ Platform = $r.Platform; Test = $t } } })
    if ($failed.Count) {
        $md.Add('')
        $md.Add('### Failed tests')
        $md.Add('')
        foreach ($f in $failed | Select-Object -First 100) {
            $message = if ($f.Test.message) { ': ' + (($f.Test.message -split "`n")[0] -replace '\|', '\|') } else { '' }
            $md.Add("- **$($f.Platform)** ``$($f.Test.name)``$message")
        }
    }
    # Skipped tests are the explicit (opt-in) ones; list them once.
    $skipped = @($reports | ForEach-Object { $_.Tests } | Where-Object status -in 'skipped', 'pending' | ForEach-Object name | Sort-Object -Unique)
    if ($skipped.Count) {
        $md.Add('')
        $md.Add("<details><summary>Skipped: $($skipped.Count) explicit tests (run only when asked for)</summary>")
        $md.Add('')
        foreach ($name in $skipped) { $md.Add("- ``$name``") }
        $md.Add('')
        $md.Add('</details>')
    }
}
$md | Write-Output
if ($Summary) { $md | Add-Content -LiteralPath $Summary -Encoding utf8 }
