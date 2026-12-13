# Workload limits

Every queue, history and nested structure in Godot Enhanced Input has a limit, and this page says what happens past
each one. The rule they all follow: **overload may lose detail, but never the last state.** A flood can drop presses
in between, but a button never stays held and an output never keeps running because something filled up.

`GodotEnhancedInput.Tests/Pipeline/WorkloadLimitsTests.cs` reads every limit constant in the add-on (`Max…`, `…Capacity`, `…History` and `…Limit`, `int` or `long`), and the default of `InputBackend.MaxPendingPosts`. It fails when a
limit is missing from the table below, or when the table states a different value or a limit that no longer exists.

## Limits

| Limit | Value | What happens past it |
|---|---|---|
| `RawInputState.MaxQueuedChanges` | 256 | Changes waiting on one channel (one key, axis or button of one device), cut-offs included: no queue holds more. Past it, the oldest waiting change after the first is dropped (a cut-off only when every change after the first is one, and then one that follows another cut-off). What stays is a subset of what happened, each change with its own order and time, so the newest changes stay in order with other channels and a flood ends in the state it ended in. A dropped change's input event is dropped from the other channels too, unless that would lose their newest state or a cut-off. Dropped changes are counted for diagnostics. |
| `InputPlayer.MaxStepsPerTick` | 128 | Event steps one tick evaluates, one per change that has to be seen on its own. The rest wait for the next tick. Together with the limit above, a stream faster than the tick rate (an 8 kHz device at 60 ticks a second) falls behind by a few ticks at most, not more every tick. The bound is per channel: changes are evaluated in the order they arrived, so a burst that fills the queues of N channels at once takes up to N × 256 / 128 = 2N ticks to read, and a press on another channel after it waits that long (16 pad buttons flooded in one frame: 32 ticks). |
| `InputBackend.MaxPendingPosts` | 65,536 | Actions a backend's threads posted that wait for the next poll (a backend can override it). Past it, `Post` returns false and `RefusedPosts` counts the refusal; `PostLatest` replaces a waiting post with the same key and never counts. A refused post may have been a release, so at the next poll the host ends every input of that backend's devices (`InputEndReason.Cleared`; their haptics stop too), warns, and calls the backend's `ReportCurrentState()` to write what is held now. Nothing stays held: a backend that does not override it leaves its controls released until they change. |
| `InputRecording.DefaultMaxTicks` | 216,000 | Ticks a recording keeps while it is made: an hour at 60 ticks a second (`recording.MaxTicks`, 0 for no limit). Past it the recording keeps what it has and records nothing more: `ReachedLimit` turns true, the user warns once, and it stays the recording until stopped. |
| `InputRecording.DefaultMaxInputs` | 2,000,000 | Recorded inputs (events, control changes, injections) a recording keeps (`recording.MaxInputs`). Past it, the same as above. |
| `SavedJsonFormat.MaxBackups` | 100 | How many backups of one saved file are kept under one name (`.bak`, `.2.bak`…) when saving over a file this version cannot read. Past it the save is refused and the file is left as it is. |
| `FrameData.MaxPendingEvents` | 256 | Events of one action that a published frame keeps when nobody reads them (a host ticked by hand, out of the tree). The oldest are dropped (`ActionSnapshot.DroppedEventCount`); counts stay exact. |
| `ReentryGuard.MaxDepth` | 64 | How deep trigger groups nest in groups, branch modifiers in branches, and macros in macros (through a Trigger step's Sequence trigger), when evaluated. Deeper counts as a cycle: a group stays idle there, a branch passes its value through, a macro step never fires, with a warning once. The validator reports groups and branches that nest deeper (`nesting-too-deep`). Without the limit a deep enough nesting overflowed the stack and ended the process. |
| `InputSource.MaxCompositeDepth` | 8 | How deep composite sources nest. Deeper parts are never read, and the validator reports an error (`SourceTooDeep`). A source that contains itself reads nothing. |
| `InputSourcePath.MaxParseDepth` | 64 | How deep a source path's text may nest (parentheses and composites) when parsed. A deeper path is refused with a `FormatException` (`ParseOrNull` returns null) rather than overflowing the stack. |
| `InputBindingLayout.MaxDepth` | 32 | The longest chain of parent layouts followed. A longer chain, or a cycle, stops there. |
| `ConditionGuard.MaxDepth` | 64 | How deep conditions nest when evaluated or described. Deeper counts as a cycle, and the whole question fails (false). |
| `RuleCondition.MaxNesting` | 8 | How often a rule condition may be inside its own evaluation (a rule that reads an action whose trigger asks the rule again). Deeper evaluates to false. |
| `TextFiles.MaxReadBytes` | 268,435,456 | The largest saved file read (256 MiB): profiles, recordings, settings and every other saved format are read whole, so a larger file is refused (`Error.OutOfMemory`, with a warning) rather than read into memory. |
| `ExtensionFaults.RecentCapacity` | 32 | Extension faults `ExtensionFaults.Recent` keeps. The oldest are dropped. |
| `CaptureChannel.GapHistory` | 2,048 | Arrival gaps an input capture keeps for its gap statistics (`Gaps`, `GapCount`). The oldest are dropped. |
| `EnhancedInputAction.IntegerLimit` | 16,777,216 | The largest magnitude an integer action holds exactly (2^24). Values beyond it saturate there. |
| `EnhancedInput.MaxFramesPerMessage` | 120 | Profiled frames the editor debugger receives per message. Older frames are dropped and counted. |
| `InputGlyphs.MaxCachedStrips` | 2048 | Cached prompt glyph strips. When full the cache starts over. |

Callbacks that tick again from inside a tick are ignored and counted (`ReentrantTicksIgnored`), with a warning once.

## Supported workload

No count is refused: actions, bindings, contexts, users and devices have no limit, because refusing one would break a
game at a size nobody tested. Instead these sizes are supported, and `SupportedWorkloadTests` checks that at each one
input still works and a tick stays under a coarse half-second bound (it catches a quadratic path, not slowness; the
benchmarks measure the real cost):

| Workload | Size |
|---|---|
| Actions in one context, all bound | 10,000 |
| Local users, each with its own context | 32 |
| Active bindings per user | 1,000 (32,000 in all) |
| Devices from one backend | 256 |

Past these sizes input still works, but the cost has not been measured: run the benchmarks at your size.
