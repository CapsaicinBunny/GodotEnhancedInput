# API compatibility tiers

Not every public C# type carries the same promise. Some types are public only because Godot needs them (editor
widgets, scripts the editor instantiates) or because a tool does. Each public type is in one tier, and the tier says
what changing it means.

| Tier | What is in it | Promise |
| --- | --- | --- |
| **Gameplay** | The host, users, frames, actions, contexts, routes, resources, built-in modifiers, triggers, conditions and sequence nodes, scene nodes | Stable from v1.0: a breaking change waits for a major version |
| **Extension** | What custom code builds on: `InputModifier`, `InputTrigger`, `InputCondition`, `SequenceNode` and their contexts and memories, `InputBackend` and `BackendAttachment`, the haptics output interfaces, custom payloads | Stable from v1.0, like gameplay |
| **Tooling** | Editor integration, validation, code generation, import, diagnostics and profiling | May change in a minor version |
| **Unsupported** | The demo and anything public only for Godot | No promise |

`ApiTiers.Of(type)` answers for any public type, and `ApiTiers.Of(member)` for a member. Every tier is a list the
assembly states: Gameplay in `Runtime/ApiTier.Gameplay.cs`, Extension and Tooling in `Runtime/ApiTier.cs`; scripts
under `addons/godot_enhanced_input/Editor/` are Tooling and the demo is Unsupported. A public type that no list names is
**Unsupported**, so a type made public by accident carries no promise until someone decides its tier (a test fails
until they do). A nested type is in its outer type's tier.

A member can sit in a lower tier than its type: `[ApiTier(ApiTier.Tooling)]` on a method of a Gameplay type (the
editor's cycle checks on `InputSource`, for example) or `[ApiTier(ApiTier.Extension)]` on the helpers custom stages
use (`ActionValue.Shape`, `ActionValue.ToQuaternion`). Each tier's baseline lists those members under their type,
marked "members only".

What an extension may rely on beyond the types (threads, state, what happens when it throws, registration) is
[the extension contract](extensions.md).

## Extension memory

A custom trigger or modifier keeps its state through `context.Memory.GetCustom<T>()`: one class of its own, created
the first time and dropped when the memory resets. `TriggerMemory.LastPhase` is readable. The timers, counters and
sample rings the built-in stages use are internal, so they can change without breaking a custom stage.

## Baselines

The tests keep one checked-in listing per tier (`GodotEnhancedInput.Tests/Api/PublicApi.<Tier>.txt`), so a change to
an editor widget shows up apart from a change to the gameplay contract. Rewrite them with `GEI_WRITE_API=1` when a
change is intended, and review the diff of each file for what its tier promises.

## Results and failures

The public API reports a failure the same way for the same kind of failure:

| Situation | C# | GDScript |
| --- | --- | --- |
| A programming error (a null argument, a handle of another user) | `ArgumentException` and its kin | `false` or `null`, with an error in the log |
| Using a closed user or a disposed handle | `ObjectDisposedException` | `false`, `null`, or the neutral code below, with an error |
| An expected rejection (a name that may not exist, a route that may conflict) | a `Try…` method returning `bool` (with an `out` detail where there is one), next to a plain method that throws | the `Try` behaviour: `false` or `null` |
| A file operation (save, export, delete) | Godot's `Error` | the `Error` code (`ERR_UNAVAILABLE` on a closed user) |
| Reading a profile or preset | `ProfileLoadStatus` | the status as an integer (`0`, none, on a closed user) |
| A device the request cannot reach | `bool` (accepted or not) or a null handle | the same |
| An output command (light, trigger resistance, force feedback, handheld vibration) | `bool`: sent to at least one device that reports the capability ([what it means](sources-and-devices.md#what-a-commands-result-means)) | the same |

For example: `user.SetRoute(route)` throws on a conflict and `user.TrySetRoute(route, out conflicts)` returns them;
`user.Layouts.Set("southpaw")` throws for a layout the configuration does not have and `TrySet` returns false;
`user.Profiles.Save()` returns an `Error` and `user.Profiles.Load()` a `ProfileLoadStatus`.
