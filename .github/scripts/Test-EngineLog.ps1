# Fails on engine and managed-bridge errors in the output of a test run that the suite does not provoke on purpose.
#
# A test run can pass while Godot reports errors on the side: a managed exception the C# bridge caught and logged
# ("ERROR: System.InvalidOperationException: Handle is not initialized."), a signal disconnected from a finalizer after
# its object was gone ("Attempt to disconnect a nonexistent connection"), a call the engine refused. Those are checked
# here, on the captured output, after the tests:
# - every line Godot starts with ERROR:, SCRIPT ERROR:, USER ERROR:, USER SCRIPT ERROR: or FATAL, and any line that says
#   "Handle is not initialized", "nonexistent connection" or "Program crashed", is an engine or bridge error;
# - except the add-on's own diagnostics ("ERROR: [GodotEnhancedInput] ..."), which tests provoke and assert on through
#   their log capture (a bridge error inside one, such as "Handle is not initialized", still counts);
# - each such line must match an entry of engine-log-allowlist.txt, the errors tests provoke on purpose, each entry
#   naming the test class that provokes it, and, when the entry says so, the lines after it ("after:", such as the C#
#   backtrace) and no more often per log than it allows ("max:"). With -SourceRoot, every named class must still exist.
# Every error line that no entry allows is printed (with what follows it: the engine's "at:" line and backtraces) and
# fails the check.
#
#   pwsh .github/scripts/Test-EngineLog.ps1 -Path <log file>... [-AllowList <file>] [-SourceRoot <checkout>]
[CmdletBinding(PositionalBinding = $false)]
param(
    [Parameter(Mandatory)] [string[]] $Path,
    [string] $AllowList = (Join-Path $PSScriptRoot 'engine-log-allowlist.txt'),
    [string] $SourceRoot
)
$ErrorActionPreference = 'Stop'

$entries = @(foreach ($line in Get-Content -LiteralPath $AllowList -Encoding utf8) {
    if ($line -match '^\s*(#|$)') { continue }
    if ($line -notmatch '^(?<class>[A-Za-z_][\w.]*)\s+\|\s+(?<pattern>.+?)(?:\s+\|\s+after:\s+(?<after>.+?))?(?:\s+\|\s+max:\s+(?<max>[1-9]\d*))?$') {
        throw "Unreadable allow-list entry: $line"
    }
    try {
        $regex = [regex]::new($Matches.pattern, 'Compiled, CultureInvariant')
        $after = if ($Matches.after) { [regex]::new($Matches.after, 'Compiled, CultureInvariant, Multiline') } else { $null }
    } catch { throw "Invalid pattern in the allow-list: $line" }
    [pscustomobject]@{
        Class = $Matches.class; Pattern = $Matches.pattern; Regex = $regex; After = $after
        Max = if ($Matches.max) { [int]$Matches.max } else { 0 }; Hits = 0; FileHits = 0
    }
})
# How many lines after an error line an entry's "after:" pattern is matched against (the engine's "at:" line, the
# "C# backtrace" heading and the first frames).
$afterLines = 6
if ($SourceRoot) {
    $sources = Get-ChildItem -LiteralPath (Join-Path $SourceRoot 'GodotEnhancedInput.Tests') -Recurse -Filter '*.cs' |
        ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw }
    $text = $sources -join "`n"
    foreach ($entry in $entries) {
        $short = ($entry.Class -split '\.')[-1]
        if ($text -notmatch "\bclass\s+$([regex]::Escape($short))\b") {
            throw "The allow-list names a test class that does not exist: $($entry.Class)"
        }
    }
}

$engineError = [regex]::new('^(ERROR|SCRIPT ERROR|USER ERROR|USER SCRIPT ERROR|FATAL)\b|Handle is not initialized|nonexistent connection|Program crashed', 'Compiled')
$ownDiagnostic = [regex]::new('^ERROR: \[GodotEnhancedInput\] ', 'Compiled')
$bridgeSignature = [regex]::new('Handle is not initialized|nonexistent connection|Program crashed', 'Compiled')
$ansi = [regex]::new('\x1b\[[0-9;]*[A-Za-z]', 'Compiled')
$unexpected = [System.Collections.Generic.List[string]]::new()
$total = 0
foreach ($file in $Path) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-Item -LiteralPath $file).Length -eq 0) {
        throw "Missing or empty test output: $file"
    }
    $lines = [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $file).Path)
    foreach ($entry in $entries) { $entry.FileHits = 0 }
    for ($i = 0; $i -lt $lines.Length; $i++) {
        $line = $ansi.Replace($lines[$i], '').TrimEnd()
        if (!$engineError.IsMatch($line)) { continue }
        if ($ownDiagnostic.IsMatch($line) -and !$bridgeSignature.IsMatch($line)) { continue }
        $total++
        $following = if ($i + 1 -lt $lines.Length) {
            @($lines[($i + 1)..([Math]::Min($i + $afterLines, $lines.Length - 1))] | ForEach-Object { $ansi.Replace($_, '').TrimEnd() }) -join "`n"
        } else { '' }
        $entry = $entries | Where-Object {
            $_.Regex.IsMatch($line) -and (!$_.After -or $_.After.IsMatch($following)) -and (!$_.Max -or $_.FileHits -lt $_.Max)
        } | Select-Object -First 1
        if ($entry) { $entry.Hits++; $entry.FileHits++; continue }
        $context = @($line) + @($lines[($i + 1)..([Math]::Min($i + 4, $lines.Length - 1))] | ForEach-Object { '    ' + $ansi.Replace($_, '').TrimEnd() })
        $unexpected.Add("$(Split-Path -Leaf $file):$($i + 1): $($context -join "`n")")
    }
}

foreach ($entry in $entries | Where-Object Hits) { Write-Output ("allowed {0,4}× {1}: {2}" -f $entry.Hits, $entry.Class, $entry.Pattern) }
if ($unexpected.Count) {
    foreach ($u in $unexpected) { Write-Output "::error::Unexpected engine error: $(($u -split "`n")[0])"; Write-Output $u }
    throw "$($unexpected.Count) of $total engine or bridge error lines are not provoked on purpose (none of .github/scripts/engine-log-allowlist.txt matches them)."
}
Write-Output "No unexpected engine or bridge error: $total error lines, each one a test provokes on purpose."
