# Workload limits

Every queue, history and nested structure in Godot Enhanced Input has a limit, and this page says what happens past
each one. The rule they all follow: **overload may lose detail, but never the last state.** A flood can drop presses
in between, but a button never stays held and an output never keeps running because something filled up.

`GodotEnhancedInput.Tests/Pipeline/WorkloadLimitsTests.cs` reads every `Max…` constant in the add-on. It fails when a
limit is missing from the table below, or when the table states a different value or a limit that no longer exists.

## Limits

| Limit | Value | What happens past it |
|---|---|---|
| `RawInputState.MaxQueuedChanges` | 256 | Changes waiting on one channel (one key, axis or button of one device). Past it, each new change replaces the newest waiting one. The channel keeps its latest value, so a flood ends in the state it ended in. Cut-offs (a release forced by a disconnect, say) are never replaced. The count of replaced changes is kept for diagnostics. |
| `InputPlayer.MaxStepsPerTick` | 128 | Event steps one tick evaluates, one per change that has to be seen on its own. The rest wait for the next tick. Together with the limit above, a stream faster than the tick rate (an 8 kHz device at 60 ticks a second) falls behind by a few ticks at most, not more every tick. |
| `InputBackend.MaxPendingPosts` | 65,536 | Actions a backend's threads posted that wait for the next poll (a backend can override it). Past it, `Post` returns false and `RefusedPosts` counts the refusal; the host warns once. `PostLatest` replaces a waiting post with the same key and never counts. **A backend must check the result:** a refused release is lost. See "Known gaps" below. |
| `FrameData.MaxPendingEvents` | 256 | Events of one action that a published frame keeps when nobody reads them (a host ticked by hand, out of the tree). The oldest are dropped (`ActionSnapshot.DroppedEventCount`); counts stay exact. |
| `InputSource.MaxCompositeDepth` | 8 | How deep composite sources nest. Deeper parts are never read, and the validator reports an error (`SourceTooDeep`). A source that contains itself reads nothing. |
| `InputBindingLayout.MaxDepth` | 32 | The longest chain of parent layouts followed. A longer chain, or a cycle, stops there. |
| `ConditionGuard.MaxDepth` | 64 | How deep conditions nest when evaluated or described. Deeper counts as a cycle, and the whole question fails (false). |
| `RuleCondition.MaxNesting` | 8 | How often a rule condition may be inside its own evaluation (a rule that reads an action whose trigger asks the rule again). Deeper evaluates to false. |
| `EnhancedInput.MaxFramesPerMessage` | 120 | Profiled frames the editor debugger receives per message. Older frames are dropped and counted. |
| `InputGlyphs.MaxCachedStrips` | 2048 | Cached prompt glyph strips. When full the cache starts over. |

Callbacks that tick again from inside a tick are ignored and counted (`ReentrantTicksIgnored`), with a warning once.

## Known gaps

These are not limited yet. Each one is a decision still open, not a guarantee:

- **A refused backend post can leave a button held.** The host cannot tell a press from a release in an opaque posted
  action. Options: have the host release every control of a backend that had posts refused, and let it report its
  state again. Or turn `Post` into typed calls that can be coalesced per control.
- **Recordings have no size limit.** A recording keeps every tick in memory until it stops. Options: a tick limit that
  stops the recording (with a reason), or one that keeps only the latest ticks.
- **Actions, bindings, users and devices have no count limit.** Their cost grows with their number. Benchmarks measure
  it (see the runtime architecture page), but no count is refused.
