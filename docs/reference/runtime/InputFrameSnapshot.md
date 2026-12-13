# InputFrameSnapshot

An immutable copy of every action state a user holds, as of its latest completed tick (`InputUser.CaptureTick()`): the `Tick`, `InputTime` and `Delta`, and an `ActionSnapshot` per action (`GetState(action)`, `Actions`, `ToText()`). Later ticks never change it, and its lists are read-only. It is taken between ticks; from a callback during a tick it throws (GDScript: null and an error). Opt-in and allocating, for rollback checks, desync reports, debugging and tests: the ordinary reads allocate nothing and need none of it. `InputFrame.Capture()` (`user.Physics.Capture()`, `user.Process.Capture()`) copies a loop's latest publication instead: what that frame reads, with the events since the publication before it, its `Loop` and `Epoch`, and `IsPublication` true. It records what the actions were; it does not restore them.

[Generated API reference](xref:GodotEnhancedInput.InputFrameSnapshot).

## Example

Capture a frame on two machines after the same tick of a networked match and compare their `ToText()`: the first differing line names the action that desynchronized.

## Related guide

[recording and tools](../../recording-and-tools.md#frame-captures)
