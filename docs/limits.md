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
| `InputPlayer.MaxStepsPerTick` | 128 | The internal evaluator processes this many input steps per user per tick in arrival order. The next tick merges excess changes to fit within its budget. Taps inside the merged portion can be lost. |
| `InputBackend.MaxPendingPosts` | 65,536 | Actions a backend's threads posted that wait for the next poll (a backend can override it). Past it, `Post` returns false, `RefusedPosts` counts the refusal and the host warns once per attachment; `PostLatest` replaces a waiting post with the same key and is not counted twice. A refused post may have been a release, so a backend that sees `RefusedPosts` grow must write the current state of its controls at its next `Poll` (see [Writing a backend](backends.md)). The runtime does not release the backend's inputs itself, because it cannot tell a refused release from a refused press. |
| `ReentryGuard.MaxDepth` | 64 | How deep trigger groups nest in groups, branch modifiers in branches and macros in macros, shared by all three. A binding whose stages nest deeper is cut (see [Nested graphs](#nested-graphs)), with a warning once per action, and the binding validator reports it (`nesting-too-deep`), counting all kinds together as players do. Cycles are reported separately. |
| `ReentryGuard.MaxEntries` | 16,384 | Trigger groups, macros and branch modifiers one evaluation enters in all: one binding's modifiers and triggers, or an action's own (each has a budget of its own). A stage reached many ways (a group holding the next group twice, a blended branch with the next branch in both chains, macros nested in macros) is entered once per way, so such a graph can cost 2^depth a tick within the depth limit. Past the budget the evaluation is cut as one too deep is (see [Nested graphs](#nested-graphs)), with a warning once per action. The largest legitimate graph measured, 11,111 distinct groups, is within it. |
| `InputSource.MaxCompositeDepth` | 8 | How deep composite sources nest. Deeper parts are never read, and the validator reports an error (`source-too-deep`). |
| `InputBindingLayout.MaxDepth` | 32 | The longest chain of parent layouts followed. A longer chain, or a cycle, stops there. |
| `ConditionGuard.MaxDepth` | 64 | How deep conditions nest when evaluated or described. Deeper counts as a cycle, and the whole question fails (false). |
| `RuleCondition.MaxNesting` | 8 | How often a rule condition may be inside its own evaluation (a rule that reads an action whose trigger asks the rule again). Deeper evaluates to false. |
| `EnhancedInputAction.IntegerLimit` | 16,777,216 | The largest magnitude an integer action holds exactly (2^24). Values beyond it saturate. |
| `FrameData.MaxPendingEvents` | 256 | Events of one action that a published frame keeps when nobody reads them (a host ticked by hand, out of the tree). The oldest are dropped (`ActionSnapshot.DroppedEventCount`); counts stay exact. |

Callbacks that tick again from inside a tick are ignored and counted (`ReentrantTicksIgnored`), with a warning once.

### Nested graphs

`ReentryGuard.MaxEntries` bounds how many nested stages one evaluation enters: it counts recursive entries into
trigger groups, macros and branch modifiers, per binding and per action's own stages. It does not bound the time a
whole frame takes, and it does not bound what a project's own code does inside a stage (a custom trigger or modifier,
a `CodeTrigger` rule); such code is counted only where it enters one of those stages.

A binding cut for its depth or its entries is cut as a whole, never in part: it gives nothing, not the value, input
edge or phase the part of its graph that ran made, its triggers do not run after its modifiers were cut, and what the
cut evaluation changed in the binding's memories (timers, counters, smoothing, a macro's progress) is dropped; the
action's other bindings keep theirs. Input the binding gave is taken away, not let go, the way a hidden binding's is.
For a numeric binding the value is zero, and a held action ends as canceled with `InputEndReason.BindingChanged`
unless another binding still gives it input, in which case it goes on. For a structured binding (a pose, ray, touch
contact, pen sample, custom value or option) the sample is empty, and an activation the binding owned ends as canceled
with `InputEndReason.BindingChanged` (a touch contact with its Canceled sample), or a pose or ray hands over to
another binding without a break. An action's own stages cut the same way: the action gives nothing, its own memories
start over, an activation ends as canceled with `BindingChanged`, and a hold-to-toggle switched on is off. An action
at rest when its binding is cut gets no event. When the graph is mended, input held through the cut was held all
along, as input given back after a block is: a new activation starts, with no press edge, and triggers that fire on a
press (Pressed, a tap, a toggle) do not fire for it; a finger still down is a new contact.

Priming triggers for input given back held all along walks the graph as an evaluation does, so it has a budget of its
own (`ReentryGuard.MaxEntries`), apart from the evaluation after it; a graph cut while priming is cut.

A project's own stage that throws, or gives a value it may not (not finite, an undefined phase), refuses its binding
the same way, through the same cut ([when a stage of your own fails](modifiers.md#when-a-stage-of-your-own-fails)).
None of this adds a limit: a failing binding is logged once per run of failures, not once a tick, and what a player
keeps about it lasts while the binding is in its plan. The same holds for a backend's or an output's failing calls
([backends](backends.md#when-a-backend-call-fails)): kept per backend or output and operation, forgotten when the
backend is removed or the output replaced.

The validator and the players count differently, and their thresholds are not the same number. The validator
estimates the worst case from the graph's shape (for a Switch branch the costliest chain, for macros in macros three
steps per level) and reports `nesting-too-many-paths` above the budget. Players
count the entries an evaluation actually makes, which depend on the state of its macros and branches. So the
validator may report a graph that players run, for example a macro chain one level before players cut it; it is
meant never to call fine a graph that players cut.

## Saved files

Every reader refuses a file over its budget before reading it into memory, reading at most one byte past the
budget, so a file that grows while it is read is still bounded. A read Godot cannot finish (when it cannot allocate the
memory, say) is refused like a file that cannot be opened, never taken for a shorter file. Saving text over a budget is refused and leaves the
destination as it was, and a file over the budget already at the destination is not saved over.

| Limit | Value | What happens past it |
|---|---|---|
| `SavedJsonFormats.Profile` | 4,194,304 | A saved profile (4 MiB). A bigger file loads as `ProfileLoadStatus.Unreadable`; a bigger profile is not saved. |
| `SavedJsonFormats.TouchLayout` | 4,194,304 | A saved touch layout (4 MiB). A bigger file is not loaded, with a warning. |
| `SavedJsonFormats.Recording` | 33,554,432 | A saved input recording (32 MiB). A recording counts an upper bound of its saved size as it is made, and stops growing at its budget with whole ticks only, warning once. The count holds for the save when its custom payloads write themselves then as they did when recorded; a save over the budget is refused, never written. Reading a 32 MiB recording takes about 1 GB of allocations. |
| `SavedJsonFormats.ProfilerTrace` | 33,554,432 | A saved profiler trace (32 MiB). A trace takes about 240 to 430 bytes per action per frame, depending on what each action records (measured: about 240 with 20, 100 and 400 simple actions; about 420 with the 8 and 64 actions of `PersistenceBudgetTests`). So 32 MiB holds about 1,400 frames of 100 simple actions (23 seconds at 60 frames a second), and at the editor debugger's capacity of 3,000 frames about 25 actions of the larger kind. These are measurements of those workloads, not a limit on how many actions a project may have: a bigger trace is not saved (the save is refused with an error, and the file already there is kept). Streaming traces is a Beta 1 item. |
| `SavedFileBackups.MaxBackups` | 100 | Backups of one saved file kept under one name (`.bak`, `.2.bak`…). Past it, a save that needs a backup is refused; backups are never deleted or overwritten. |

## Tools

| Limit | Value | What happens past it |
|---|---|---|
| `CaptureChannel.GapHistory` | 2,048 | Arrival gaps an input capture keeps for its gap statistics (`Gaps`, `GapCount`). Older gaps are forgotten. |
| `EnhancedInput.MaxFramesPerMessage` | 120 | Profiled frames the game sends the editor debugger each time it sends (every 0.1 s). Older frames are dropped and counted. |
| `EnhancedInput.MaxMessageChars` | 1,048,576 | Characters of JSON text in one profiler message to the editor debugger. The frames due go in as many messages as they need, each whole; a frame larger on its own is not sent: it is dropped whole, counted (the Debugger tab says how many were too large) and logged once until profiling starts again. A frame takes about 600 characters per action it records (measured with every action recorded every tick: 12,000 for the largest sample, 252,000 for 400 actions), so a frame reaches the limit alone at about 1,700 actions recorded in one tick. |
| `InputGlyphs.MaxCachedStrips` | 2048 | Cached prompt glyph strips. When full the cache starts over. |
| `InputMapImportFiles.MaxBaseBytes` | 96 | The longest file name, in UTF-8 bytes before its suffix and `.tres`, that the dock's *Import InputMap* gives an action, so the file fits every file system. A longer action name is cut for its file name only (the action keeps its Godot name), and names that come out the same get the next free suffix (see [Godot's InputMap](godot-integration.md#godots-inputmap)). |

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
