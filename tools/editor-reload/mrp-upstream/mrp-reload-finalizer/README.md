# C# assembly reload + .NET finalizer abort (Godot 4.8 .NET)

A `[Tool]` node (`Dropper.cs`) creates 2,000 C# `RefCounted` objects per frame and drops them without `Dispose()`.
The editor plugin (`addons/reload_repro/plugin.gd`) adds that node, then rebuilds the C# project 10 times with an
external `dotnet build`, 6 seconds apart; the editor reloads each new assembly.

Requires the Godot 4.8 .NET editor and a .NET 10 SDK (`dotnet` on PATH).

## Run (Linux)

    dotnet build
    godot --headless --path . --import
    godot --headless --editor --path .

Control (each object disposed instead of dropped):

    REPRO_DISPOSE=1 godot --headless --editor --path .

## Run (Windows, cmd)

    dotnet build
    Godot_v4.8-stable_mono_win64_console.exe --path . --import
    Godot_v4.8-stable_mono_win64_console.exe --path . --editor

Control: `set REPRO_DISPOSE=1` before the last command.

Each reload the editor completes (the node answers from the newly loaded assembly) prints `repro: survived reload N`; a run that survives all ten prints
`repro: no crash after 10 reloads` and quits.
