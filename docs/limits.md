# Workload limits

Every queue, history, nested structure and saved file in Godot Enhanced Input has a limit, and this page says what
happens past each one. The rule they follow: **overload may lose detail, but never the last state.** A flood can
lose taps in between, but a button never stays held because something filled up, and a file is never cut short.

`GodotEnhancedInput.Tests/Pipeline/WorkloadLimitsTests.cs` reads every `Max…` constant in the add-on, the backend
post bound and the saved-file budgets. It fails when a limit is missing from the tables below, or when they state a
different value or a limit that no longer exists. These values are provisional for alpha 6: they are checked against
the workloads below, and may change before the API freeze if they block legitimate use.

## Input

| Limit | Value | What happens past it |
|---|---|---|
| `RawInputState.MaxQueuedChanges` | 256 | Changes waiting on one channel (one key, axis or button of one device). When a channel reaches it, the oldest waiting input events are merged with the ones after them until the channel has 192 waiting. A merge takes whole events, never part of one, so a grouped sample (a pad's sticks and buttons read together) is never applied in part, and it never reorders events across channels. The merged event is applied at the moment its last part arrived, with every channel's last change in it, so each channel ends in its newest state (a final release or cut-off included). What went there and back inside the merged events is not evaluated: a tap, a release and press again, a cut-off followed by a new press, an analog value between two others. A merge never makes a press, release or cut-off that did not happen. Merges that lose no press, release, cut-off or tracking change come first; under a genuine flood the oldest transitions are the ones lost, and they are counted. The player warns once per overload. |
| `InputPlayer.MaxStepsPerTick` | 128 | Changes one tick evaluates, each as its own step, in arrival order. What is left waits for the next tick, which merges it the same way to fit in its own 128 steps, so input is never more than one tick late. Taps over 128 a tick per player are lost, not delayed further: for example, four pads with every button pressed as fast as people can, at 10 frames a second. |
| `InputBackend.MaxPendingPosts` | 65,536 | Actions a backend's threads posted that wait for the next poll (a backend can override it). Past it, `Post` returns false, `RefusedPosts` counts the refusal and the host warns once per attachment; `PostLatest` replaces a waiting post with the same key and is not counted twice. A refused post may have been a release, so a backend that sees `RefusedPosts` grow must write the current state of its controls at its next `Poll` (see [Writing a backend](backends.md)). The runtime does not release the backend's inputs itself, because it cannot tell a refused release from a refused press. |
| `ReentryGuard.MaxDepth` | 64 | How deep trigger groups nest in groups, branch modifiers in branches and macros in macros, shared by all three. A binding whose stages nest deeper gives nothing (value zero, phase idle), with a warning once per action, and the binding validator reports it (`nesting-too-deep`), counting all kinds together as players do. Cycles are reported separately. |
| `ReentryGuard.MaxEntries` | 16,384 | Trigger groups, macros and branch modifiers one evaluation enters in all: one binding's modifiers and triggers, or an action's own (each has a budget of its own). A stage reached many ways (a group holding the next group twice, a blended branch with the next branch in both chains, macros nested in macros) is entered once per way, so such a graph can cost 2^depth a tick within the depth limit. Past the budget the evaluation is cut as one too deep is: the binding gives nothing, with a warning once per action. The validator counts the same way (`nesting-too-many-paths`); for macros in macros it counts three steppings a level, an upper bound of today's (issue #128), so it may report a chain one level before players cut it, never after. The largest legitimate graph measured, 11,111 distinct groups, is within it. |
| `InputSource.MaxCompositeDepth` | 8 | How deep composite sources nest. Deeper parts are never read, and the validator reports an error (`source-too-deep`). |
| `InputBindingLayout.MaxDepth` | 32 | The longest chain of parent layouts followed. A longer chain, or a cycle, stops there. |
| `ConditionGuard.MaxDepth` | 64 | How deep conditions nest when evaluated or described. Deeper counts as a cycle, and the whole question fails (false). |
| `RuleCondition.MaxNesting` | 8 | How often a rule condition may be inside its own evaluation (a rule that reads an action whose trigger asks the rule again). Deeper evaluates to false. |
| `EnhancedInputAction.IntegerLimit` | 16,777,216 | The largest magnitude an integer action holds exactly (2^24). Values beyond it saturate. |
| `FrameData.MaxPendingEvents` | 256 | Events of one action that a published frame keeps when nobody reads them (a host ticked by hand, out of the tree). The oldest are dropped (`ActionSnapshot.DroppedEventCount`); counts stay exact. |

Callbacks that tick again from inside a tick are ignored and counted (`ReentrantTicksIgnored`), with a warning once.

## Saved files

Every reader refuses a file over its budget before reading it into memory, reading at most one byte past the
budget, so a file that grows while it is read is still bounded. Saving text over a budget is refused and leaves the
destination as it was, and a file over the budget already at the destination is not saved over.

| Limit | Value | What happens past it |
|---|---|---|
| `SavedJsonFormats.Profile` | 4,194,304 | A saved profile (4 MiB). A bigger file loads as `ProfileLoadStatus.Unreadable`; a bigger profile is not saved. |
| `SavedJsonFormats.TouchLayout` | 4,194,304 | A saved touch layout (4 MiB). A bigger file is not loaded, with a warning. |
| `SavedJsonFormats.Recording` | 33,554,432 | A saved input recording (32 MiB). A recording counts an upper bound of its saved size as it is made, and stops growing at its budget with whole ticks only, warning once, so it never makes a file this budget refuses. Reading a 32 MiB recording takes about 1 GB of allocations. |
| `SavedJsonFormats.ProfilerTrace` | 33,554,432 | A saved profiler trace (32 MiB). A trace takes about 240 bytes per action per frame (measured with 20, 100 and 400 actions), so this holds about 1,400 frames of 100 actions, 23 seconds at 60 frames a second. A bigger trace is not saved. |
| `SavedFileBackups.MaxBackups` | 100 | Backups of one saved file kept under one name (`.bak`, `.2.bak`…). Past it, a save that needs a backup is refused; backups are never deleted or overwritten. |

## Tools

| Limit | Value | What happens past it |
|---|---|---|
| `CaptureChannel.GapHistory` | 2,048 | Arrival gaps an input capture keeps for its gap statistics (`Gaps`, `GapCount`). Older gaps are forgotten. |
| `EnhancedInput.MaxFramesPerMessage` | 120 | Profiled frames the editor debugger receives per message. Older frames are dropped and counted. |
| `InputGlyphs.MaxCachedStrips` | 2048 | Cached prompt glyph strips. When full the cache starts over. |

## Supported workload

No count is refused: actions, bindings, contexts, users and devices have no limit, because refusing one would break a
game at a size nobody tested. Instead these sizes are tested, and `SupportedWorkloadTests` checks that at each one
input still works and a tick stays under a coarse half-second bound (it catches a quadratic path, not slowness; the
benchmarks measure the real cost):

| Workload | Size |
|---|---|
| Actions in one context, all bound | 10,000 |
| Local users, each with its own context | 32 |
| Active bindings per user | 1,000 (32,000 in all) |
| Devices from one backend | 256 |

Past these sizes input still works, but the cost has not been measured: run the benchmarks at your size.
