# Security policy

## Reporting a vulnerability

Please report security problems privately, not in a public issue: use **Report a vulnerability** on the repository's
**Security** tab (GitHub private vulnerability reporting). If that is not available to you, open an issue that asks for
a private contact and leaves out the details.

Say which version you used, which file or API is involved, and how to reproduce it. A file that crashes the game, hangs
it, or makes it run code it should not is a security problem; so is any way around the guarantees below.

## Supported versions

| Version | Fixes |
| --- | --- |
| Latest release (and, before 1.0, the latest pre-release) | Yes |
| Older releases | No: update to the latest |

From 1.0, security fixes are released for the latest minor version of the current major version.

## What may come from an untrusted source

Players share profiles and recordings, mods ship layouts, and a downloaded file can be anything. The plugin reads its
own **data formats** as untrusted input; **Godot resources and code** are trusted, because Godot itself treats them as
part of the game.

| Input | From an untrusted source? | Notes |
| --- | --- | --- |
| Profiles (`InputProfile.FromJson`, `Load`, a user's `Profiles.Load`) | Safe | JSON data only. A profile changes bindings and settings: that is its purpose, so treat what it rebinds as the player's choice. |
| Recordings (`InputRecording.FromJson`, `Load`) | Safe, with one known gap | Data only. Replaying one feeds the input it holds to the game, as a player could. A tick may hold a negative time step (issue #111); playing it counts it as zero. Custom payloads go to the reader the extension registered: that reader must validate its own data. |
| Touch layouts (`TouchLayout.FromJson`, `LoadJson`) | Safe | Rects, scale and opacity; scale and opacity are clamped to their ranges. |
| Profiler traces (`InputProfiler.FromJson`) | Safe | Tooling data. |
| Source paths and sources as JSON (`InputSourcePath.ParseOrNull`, `BindingEditing.TryParsePath`, `InputSourceJson.FromJson`) | Safe | Refused past 64 levels of nesting. `InputSourcePath.Parse` throws a `FormatException` by design: use `ParseOrNull` for untrusted text. |
| Godot resources (`.tres`, `.res`: actions, mapping contexts, configurations, device profiles, sequences, haptic effects) | **Not safe** | A Godot resource can hold scripts that run when it loads. Load only resources the game ships. Never call `ResourceLoader.Load` or `GD.Load` on a file a player or a mod downloaded. |
| Extensions (custom stages, backends, outputs, payload readers) | **Trusted code** | They run with the game's permissions. The plugin keeps input working when one throws ([stages](docs/modifiers.md#when-a-stage-of-your-own-fails), [backends and outputs](docs/backends.md#when-a-backend-call-fails)); it does not sandbox them. |
| Diagnostics reports and captures | Write-only | The plugin writes them; it has no reader for them. |

For every input marked safe, the plugin guarantees:

- **No code runs.** The formats are JSON read field by field; nothing names a type to instantiate or a script to load.
- **No exception escapes.** A malformed file, a wrong type, a missing field, a repeated key, a key or string holding
  half of a UTF-16 surrogate pair, `NaN` or a number too large for its field gives a clean refusal (null, a status such
  as `ProfileLoadStatus`, or an `Error`) or skips the broken entry with a warning. A file of a newer format is refused,
  not misread.
- **No non-finite numbers.** What loads holds no `NaN` or infinity. The one known gap is the negative recorded time step
  above.
- **Bounded work.** Nesting is limited (source paths 64 levels, composite sources as users read them, JSON by the
  parser's depth limit), and each saved format refuses a file larger than its budget before parsing it: 4 MiB for
  profiles and touch layouts, 32 MiB for recordings and profiler traces ([limits](docs/limits.md#saved-files)).
- **Nothing is destroyed.** Saves write a temporary file beside the target and then move it over the old one, and a
  file the plugin cannot read is kept aside before a save replaces it. Saves are not flushed to the disk device, so a
  power loss right after a save is not covered ([support policy](docs/support-policy.md)).

What the plugin does not limit: the memory a valid file takes while it is read (a file at its budget can take about 30
times its size), and what valid content does (a profile may rebind every key; a recording may hold an hour of input).
Check sizes yourself before loading a file from the network, and keep recordings a player can send you within what
your game needs.

## Output safety

Rumble, trigger rumble, adaptive trigger resistance and force feedback never keep running on their own. Whatever a user
started is stopped when:

- its device disconnects,
- the application loses focus or is suspended (`EnhancedInput.StopHapticsWhenInactive`, on by default),
- the user is closed, or its route no longer gives it the device,
- the host is freed (plugin shutdown),

and a stop that fails (the output or backend throws) is tried again each tick while it is the same connection of the
same device, and dropped when the device goes away. A command that applied and then threw is stopped the same way.
Motor rumble is sent with a bounded duration (at most 2.5 seconds, refreshed while it lasts), so a pad stops by itself
if the game stops ticking; force feedback and trigger resistance stay until stopped, which the events above do.

## How this is checked

These tests run on every CI build:

- `HostileInputTests`: every loader of untrusted text gets a hostile corpus (empty, truncated, wrong types, huge
  numbers, deep nesting, enormous collections, repeated keys, lone surrogates, newer formats) and every field of a
  valid file replaced with hostile values, from memory and from disk. It finds the public loaders by their shape, and
  fails when a new one is not in its corpus. Known defects it finds are listed with their issue in its deferred
  inventory, and a test fails once one of them is fixed, so the list cannot go stale.
- `ExtensionFaultTests`, `ExtensionFaultRecoveryTests`, `ExtensionCompileFaultTests`, `ExtensionFaultLogTests`: a
  project's stage that throws or gives an invalid value, while evaluating, compiling or validating, and what the
  binding, its action, the other bindings and users and the log do then and after it recovers.
- `BackendOutputFaultTests` and `UserTickIsolationTests`: a backend or output that throws, and a user whose tick fails.
- `OutputCleanupContractTests`: every output kind against every way its device, user or host can go, also with a stop
  that throws.
