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
generics, `ref`/`out`, or default values, and only Variant-compatible types (Godot skips any other method without a
word). The GDScript target adds its own rules: no reserved word as a name, and no name a Godot base class already uses
(`is_connected`, `get_name` on a node).

Generated methods only forward: `public bool is_open() => IsOpen;`. Validation and conversion stay in the shared C#
helpers (`ScriptReads`, `ScriptActionReads`). A list of Godot objects is returned as a typed `Array[T]`, a list of
strings as a `PackedStringArray`; `[UserRead]`, `[UserChange]` and `[ApiTier]` on the member are copied onto its form.

## Languages

`Core/` is language-neutral: the analysis, the model (`Model.cs`), the C# emitter. Godot calls a method by the same name
from every scripting language, so the bindings are shared. A language is a target (`Targets/IScriptTarget.cs`) that
renders the model: its type names, its rules, its files. `GDScriptTarget` writes `docs/bindings/gdscript.json` (every
script method of every type with its GDScript signature, how it is bound, and every C#-only member with why) and
`Scripting/gei.gd` (the `[ScriptEnum]` enums as `GEI.*` named values). Another language would add a target, not change
the analysis.

## Where the migration stands

This first step generates the exact existing contract and changes no script method. All of today's script methods are
still written by hand; the report sorts them:

- **exact**: a forwarder the generator writes the same (signature, attributes, body). `--migrate` deletes these, then
  `--write` generates them. Trying it on a copy of the branch: 147 deleted and generated, the whole test suite passes,
  and the manifest is unchanged except that those methods say `generated`.
- **names / enum as int / attributes**: a forwarder with other parameter names, an `int` where the member has an enum, or
  attributes the generator would not copy. Each needs a look before it is generated.
- **custom / signature**: a method that does more than forward, or takes other arguments (a `Variant` action). These
  become `[ScriptManual]`, or adapters once a pattern repeats.

`--strict` turns any hand-written method for a generated member into an error; it goes on in CI once the migration is
done. Until then the 10 internal snake_case methods that Godot still exposes (C# access does not hide a method from
Godot: `has_method` is true and the call works) are warnings (SB038), and the manifest lists them as `not-public`.

`GodotEnhancedInput.Tests/Api/ScriptBindingManifestTests.cs` compares the manifest with the running engine: the same
methods, argument counts, argument and return types, and script properties for every type.
