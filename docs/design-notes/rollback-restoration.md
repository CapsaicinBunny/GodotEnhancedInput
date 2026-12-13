# Design note: full rollback state restoration (v1.1+)

**Status: not built.** This note records what a later minor version needs so that nothing in 1.0 blocks it. The 1.0
foundation (feeding GEI's evaluated input to a rollback or networking library as deterministic commands) is the
runtime work's "rollback integration design"; this note is about the step after it: restoring the evaluator itself.

## What it means

A rollback game keeps a ring of simulation ticks. When a remote input arrives late, it restores tick *N*, applies the
corrected input and re-simulates to the present. Recording and replay do not cover this: they reproduce input from
the start, they cannot jump back to an arbitrary tick. Full restoration means `snapshot = user.CaptureState()` at each
tick and `user.RestoreState(snapshot)` later, after which the user evaluates exactly as it did from that tick.

## What a snapshot holds

| State | Where it lives today | Copyable today |
| --- | --- | --- |
| Each action's phase, value, edges, timers, toggles, event log | `ActionState` (internal) | Plain fields: yes |
| Each binding's and action's trigger memory | `TriggerMemory` | Built-in fields: yes (`CopyFrom`); custom state: shared by reference |
| Each binding's and action's modifier memory | `ModifierMemory` | Yes (`Copy`); custom state cloned only when it implements `ICloneable` |
| Sequence runs (macro progress, early presses) | `SequenceRun`, `NodeRun` | Plain fields and arrays: yes, with care for shared lists |
| Raw channel state (what is held, deltas pending) | `RawInputState` | Yes |
| Injections and virtual controls | `InjectionHandle`, `VirtualControlHandle` | Owned by game code: restored by the game, not by GEI |
| Haptics, lights, force feedback | outputs | Never restored: they are side effects (below) |

## Side effects during re-simulation

Re-simulating must not repeat what the player already felt or the game already did:

- **Callbacks and signals** are suppressed for re-simulated ticks. `InputPlayer.CallbacksSuspended` already exists for
  closing a user; restoration would reuse it, then raise only the final tick's events.
- **Haptics, lights and force feedback** are not sent while re-simulating. Output commands go through one place per
  kind (`InputPlayer.Haptics`), so a "re-simulating" flag there is enough.
- **Sequence events** (`SequenceEventRaised`, macro moments) are queued and dropped for re-simulated ticks.

## The extension question

A custom trigger's or modifier's state is one object of its own (`GetCustom<T>()`). To restore it, the snapshot must
copy it.

**Decided (2026-12-13): opt-in copy support.** 1.0 keeps `GetCustom<T>()` exactly as it is, with no new constraint:
extension authors whose games never roll back owe nothing. Rollback must never silently produce wrong results, so a
stage whose state cannot be copied is rejected, not quietly reset:

| Custom stage state | Rollback behavior |
| --- | --- |
| Stateless | Fully supported |
| Built-in stateful stage | Fully supported |
| Custom state implementing copy support | Fully supported |
| Custom state without copy support | Strict rollback (the default) refuses it, and diagnostics name the stage |
| Explicit best-effort rollback | May reset the unsupported state; the game asked for that mode by name |

1.1 adds an optional interface, along the lines of:

```csharp
public interface IInputRollbackState
{
    IInputRollbackState CaptureState();
    void RestoreState(IInputRollbackState snapshot);
}
```

The exact shape is designed when rollback is built, including how nested mutable objects and external side effects
are handled. Adding it is additive: no extension written for 1.0 breaks. Requiring copyable state in 1.0 was rejected:
it would force every custom stage to change now for a feature most games never use, and the constraint could never be
relaxed in 1.x.

What 1.0 must already guarantee either way, and does: state lives in memory, never in the stage resource
([the extension contract](../extensions.md#rules-an-extension-keeps)). A stage that keeps state in resource fields can
be neither copied nor shared between users.

Advice for extension authors now: keep custom state to plain values and arrays you own, with no references to nodes or
other live engine objects, so a copy is trivial when the interface arrives.

## What must not change in 1.x

- Evaluation must stay a function of (snapshot state, input, delta): no hidden static state per user, no reads of the
  wall clock inside stages (the timing contract defines which clock stages see).
- Memories stay per binding and per user, created by the evaluator (never by game code).
- Output commands keep going through `InputPlayer.Haptics` and backends' `Rumble`/`SetForceFeedback` only.
