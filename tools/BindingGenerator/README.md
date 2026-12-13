# Script binding generator

C# is the plugin's one implementation; scripts (GDScript today) reach it through snake_case methods on the same classes.
This tool reads the plugin's C# source with Roslyn and decides, member by member, how each reaches scripts. It writes
the bindings it can (thin forwarders), checks the ones written by hand, and writes the manifest of everything scripts
can call. It is a development tool: the plugin does not reference it, `GodotEnhancedInput.csproj` leaves `tools/` out,
the Godot editor ignores the folder (`tools/.gdignore`), and a game never runs it. Its attributes are `internal` and
`[Conditional]`, so nothing of them is compiled into the plugin.

```sh
dotnet run --project tools/BindingGenerator -- --check    # what CI runs (lint.yml): fails on any rule broken or file out of date
dotnet run --project tools/BindingGenerator -- --write    # rewrite the generated files
dotnet run --project tools/BindingGenerator -- --check --report report.md   # every member, every script method, and its state
dotnet run --project tools/BindingGenerator.Tests         # the generator's own tests
```

## Why a Roslyn command-line tool, and physical files

Godot exposes C# methods to scripts through its own source generator. Source generators cannot see what other source
generators emit in the same compilation, so bindings emitted by a source generator of ours could be invisible to
Godot's. The generator therefore writes ordinary `.g.cs` partial classes under `addons/godot_enhanced_input/Generated/`,
committed like any other code: Godot sees them, a pull request shows them, and users install the plugin as before.
Roslyn (not text matching) resolves overloads, generics, attributes, nullable types, enums and default values.

## How it decides

A script-facing type is listed in `[assembly: ScriptApi(...)]` (in `Scripting/ScriptBindings.cs`). Every public member
of one is exactly one of:

| Classification | How | What the generator does |
|---|---|---|
| generated | the naming rules (default), or `[ScriptBind("name")]` | writes the forwarder: method `M` → `m`, property `P` → `get_p` (`is_p`, `has_p`, `can_p` kept) and `set_p` |
| manual | `[ScriptManual("form", ...)]` | checks that those hand-written methods exist (they validate, take a `Variant`, keep the script failure contract) |
| C# only | `[ScriptIgnore("why")]` | nothing; the manifest lists it with its reason |

and every snake_case method on one belongs to a member that way, or is `[ScriptOnly("why")]`. Nothing is left out
silently. The check fails on a public member with no classification it can use (an event, an overload set, a generic, a
type that cannot cross into a script), on a script method whose C# member is gone, on a classification naming a member
that does not exist, and on a type outside `[ScriptApi]` that declares script methods. Each attribute can sit on the
member or on the assembly (`typeof(Type), nameof(Type.Member), ...`); the assembly form keeps a type's whole script
story in one file.

It also checks what Godot will actually bind, for any language: one method per name (no overloads), no statics,
generics or `ref`/`out`, and only Variant-compatible types (Godot skips any other method without a word). A C# default
value is not carried over: the script form takes every argument. The GDScript target adds its own rules: no reserved
word as a name, and no name a Godot base class already uses (`is_connected`, `get_name` on a node).

Generated methods only forward: `public bool is_open() => IsOpen;`. Validation and conversion stay in shared C# helpers.
A list of Godot objects is returned as a typed `Array[T]`, a list of strings as a `PackedStringArray`; `[UserRead]`,
`[UserChange]` and `[ApiTier]` on the member are copied onto its form, and on a user feature a property's getter is a
read and its setter a change.

### Adapters

Two assembly attributes teach the generator a conversion once, for every type:

- `[ScriptParameter(typeof(EnhancedInputAction), "ScriptAction")]`: a parameter of that type is a `Variant` in scripts
  (the resource, its id or its name). The binding calls the type's `ScriptAction(Variant, string method)` (its own, or an
  interface's), which reports an unknown value and answers null; then the binding returns its neutral value (false, 0,
  null) without calling the member: `was_pressed(action) => ScriptAction(action, "was_pressed") is { } a ? WasPressed(a) : default`.
- `[ScriptReturn(typeof(ActionSnapshot), "ScriptValues.SnapshotData")]`: a return of that type is converted.

So a new action read on `InputUser` or `InputFrame` gets its GDScript form with no hand-written code. The manifest marks
an adapted argument with `accepts`.

## Languages

`Core/` is language-neutral: the analysis, the model (`Model.cs`), the C# emitter. Godot calls a method by the same name
from every scripting language, so the bindings are shared. A language is a target (`Targets/IScriptTarget.cs`) that
renders the model: its type names, its rules, its files. `GDScriptTarget` writes `docs/bindings/gdscript.json` (every
script method of every type with its GDScript signature, how it is bound, and every C#-only member with why) and
`Scripting/gei.gd` (the `[ScriptEnum]` enums as `GEI.*` named values). Another language would add a target, not change
the analysis.

## Where the migration stands

`--migrate` deleted every hand-written method the generator writes the same, and `--write` generated them: 232 of the
542 script methods are generated, and each step left the manifest unchanged except for the binding origin (and, for the
forwarders that declared `int` for an enum or used another parameter name, the enum's name and the parameter's). The
report sorts what is still written by hand for a member the rules cover:

- **custom**: a method that does more than forward (validation, the script failure contract, a dictionary result).
- **signature**: a method whose script arguments differ from the member's (an extra argument, a `Variant` for a value).
- **exact script properties**: the feature accessors (`user.layouts`); the generator writes methods, not properties.

These are deliberate overrides. Where a pattern repeats, an adapter can take it over, as it did for action arguments.

`--strict` fails on any hand-written method the generator would write the same (redundant code), so CI can keep the
migration from sliding back. It goes on in CI once the 10 internal snake_case methods that Godot still exposes are
settled (C# access does not hide a method from Godot: `has_method` is true and the call works). Until then they are
warnings (SB038), and the manifest lists them as `not-public`.

`GodotEnhancedInput.Tests/Api/ScriptBindingManifestTests.cs` compares the manifest with the running engine: the same
methods, argument counts, argument and return types, and script properties for every type.
