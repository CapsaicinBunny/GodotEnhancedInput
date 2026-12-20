# Issue 180: one editor session on Windows. Same driver as run-session.sh.
#   pwsh run-session.ps1 -Label X -Steps "rebuild+check*12" -Godot <console exe> [-Addon <add-on dir>] [-Demo <demo dir>] [-Template template|mrp-delegate|mrp-finalizer] -Out <dir> [-Headless]
param(
  [Parameter(Mandatory)] [string] $Label,
  [Parameter(Mandatory)] [string] $Steps,
  [Parameter(Mandatory)] [string] $Godot,
  [string] $Addon = "",
  [string] $Template = "template",
  [string] $Demo = "",
  [Parameter(Mandatory)] [string] $Out,
  [switch] $Headless,
  [int] $TimeoutSec = 900
)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$proj = Join-Path $env:TEMP ("gei180\proj-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $proj | Out-Null
Copy-Item -Recurse -Force (Join-Path $here "$Template\*") $proj
New-Item -ItemType Directory -Force -Path (Join-Path $proj 'addons') | Out-Null
if ($Addon) { Copy-Item -Recurse -Force $Addon (Join-Path $proj 'addons\godot_enhanced_input') }
if ($Demo) { Copy-Item -Recurse -Force $Demo (Join-Path $proj 'addons\godot_enhanced_input_demo') }
Remove-Item -Recurse -Force -ErrorAction SilentlyContinue (Join-Path $proj 'addons\godot_enhanced_input\.godot')
$log = Join-Path $Out "$Label.log"; $plog = Join-Path $Out "$Label.probe.log"
& dotnet build (Join-Path $proj 'E180Reload.csproj') -c Debug -nologo -v:q *> (Join-Path $Out "$Label.build.log")
if ($LASTEXITCODE -ne 0) { "$Label BUILD-FAILED" | Tee-Object -Append (Join-Path $Out 'summary.txt'); exit 2 }
& $Godot --headless --path $proj --import *> (Join-Path $Out "$Label.import.log")
$gargs = @('-e', '--path', $proj, '--verbose')
if ($Headless) { $gargs += '--headless' }
$env:GEI_STEPS = $Steps; $env:GEI_PROBE_LOG = $plog
$start = Get-Date
$p = Start-Process -FilePath $Godot -ArgumentList $gargs -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru -NoNewWindow
$null = $p.Handle  # without this, ExitCode can come back null for a -PassThru process
$finished = $p.WaitForExit($TimeoutSec * 1000)
if (-not $finished) { $p.Kill($true); $status = 'KILLED' } else { $status = $p.ExitCode }
# Godot writes a file opened for WRITE to "<name><NNN>.tmp" and renames it on close, so a killed or aborted editor leaves the .tmp.
if (-not (Test-Path $plog)) { $tmp = Get-ChildItem -Path "$plog*.tmp" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1; if ($tmp) { Move-Item $tmp.FullName $plog } }
Remove-Item Env:GEI_STEPS, Env:GEI_PROBE_LOG
$stdoutLines = @(Get-Content $log -ErrorAction SilentlyContinue)
$stderrLines = @(Get-Content "$log.err" -ErrorAction SilentlyContinue)
$stderrLines | Add-Content $log
$dur = [int]((Get-Date) - $start).TotalSeconds
$all = Get-Content $log
# Start-Process keeps stdout and stderr in separate files, and stderr is appended after stdout above, so the "done"
# cut can only apply to stdout. All of stderr is counted (it includes Godot's exit-time errors), so on Windows the
# counts of a completed session include shutdown lines that the Linux runner leaves out.
$cut = ($stdoutLines | Select-String -Pattern 'PROBE t=\d+ done' | Select-Object -First 1)
$pre = @(if ($cut) { $stdoutLines[0..($cut.LineNumber - 1)] } else { $stdoutLines }) + $stderrLines
$pre | Set-Content (Join-Path $Out "$Label.pre.log")
function Count($pat) { ($pre | Where-Object { $_ -notmatch '^PROBE' } | Select-String -Pattern $pat).Count }
$fatal = ($all | Select-String -Pattern 'FATAL: Condition "[^"]+" is true' | Select-Object -First 1)
$fatalText = if ($fatal) { $fatal.Matches[0].Value } else { '' }
$result = 'ok'
if ($status -eq 'KILLED') { $result = 'HANG-or-KILLED' }
if ($fatalText) { $result = 'ABORT' }
if ($result -eq 'ok' -and $status -ne 0) { $result = "EXIT-$status" }
if ($result -eq 'ok' -and -not ((Test-Path $plog) -and (Select-String -Path $plog -Pattern 'PROBE t=\d+ done' -Quiet))) { $result = 'UNFINISHED' }
if ($result -eq 'ok' -and (Test-Path $plog) -and (Select-String -Path $plog -Pattern 'NOT-FOUND|NO-DOCK|NO-BUTTON' -Quiet)) { $result = 'STEP-NOT-RUN' }
$pre | Where-Object { $_ -match '^(ERROR|WARNING):' } | ForEach-Object { $_ -replace '[@0-9]+', '' } | Group-Object | Sort-Object Count -Descending | ForEach-Object { "{0,7} {1}" -f $_.Count, $_.Name } | Set-Content (Join-Path $Out "$Label.errors.txt")
$line = "$Label mode=windows-$(if ($Headless) {'headless'} else {'windowed'}) result=$result exit=$status dur=${dur}s fatal=`"$fatalText`" handle=$(Count 'Handle is not initialized') ode=$(Count 'ObjectDisposedException') delegate=$(Count 'delegate_handle') disconnect=$(Count 'Attempt to disconnect a nonexistent connection') exc=$(Count 'System\.[A-Za-z]+Exception') errors=$(Count '^ERROR:')"
$line | Tee-Object -Append (Join-Path $Out 'summary.txt')
Remove-Item -Recurse -Force -ErrorAction SilentlyContinue $proj
