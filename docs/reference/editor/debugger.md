# Debugger

Use **Debugger → Enhanced Input** while your game is running to inspect the
input its users actually receive. Godot creates this tab for each debugger
session when the add-on is enabled.

1. Run the project. Enter a comma-separated list of action names to keep the
   trace focused, or leave the filter empty to capture all active actions.
2. Choose **Start profiling**, then reproduce the input in the running game.
   Select an action and tick to inspect the pipeline. The selected frame
   identifies the user that was profiled.
3. Choose **Stop profiling** when you have the interval you need. **Save trace…**
   writes the received ticks as JSON. **Device report** requests a diagnostics
   report from the running game.

The timeline measures when input arrived at the user's evaluator. Use it to
compare event order and evaluation stages. For hardware measurements, use
[Live Input](live-input.md) and the [Devices workspace](devices.md).

[Debugger plugin API](xref:GodotEnhancedInput.EnhancedInputDebuggerPlugin) ·
[Debugger tab API](xref:GodotEnhancedInput.EnhancedInputDebuggerTab) ·
[Profiling guide](../../recording-and-tools.md#input-profiler)
