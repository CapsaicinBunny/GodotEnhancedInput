# The extension contract

Godot Enhanced Input can be extended without changing its source: custom modifiers, triggers, conditions and sequence
nodes, device backends, haptic and force-feedback outputs, custom payloads and raw input observers. This page is the
contract an extension can rely on, and the one it must keep. The types it builds on are the
[Extension tier](api-tiers.md): stable from v1.0 under semantic versioning, so an extension written for 1.x keeps
working until 2.0.

Nothing here is a package manager or a loader. An extension is ordinary C# in the game's project (a folder under
`addons/`, a NuGet package); the plugin never discovers or loads code by itself.

## Extension points

| Point | Implement | Runs | Guide |
| --- | --- | --- | --- |
| Modifier | `InputModifier.Apply` | each tick, per binding and per user | [modifiers](modifiers.md#writing-your-own) |
| Trigger | `InputTrigger.Update` (and `Role`, `TryGetProgress`) | each tick, per binding or action and per user | [triggers](triggers.md) |
| Condition | `InputCondition.Evaluate`, `Describe` | whenever a trigger, modifier, sequence or context asks | [conditions](conditions.md) |
| Sequence node | `SequenceNode.Update`, `Enter`, `Describe` | each step of a sequence's run | [sequences](sequences.md) |
| Backend | `InputBackend.Poll`, `Attached`, `Detached`, `HandleEvent`, `Rumble`, `SetForceFeedback`, `DescribeDevice` | each host tick, and on events and output | [backends](backends.md) |
| Eye tracker | `IEyeTracker` (through `EyeTrackerBackend`) | each host tick | [backends](backends.md#built-in-backends) |
| Output | `IHapticsOutput`, `IAdaptiveTriggerOutput`, `IForceFeedbackOutput` | when a user's haptics change, and to stop them | [sources and devices](sources-and-devices.md) |
| Payload | `ICustomInputPayload` and a reader for `CustomPayloads.Register` | when a value is recorded, replayed or read from GDScript | [structured values](structured-values.md) |
| Observer | `IRawInputObserver` | each raw channel write | [recording and tools](recording-and-tools.md) |

The list is checked: `ExtensionContractTests.EveryExtensionPoint_HasAHostileScenario` finds every public abstract class
and interface a third party can implement and fails until each one is in the table of its scenarios (below), or named
with the reason it is not an extension point (`IEventEffect`, `TouchControl`, `EnhancedInputResource`).

## Rules an extension keeps

- **State lives in memory, never in the resource.** One modifier or trigger resource can sit in several bindings and
  serve several users at once. Keep what changes over time in `context.Memory.GetCustom<T>()`: one class of your own,
  per binding and per user, dropped when the memory resets. A field written during `Apply` or `Update` is shared by
  every user and is a bug.
- **The main thread only.** Every member is called on the thread that ticks the host. A backend that reads hardware on
  a thread of its own hands readings over with `Post` ([backends](backends.md#threads)).
- **Do not change the configuration from inside a tick.** Reading other actions is fine (`context.GetPhase(action)`,
  conditions); adding contexts, editing bindings or ticking a user from a stage is not.
- **Be quick and allocation-free per tick.** Stages run for every binding of every user every tick.
- **Name things in your own namespace.** Use your extension's id as the prefix of payload type ids
  (`com.example.glove/v1`), device types and backend `Namespace`, so two extensions never collide.
- **Version what you save.** A payload's JSON carries its own type id with a version (`/v1`); its reader must accept
  every version it ever wrote.

## Faults

An extension that throws never stops input for anyone. Wherever the plugin runs third-party code during a tick, the
exception is caught, the slot **fails closed** (no input rather than wrong input, and nothing left held or vibrating),
and the fault is reported once:

| Slot | What happens when it throws |
| --- | --- |
| Modifier | `Apply` throws or returns a value that is not a finite number (NaN, an infinity), or `SupportedFieldsFor` or `TreatsAsRotation` throws. Its binding (or, for an action's own modifier, the action) gives no input that tick: the rest of the chain is skipped, a structured value is no reading at all (not a zeroed one that still says tracked or touching), and the modifier's, the binding's and its triggers' memories start afresh. Input it was giving is taken away, never released: the action is canceled with `InputEndReason.ExtensionFault`, so a release trigger, a charge released or a later modifier cannot turn the fault into input. |
| Trigger | `Update`, `Role` or `SupportsFieldTargeting` throws: the set it is in (the binding's or the action's triggers) does not fire that tick, whatever its role; its memory starts afresh. An action that was firing ends. |
| Condition | It reads as not met, and so does every condition around it (a `NotCondition` of it is not met either). A `ConditionTrigger` holding it fails its set closed in every mode, Block included. |
| Sequence node | `Enter`, `Update` or `HasWindow` throws: the run starts over and the sequence does not fire that step. |
| Backend | That call is skipped: a poll is tried again next tick, an event goes on to the users, an unknown layout reads as null, a posted action is dropped, a `Detached` or `ReportCurrentState` that throws is reported and the backend is removed or recovered all the same. `Attached` is the exception: `AddBackend` removes the backend again and rethrows, since the game asked for it. |
| Output | That command is skipped; a stop that fails is retried until the device goes away. Commands already sent are stopped when they end. |
| Payload | It is left out of what is written (recordings, GDScript reads); a reader that throws skips the entry. |
| Observer | The observation is skipped; input is not affected. |
| Callback | An action callback or C# event handler that throws is skipped; the handlers after it still run, and the input that raised the event still counts. Every public C# event of the plugin is raised this way (`CallbackIsolationTests` checks each one). |

A stage's `ReadsOtherActions` (and a condition's or node's) that throws is reported, and the stage is taken to read
other actions: its action is evaluated at every step. A backend's `Name` and `Namespace` are its identity and must
not throw: they are read when it registers devices and in log text.

`ExtensionContractTests` puts a stage whose every overridable member throws in each slot, and
`EveryAllThrowingStage_OverridesEveryOverridableMember` fails when the plugin adds a virtual member that stage does
not throw from, so a new member a third party can override is isolated or named with a reason. `EverySlot_IsReachedByAScenario`
fails when a slot has no scenario that faults in it.

Calls the game makes itself on an extension (`TryGetProgress` through `GetTriggerProgress`, `Describe`) pass the
exception on to the game.

`ExtensionFaults` records what was caught: `Count`, the last `RecentCapacity` faults in `Recent` (each an
`ExtensionFault` with its `Slot`, `ExtensionType`, `Member`, `Exception`, `User` and `Action`), and `Raised` for every
one. Each distinct fault (slot, type and member) is logged once with `GD.PushError` until `ExtensionFaults.Clear()`,
so a stage that throws every frame does not flood the log. In a test, assert that `ExtensionFaults.Count` stayed zero.

### The plugin's own bugs

The same catch would also hide a bug in the plugin itself, so a fault is marked `ExtensionFault.IsInternal` when the
code that threw is the plugin's own and so is the object in the slot (a built-in modifier, trigger or backend). A
built-in wrapper around your code (the eye-tracker backend around your tracker) is not internal, and neither is your
callback that called into the plugin and got an exception back. An internal fault is logged as an internal error to
report, and recovered from the same way.

`ExtensionFaults.ThrowInternalFaults = true` is the strict mode for tests and debugging: an internal fault is recorded,
then thrown out of the call that caught it with its original stack, so it fails the test that hit it instead of passing
as input quietly turned off. Third-party faults are isolated either way. It is off by default, so a shipped game
reports the bug and keeps running. The plugin's own test suite runs with it on.

Exceptions outside the extension slots (the evaluator itself) are not caught as faults at all: a user whose tick throws
does not stop the other users from ticking, and `EnhancedInput.Tick` throws the exception once every user has ticked.

`ExtensionContractTests` proves the table: for every extension point it puts an implementation whose every member
throws in its slot, next to a working action of the same user and a second user, and checks that ticking never throws,
that the other input works throughout, that the hostile action never fires and nothing stays held after release, and
that the fault was reported.

## Registration

Registering is optional: an extension works without it. A registered one is checked once, at startup, so a mismatch is
a clear message instead of a failure deep in a tick, and diagnostics can name it.

```csharp
var result = InputExtensions.Register(new InputExtensionInfo("com.example.customdevices", "1.2.0")
{
    Name = "Custom Device Support",
    RequiresPlugin = ">=1.0.0 <2.0.0",
    Capabilities = ExtensionCapabilities.Backend | ExtensionCapabilities.Haptics | ExtensionCapabilities.CustomPayloads,
    Dependencies = new Dictionary<string, string> { ["com.example.hidcore"] = ">=2.1.0" },
}, out string reason);
if (result != ExtensionRegistration.Registered) GD.PushError(reason);
```

Register from the extension's own startup code (an autoload's `_EnterTree`, a module initializer), dependencies first.
`Register` refuses, and registers nothing, when the id is not a lower-case reverse domain name (`InvalidId`), a version
or range is malformed (`InvalidVersion`), this plugin's version is outside `RequiresPlugin` (`IncompatiblePlugin`), a
dependency is missing or outside its range (`MissingDependency`), or the id is taken (`DuplicateId`).

Ranges are comparators separated by spaces, all of which must hold: `>=1.0.0 <2.0.0`, `>1.0.0-beta.1`, `=1.2.3`
(an operator may stand apart from its version: `>= 1.0.0`). Versions follow semantic versioning 2.0: pre-releases
order before their release (`1.0.0-alpha.6 < 1.0.0-beta.1 < 1.0.0`), and a pre-release is in a range only when one
of the range's comparators names a pre-release of that same version. So `>=1.0.0` does not accept a pre-release of
1.0, `>=1.0.0 <2.0.0` does not accept a 2.0.0 pre-release, and an extension that works with this alpha says
`>=1.0.0-alpha.6 <2.0.0`.
`InputExtensions.PluginVersion` is this plugin's version; a test keeps it equal to `plugin.cfg`.
`InputExtensions.Registered` and `Find(id)` list what registered, and a `DiagnosticsReport` names them with the faults
caught. The registry keeps its own copy of the
`InputExtensionInfo` it was given, taken before checking it: changing the dependency dictionary afterwards changes
nothing, and the copy it hands out cannot be changed.

`Unregister(id, out reason)` is refused while another registered extension depends on that one, so every registered
extension's dependencies always stay registered and within range: unregister the dependents first.
`InputExtensionsTests` checks that rule after every step of a random register and unregister sequence.

The registry is code only: there is no manifest file. An extension's metadata lives in the code that registers it, so
it cannot drift from a second copy; a manifest is worth adding only if extensions are ever discovered without running
their code.

## Compatibility

- The Extension tier follows semantic versioning from v1.0: a minor version only adds (a new virtual member with a
  default, a new optional interface), a major version may break. Each tier's API is snapshot-tested
  ([baselines](api-tiers.md#baselines)), so a change to it shows up in review.
- A stage's saved properties are part of the game's resources: renaming or removing an `[Export]` property of your
  own stage is a breaking change for the games that saved it.
- What the plugin will add in 1.x without breaking extensions is listed in the design notes on
  [rollback state restoration](design-notes/rollback-restoration.md) and
  [configuration transactions](design-notes/configuration-transactions.md).

## Trust

Extensions are trusted code: they run with the game's permissions. The plugin isolates their exceptions to keep input
working, not to sandbox them. What the plugin loads from files is a different matter: see
[SECURITY.md](https://github.com/CapsaicinBunny/GodotEnhancedInput/blob/main/SECURITY.md) for which files are safe to
load from untrusted sources.
