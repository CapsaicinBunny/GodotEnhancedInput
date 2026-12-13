# InputTester

Deterministic input for tests of gameplay code: a host of its own, ticked by hand in fixed steps (`StepSeconds`, 1/60 by default), and one user that receives only what the test gives it. Press and release keys, mouse buttons and pad buttons, move axes and the mouse, connect virtual devices and set their controls, inject values on its `User`, then `Tick(n)` or `TickFor(seconds)`. The user runs on the tester's own clock, so the same calls give the same actions, event timestamps and recordings on every run. Each tick publishes the user's `Process` and `Physics` views; with `CaptureEveryTick`, each tick also keeps an `InputFrameSnapshot` in `Captures` (`ClearCaptures()` empties it). Its host is not the main host, so nothing reaches Godot's InputMap. Dispose it (GDScript: `close()`) to free its host.

[Generated API reference](xref:GodotEnhancedInput.InputTester).

## Example

In a test, load the game's configuration into a tester, press C and tick for 0.6 s, and assert that the charge attack triggered; release C and tap Space, and assert that a jump triggered once.

## Related guide

[recording and tools](../../recording-and-tools.md#testing-gameplay-input)
