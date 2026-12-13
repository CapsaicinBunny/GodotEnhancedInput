# Design note: using Godot Enhanced Input with rollback and networking

**Status:** the pattern below works with 1.0 as it is. `RollbackIntegrationTests` checks what it relies on. Restoring
the input evaluator itself to an earlier tick is a separate, later step; see
[full rollback state restoration](rollback-restoration.md).

Godot Enhanced Input is not a networking system and will not become one. This note says how a third-party rollback
or networking library consumes its input without workarounds, and what 1.0 guarantees for that.

## The pattern: input becomes commands

1. **Tick input once per simulation tick.** Use `TickMode.Manual` and call `host.Tick(fixedStep)` from the library's
   "poll local input" step, at the simulation's fixed step. Never tick input from inside a re-simulation.
2. **Read the actions into the game's own command.** Use `IsTriggered`/`WasTriggered`/`Read` (or `CaptureTick()` for
   a full copy). Pack the values the game needs into a small struct, such as a move vector and a jump flag. The
   command, not Godot Enhanced Input, is what the library sends, predicts, stores and rolls back.
3. **The simulation reads commands only.** On a rollback, the library re-simulates from stored commands, its own and
   the remote players'. Input is not evaluated again, so callbacks, haptics and macro events do not repeat.
4. **Feedback stays local.** Prompts, haptics and UI follow the local user's live input. A remote player's commands can
   drive local feedback through `BeginInjection` on a separate user if the game wants that.

This is the first of the two architectures in the foundation review: evaluated action values as deterministic
commands. It covers fighting games, racing and most competitive games. It does not need any evaluator state restored.

## What 1.0 guarantees for it

| Need | Guarantee | Where |
|---|---|---|
| One press, one command | Each press is in exactly one tick's events, a tap inside one tick too. A tick that is read once never loses or repeats a press. | `RollbackIntegrationTests.CommandsReadOncePerTick_HoldEveryPressOnce`, [time](../timing.md) |
| Fixed-step time | Holds, taps and timers run on the delta passed to `Tick`, not the wall clock. | [time](../timing.md) |
| The same input gives the same commands | A replay of the same input gives the same commands tick by tick, whatever the live delta, so peers can compare command hashes to find desyncs. Exact on the build that recorded it. | `RollbackIntegrationTests.TheSameInput_GivesTheSameCommands_SoPeersCanCheckForDesyncs` |
| No side effects from reading | Reads (`IsTriggered`, `Read`, `CaptureTick`) change nothing and allocate nothing, except `CaptureTick`, which allocates a copy. | API docs |
| Edits apply at a known tick | A configuration or rebind edit takes effect at the next tick, so both peers can apply it at the same simulation tick. | [ownership](../ownership.md) |

## What the game owns

- The command format, its serialization and its compression.
- Prediction of remote input (usually: repeat the last command) and the rollback window.
- Which ticks to compare for desyncs, and how to hash commands.

## Open decisions (for 1.1)

- **Custom stage state and restoration.** This only matters for the later, full-restore architecture. The choice is
  between an opt-in copy interface and constraining `GetCustom<T>()` to copyable types. See
  [full rollback state restoration](rollback-restoration.md#the-extension-question).
- **A command helper.** A small API could declare which actions form the command and pack them into bytes. It is not
  needed for the pattern above. Add it only if several games ask for it.
