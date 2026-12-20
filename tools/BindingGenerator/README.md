# Script binding generator

C# is the plugin's one implementation; scripts (GDScript today) reach it through snake_case methods on the same classes.
This tool reads the plugin's C# source with Roslyn and decides, member by member, how each reaches scripts. It writes
the bindings it can (thin forwarders), checks the ones written by hand, and writes the manifest of everything scripts
can call. It is a development tool: the plugin does not reference it, `GodotEnhancedInput.csproj` leaves `tools/` out,
the Godot editor ignores the folder (`tools/.gdignore`), and a game never runs it. Its attributes are `internal` and
`[Conditional]`, so nothing of them is compiled into the plugin.

```sh
dotnet run --project tools/BindingGenerator -- --check    # what CI runs (lint.yml): fails on any rule broken or file out of date
dotnet run --project tools/BindingGenerator -- --write    # rewrite the generated files (and only those)
dotnet run --project tools/BindingGenerator -- --annotate # maintenance: mark [IgnoreMember] what SB052/SB053 report
dotnet run --project tools/BindingGenerator -- --check --report report.md   # every member, every script method, and its state
dotnet run --project tools/BindingGenerator -- --check-built # after building Debug, ExportDebug and ExportRelease: what the DLLs register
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

An enum crosses into a script as an int, so any number can arrive: a generated method checks it is one of the enum's
values (or made of its flags) before the call, and otherwise reports `GEI2004` and returns its neutral value. A setter
cannot answer that it refused, so a property of an enum type gets a hand-written setter. A generic method is never
generated (scripts get typed forms written by hand), and Godot does not bind one anyway.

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

## What the analysis compiles, and what it cannot see

The analysis compiles the plugin with the settings `GodotEnhancedInput.csproj` builds it with: `BuildConfiguration` in
`Core/SourceSet.cs` holds each configuration's compiler symbols (the editor build, Debug with `TOOLS`; `ExportDebug`;
`ExportRelease`), the language version, nullable and unsafe settings, and a generator test reads the real values from
MSBuild and fails when they drift. The bindings come from the editor build; each export build is analyzed too and must
give the same files (`SB051`: keep script members out of `#if TOOLS`). For the checks, the analysis then runs Godot's
own C# source generators on each configuration (`Godot.SourceGenerators` of the plugin's Godot version, loaded from
the tool's output): with them and the files the generator writes, each must compile with no error at all (`SB050`).
The Godot API it compiles against is the plugin's own version: `BindingGenerator.csproj` reads it from the
`Godot.NET.Sdk/x.y.z` of `GodotEnhancedInput.csproj`, and a test checks the test engine (2dog) has it too.

What Godot's generators register is what scripts can reach. Godot registers every method, property and field of a C#
script class whose types it can marshal, private ones included: a script could call them, and read and write the
fields. Scripts use the public API, so every nonpublic member Godot would register on a class the exported game has
must be marked `[IgnoreMember]` (`SB052`; `--annotate` adds the mark). A private method the plugin calls by its Godot
name (`CallDeferred(MethodName.X)`) then fails to compile (`SB050`): call it through a delegate instead
(`Callable.From(X).CallDeferred()`). Editor-only classes are left out. A public property with a nonpublic accessor
counts: Godot registers the property with both accessors, so a script could write it through its private setter.

The rule covers the whole assembly a game builds, not only the plugin's folder: the demo
(`addons/godot_enhanced_input_demo`) and the samples (`samples/`) compile into it too, so their classes follow
`SB052` like the plugin's. The analysis adds every file `GodotEnhancedInput.csproj` compiles (everything but
`GodotEnhancedInput.Tests/` and `tools/`; a generator test compares the list with MSBuild's) to the compilation the
checks use; it generates bindings from the plugin's folder only, and `SB053` (below) covers only the plugin's classes.

One rule keeps nonpublic members registered: the fields and properties of a `[Tool]` class (or of a class nested in
one). When the editor rebuilds the C# assembly it saves and restores exactly the members Godot registers
(`SaveGodotObjectData`/`RestoreGodotObjectData`, which Godot's generators write from the same list), so hiding them would
reset a live editor instance's state, such as its child controls, on every rebuild. The generator lists them as kept
(the summary line and `--report`); a `[Tool]` class's methods are hidden like any other.

One decision keeps a member registered: `[ScriptReachable("why")]`, on a nonpublic member itself (SB052's exception,
such as a callback the engine calls by name), or on a class for its public members (SB053's). Each such member is the
project owner's decision, recorded in one list, `script-reachable-approved.json` (next to this file): its declaring
type, its complete signature (access, return type, name and parameter types; a property's accessors with their access),
and the build configurations it is approved for (`Debug`, the editor build, `ExportDebug`, `ExportRelease`). In every
configuration, every class included (editor-only ones too), each member a decision keeps must be an entry approved for
that configuration, and each entry approved for a configuration must be there (`SB055`). An overload, the same member
on a nested class, a member under `#if !TOOLS` or a changed accessor is another entry, which only the owner adds. The
engine test `ScriptBindingManifestTests` checks the running editor build against the same file.

A script form that returns a Godot collection (`Array`, `Array[T]` or `Dictionary`) is GDScript's alone, not C# API
(#169, option A): the generator writes it `private`, marks it `[ScriptReachable]` with the reason
`Analyzer.ReleasedReason`, and hands its collection to `ScriptCollectionRelease.AfterMarshalling`, which disposes the
collection's C# wrapper on the engine thread once Godot's glue holds its own reference (at the next such call or at the
end of the frame). Scripts see the same method, its name, parameters, defaults and return type unchanged; C# code uses
the member the form comes from. Left to the .NET finalizer, the wrapper's release of what it holds (devices, routes,
actions, contexts only C# keeps) swaps those objects' GC handles off the engine thread, which Godot reports as "Handle
is not initialized". Each such form is an entry of the approved list like any other `[ScriptReachable]` member, so a
new one fails `SB055` until the owner approves it. A script *property* that returns a collection is `SB057`: a getter
can't be made private.

A script form that takes a `Variant` (an action or context by name or object, a value; #169, option B) is GDScript's
alone the same way: private, `[ScriptReachable]` with `Analyzer.ArgumentsReason` (`Analyzer.ReleasedBothReason` when it
also returns a collection), and its body is wrapped in a `try`/`finally` that disposes each `Variant` parameter
(`ScriptMethod.ReleasedArguments`): the copy Godot's glue makes of the script's argument for the call, which nothing
else disposes. The `finally` covers the checks, a refusal (the guard's `catch`), an early return and the call, so
every path releases it; only that copy is disposed, never what it names, and parameters of other types are left as
they are. A script property assigned a `Variant` is `SB057` too. Plugin code that calls such a form (a scope's forms
call its user's) calls it by its Godot name, as a script does.

A script form whose parameter is a Godot collection (`Array`, `Dictionary` or their generic forms; #169, the three
`with_devices`, `without_devices` and `set_device_pose` today) is released the same way: the glue wraps the script's
collection in a managed wrapper for the call, and the `finally` disposes that wrapper (`?.Dispose()`, as a script may
pass null), never the collection or its elements. Its reason is `Analyzer.CollectionArgumentsReason`
(`Analyzer.ReleasedMixedReason` when it also takes a `Variant` or returns a collection).

`SB060` keeps that release single: every plugin method such a form reaches with a `Variant` or a Godot collection
(its `Via` adapter and what that calls, through any depth) must leave that argument to the form, so the check refuses
in one a `Dispose()` (or `?.Dispose()`) of such a parameter, `using (p)` and `using var x = p`. A second release throws in a game (Godot's disposables tracker
refuses it, "Disposable not registered"), which the engine tests' host does not show. `ScriptData`'s `…Owned` builders
own what they are given by contract and are not held to it.

`SB059` keeps the builders of those collections honest: every plugin method a collection-returning form reaches (the
`Data` converters, the `Script*` readers, and what they call) builds on `ScriptData` (`Put`, `PutOwned`, `Append`,
`AppendOwned`), which disposes each Variant and nested collection it adds once the collection holds its own copy. The
check refuses, in those methods, an implicit conversion to `Variant`, `Variant.From` or `VariantUtils`, a collection
mutator (`Add`, `Insert`, `Merge`, an indexer set and the like), putting a collection with `Put` instead of
`PutOwned`, putting a Variant the builder made itself, and a typed collection of collections built from a list. A
Variant passed in as a parameter is the caller's and is put as it is.

`--check-built` checks what the compiled assemblies really register, not the source: it reads
`.godot/mono/temp/bin/{Debug,ExportDebug,ExportRelease}/GodotEnhancedInput.dll` with System.Reflection.Metadata (nothing
is loaded or run). Godot's generators give each script class a `GodotInternal` class with one trampoline per method,
property and field scripts reach; the check reads which member each trampoline's IL calls or accesses, requires them to
agree with the `MethodName` and `PropertyName` tables, and applies SB052 (classes the ExportRelease build has) and SB055
(every class) to each configuration, on everything the assembly compiles: the plugin, the demo and the samples. A trampoline it cannot resolve, a missing configuration or a
DLL older than the source fails it (`SB056`). Lint builds the three configurations and runs it.

On every shipped class Godot also registers the public C# members under their C# names, a second surface beside the
generated snake_case API (D12, extended to every shipped class in U-A): each must be `[IgnoreMember]` too (`SB053`; `--annotate` adds the mark), but for what
Godot or the editor needs by that name: engine callbacks (`_Ready`), overrides of an engine or .NET member
(`ToString`), `[Export]` properties (the inspector, saved files), virtual members, and a `[Tool]` class's data.

What Godot really binds is also checked against the running engine, in the plugin's test suite:

- `ScriptBindingManifestTests` compares the manifest with each script's method and property lists as Godot reports
  them, signatures included.
- `WhatScriptsCanReach_IsTheCommittedSurface` writes everything a script can reach on each script-facing type to
  `GodotEnhancedInput.Tests/Api/ScriptSurface.txt`, with the C# access of each member, and fails on any nonpublic
  one but a `[Tool]` class's data (marked kept). A new member shows up in its diff. Rewrite it on purpose with
  `GEI_WRITE_API=1`.
- `GdscriptValidationTests` calls every snake_case method from GDScript with hostile arguments, an undefined enum value
  among them, and requires each to be refused with a report.

## Signal emitters (#169)

Every `[Signal]` the add-on declares gets an emitter in `Generated/{Type}.Signals.g.cs` (`Core/SignalEmitters.cs`):
`Emit{X}Signal(typed arguments)`, internal and `[IgnoreMember]`, so scripts and the editor's reload never see it. It
makes one `Variant` per argument, emits through the span overload (no array), and disposes the variants it made in a
`finally`, on the emitting thread, in reverse order: an argument that fails to convert, or a handler that throws, still
releases what was made. A `Variant` parameter is the caller's and is passed through untouched. Where any argument is not
a `Variant`, `Emit{X}SignalBorrowed(in Variant ...)` also exists for a caller that owns cached variants (the action
signals' per-state argument): it never disposes. Left to the .NET finalizer, a temporary's release can take an object
only C# holds to one reference on the finalizer thread, where Godot swaps its GC handle while the engine thread uses it.

`SB058` keeps every emission on that path. It rejects, in the add-on's code: `EmitSignal` of an add-on signal (by
`SignalName.X` of an add-on class, by a string literal or a `static readonly` name with an add-on signal's name),
`EmitSignal` with a name it cannot resolve, Godot's generated `EmitSignal{X}` for an add-on signal, and an implicit
conversion into a `Variant` parameter of an emitter (it would make a temporary nobody releases). Engine signals
(`SignalName` of a Godot class, such as `Resource.SignalName.Changed`) and user signals added at run time under a name
no declared signal has stay allowed.

## Languages

`Core/` is language-neutral: the analysis, the model (`Model.cs`), the C# emitter. Godot calls a method by the same name
from every scripting language, so the bindings are shared. A language is a target (`Targets/IScriptTarget.cs`) that
renders the model: its type names, its rules, its files. `GDScriptTarget` writes `docs/bindings/gdscript.json` (every
script method of every type with its GDScript signature, how it is bound, and every C#-only member with why) and
`Scripting/gei.gd` (the `[ScriptEnum]` enums as `GEI.*` named values). Another language would add a target, not change
the analysis.

## Where the bindings stand

Every script method is generated: 542 of 542 (22 of them script-only entry points), none written by hand. Each step
left the manifest unchanged except for the binding origin (and, for the forwarders that declared `int` for an enum or
used another parameter name, the enum's name and the parameter's).

`--strict` fails on any public script method written by hand (`SB054`), unless it is an allow-listed exception
(`[ScriptManual]` with a `Reason` and a `Plan`, listed as a warning on every run); there are none. It also fails on any
non-public snake_case method (`SB038`: C# access does not hide a method from Godot, `has_method` is true and the call
works). CI runs `--check --strict`.

Generation and maintenance are separate. `--check` (CI, and the default) reads and reports; it never edits a file.
`--write` rewrites only the generated files (`Generated/*.g.cs`, `gei.gd`, the manifest) and refuses while a rule is
broken. `--annotate` is the one mode that edits the C# source: it adds the `[IgnoreMember]` marks `SB052` and `SB053`
ask for, nothing else, and only when run by hand; `--check --strict` then fails on any mark still missing (an exposure
nobody chose) and on any hand-written public script method. The build never runs the tool.

`GodotEnhancedInput.Tests/Api/ScriptBindingManifestTests.cs` compares the manifest with the running engine: the same
methods, argument counts, argument and return types, and script properties for every type.
