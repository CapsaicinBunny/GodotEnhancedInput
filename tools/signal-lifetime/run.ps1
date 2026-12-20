# #169: the signal-lifetime game (game/Driver.cs) in the official Godot .NET player, on Windows. The same runs as run.sh.
#   pwsh tools/signal-lifetime/run.ps1 -Godot <Godot .NET console binary> [-Runs 3] [-Out <folder>] [-Addon <folder>] [-Modes "alloc:6000:4","collect:6000:4"]
#        [-Export debug|release [-Templates <folder>]]
# Use the console binary (Godot_v4.8-stable_mono_win64_console.exe): it prints the game's output.
# -Export runs the game exported with Godot's official export templates instead of the project in the player; -Templates
# is a folder holding windows_debug_x86_64.exe and windows_release_x86_64.exe from the official templates (default: the
# templates installed for this Godot).
param(
    [Parameter(Mandatory = $true)][string]$Godot,
    [int]$Runs = 3,
    [string]$Out = (Join-Path $env:TEMP "gei-signal-lifetime-logs"),
    [string]$Addon = "",
    [string[]]$Modes = @("alloc:6000:4", "collect:6000:4"),
    [string]$Project = (Join-Path $env:TEMP "gei-signal-lifetime-game"),
    [ValidateSet("", "debug", "release")][string]$Export = "",
    [string]$Templates = ""
)
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$repo = (Resolve-Path (Join-Path $here "..\..")).Path
if ($Addon -eq "") { $Addon = Join-Path $repo "addons\godot_enhanced_input" }

if (Test-Path $Project) { Remove-Item -Recurse -Force $Project }
New-Item -ItemType Directory -Force -Path (Join-Path $Project "addons"), $Out | Out-Null
Copy-Item (Join-Path $here "game\*") $Project -Exclude "*.csproj"
Copy-Item -Recurse $Addon (Join-Path $Project "addons\godot_enhanced_input")
$dotGodot = Join-Path $Project "addons\godot_enhanced_input\.godot"
if (Test-Path $dotGodot) { Remove-Item -Recurse -Force $dotGodot }
$sdk = [regex]::Match((Get-Content -Raw (Join-Path $repo "GodotEnhancedInput.csproj")), 'Sdk="Godot\.NET\.Sdk/([^"]+)"').Groups[1].Value
(Get-Content -Raw (Join-Path $here "game\SignalLifetimeGame.csproj")).Replace("GODOT_SDK_VERSION", $sdk) | Set-Content (Join-Path $Project "SignalLifetimeGame.csproj")
dotnet build (Join-Path $Project "SignalLifetimeGame.csproj") -c Debug *> (Join-Path $Out "build.log")
if ($LASTEXITCODE -ne 0) { Get-Content (Join-Path $Out "build.log"); throw "The signal-lifetime game does not build." }
& $Godot --headless --path $Project --import *> (Join-Path $Out "import.log")
$runner = $Godot
$runArgs = @("--headless", "--path", "`"$Project`"")
if ($Export -ne "") {
    # An exported game, as a player gets it: the official template, the game's assemblies published next to it.
    $custom = ""
    if ($Templates -ne "") {
        $template = (Join-Path $Templates "windows_$($Export)_x86_64.exe").Replace("\", "/")
        $custom = "custom_template/$Export=`"$template`""
    }
    @"
[preset.0]
name="Windows"
platform="Windows Desktop"
runnable=true
export_filter="all_resources"
include_filter=""
exclude_filter=""
export_path="export/game.exe"

[preset.0.options]
$custom
binary_format/architecture="x86_64"
debug/export_console_wrapper=2
application/modify_resources=false
dotnet/include_scripts_content=false
dotnet/include_debug_symbols=true
dotnet/embed_build_outputs=false
"@ | Set-Content (Join-Path $Project "export_presets.cfg")
    New-Item -ItemType Directory -Force -Path (Join-Path $Project "export") | Out-Null
    # Godot's .NET export publishes the game through its solution, named after the project's assembly.
    Push-Location $Project
    dotnet new sln --format sln -n SignalLifetimeGame *> $null
    dotnet sln SignalLifetimeGame.sln add SignalLifetimeGame.csproj *> $null
    Pop-Location
    & $Godot --headless --path $Project "--export-$Export" "Windows" (Join-Path $Project "export\game.exe") *> (Join-Path $Out "export.log")
    $runner = Join-Path $Project "export\game.console.exe"
    if (-not (Test-Path $runner)) { Get-Content (Join-Path $Out "export.log"); throw "The signal-lifetime game does not export ($Export)." }
    $runArgs = @("--headless")
}

$failed = 0
$summary = Join-Path $Out "summary.txt"
foreach ($spec in $Modes) {
    $gc, $frames, $players = $spec.Split(":")
    for ($n = 1; $n -le $Runs; $n++) {
        $log = Join-Path $Out "$gc-$players-$n.log"
        $clock = [System.Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process -FilePath $runner -ArgumentList ($runArgs + @("--", $gc, $frames, $players)) `
            -RedirectStandardOutput $log -RedirectStandardError "$log.err" -NoNewWindow -PassThru
        $null = $p.Handle   # keeps the exit code readable after WaitForExit(timeout) (a Start-Process quirk)
        $hung = -not $p.WaitForExit(900000)
        if ($hung) { $p.Kill(); $p.WaitForExit() }
        $clock.Stop()
        Get-Content "$log.err" | Add-Content $log
        Remove-Item "$log.err"
        $text = Get-Content $log
        $doneLine = $text | Where-Object { $_ -like "GAME DONE*" } | Select-Object -First 1
        $handle = ($text | Select-String -SimpleMatch "Handle is not initialized").Count
        $released = ($text | Select-String -SimpleMatch "is_released()").Count
        $errors = ($text | Select-String -Pattern '^(ERROR|USER ERROR|SCRIPT ERROR):').Count
        $exceptions = ($text | Select-String -Pattern 'Unhandled [Ee]xception|System\.[A-Za-z]*Exception').Count
        $status = if ($hung) { 124 } else { $p.ExitCode }
        $result = "pass"
        if (-not $doneLine) { $result = "FAIL: did not finish (exit $status)" }
        elseif ($hung) { $result = "FAIL: hung at shutdown (finished, then timed out)" }
        elseif ($status -ne 0) { $result = "FAIL: exit $status" }
        elseif ($doneLine -notmatch ' lost=0 reordered=0 wrong=0 badValues=0 ') { $result = "FAIL: a listener lost or misheard a signal" }
        elseif (($handle + $released + $errors + $exceptions) -ne 0) { $result = "FAIL: engine errors in the log" }
        $line = "{0} players={1} run={2} exit={3} wallS={4:N1} handleErrors={5} isReleased={6} errors={7} exceptions={8} {9} | {10}" -f `
            $gc, $players, $n, $status, $clock.Elapsed.TotalSeconds, $handle, $released, $errors, $exceptions, ($doneLine -replace '^GAME DONE ', ''), $result
        $line | Tee-Object -FilePath $summary -Append
        if ($result -ne "pass") {
            $failed++
            $text | Where-Object { $_ -like "GAME signal*" -and $_ -notlike "* ok" }
            $text | Select-String -Pattern 'ERROR|Exception|Handle' | Select-Object -First 5
        }
    }
}
if ($failed -ne 0) { Write-Host "$failed signal-lifetime run(s) failed (summary above; logs in $Out)."; exit 1 }
Write-Host "Signal lifetime: every run finished cleanly, and every listener heard every signal."
