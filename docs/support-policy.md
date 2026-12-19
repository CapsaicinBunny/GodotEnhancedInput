# Support and compatibility policy

What each release of Godot Enhanced Input runs on, what it promises about files saved by earlier releases, and where
the API stands. The table below is checked by a test (`SupportPolicyTests`) against the project file, the test
project, the CI setup and the README, so it cannot drift from what the build really uses.

## Godot and .NET

<!-- support-policy: checked by GodotEnhancedInput.Tests/Compatibility/SupportPolicyTests.cs -->
```text
godot-minimum = 4.8
godot-tested = 4.8
dotnet = net10.0
dotnet-sdk = 10.0
platforms = linux, windows, macos
```

- **Godot**: the minimum is Godot 4.8 (.NET edition only) for every 1.x release. The add-on is built against
  GodotSharp of the minimum version, which is what lets one build load on that version and every later one. When a
  newer Godot (4.9, ...) comes out, later releases test on it too (`godot-tested` lists them) and may use what it adds
  only behind a check, so 4.8 keeps working. An earlier version than the minimum cannot load the add-on. Raising the
  minimum is a major release.
- **.NET**: the target framework is the one that Godot version's GodotSharp requires (`net10.0`), built with a
  .NET 10.0 SDK. CI pins one SDK of that family (`.github/actions/setup-dotnet`); the policy names the family, not the
  patch, and any later SDK of the same family builds the add-on too. Moving to another SDK family or target framework
  is a policy change, not a routine upgrade.
- **Platforms**: the tests run on Linux, Windows and macOS in CI (macOS on every push to a ready pull request).
  Passing tests there is what "supported" means; behavior the tests cannot reach is verified by hand before a release
  (see *Saving files* below). Mobile and web exports are not verified; see
  [platforms and hardware](platforms-and-hardware.md).
- **Exported games**: each release, and main every week, installs the packaged add-on in a fresh project, exports it
  as a Linux release game with Godot's .NET export templates (SHA-512 checked against the pin) and runs the C# and
  GDScript smoke tests in the exported game, loading the resources the newest captured release saved (the
  current-format fixtures until rc.1) (`.github/consumer-smoke/run.sh`). Windows and macOS exports are not checked
  this way.
- **Tools**: the GDScript binding generator (`tools/BindingGenerator`) is a development tool for working on the
  add-on. It is not shipped with it, and games do not need it.

## Known engine defects

### C# script lifetime abort (godotengine/godot#109711)

Godot 4.8's C# bridge can end a game with:

```text
ERROR: FATAL: Condition "script.is_null()" is true.
   at: tie_user_managed_to_unmanaged (modules/mono/csharp_script.cpp:1423)
```

This is an engine defect, not one of the add-on's. It is reported upstream as godotengine/godot#109711 and is not
fixed in Godot 4.8. A C# class that derives from `RefCounted` (every `Resource` does) has a script resource, and
nothing but the class's live instances holds that script. When the .NET finalizer releases the last instance, the
script is destroyed on the finalizer thread. A `new` of the same class on the main thread at that moment gets no
script, and Godot aborts the process. Any C# class can hit this, in any project. Ordinary allocation is enough to
trigger it: no forced collection is needed.

**What the add-on does.** It works around the defect for its own classes; it does not fix Godot. From the first
add-on object a game makes, for the rest of the session, the add-on keeps the scripts of its 124 public, concrete,
reference-counted classes loaded. These are found by their `[ScriptPath]`, and include `InputUserOptions`,
`InputRoute`, `ContextHandle`, `InputUser` and its feature objects, actions, contexts, triggers, modifiers and
conditions. Every one has a public constructor, so a game's code can make it with `new`, and the add-on makes many of
them itself. Every such class takes the hold before Godot's own constructor runs, whether the game creates the object
with `new` or Godot loads it from a file, on any thread. Hosts coming and going do not change it, so objects made
before the first host, after the last one, or in another autoload's constructor before `EnhancedInput` exists are
covered. In a game, Godot itself lets the scripts go when it shuts down. In the editor they are let go each time a C#
rebuild unloads the assembly, and the old assembly still unloads. The hold costs about 5 MB of memory, and the first
add-on object takes a few tenths of a second longer to make, once. After that, making an add-on object whose
previous instances are gone is faster than without the hold, because Godot no longer recreates its script each time.
Nothing about the API, saved files or the garbage collector changes.

**Your subclasses of the add-on's classes.** The add-on supports writing your own triggers, modifiers, conditions,
sequence nodes and other resources by deriving from its classes. Every add-on class a game can derive from (each
public class that is not sealed) holds the script of a game's subclass from that subclass's first object, once, for
the same session; deeper subclasses are held the same way. The add-on looks at no other game script and loads
nothing for this: it keeps the script that the new object already uses. This happens after Godot's constructor,
which is safe, because the defect needs an earlier object of the class to have been released, and the first object
of a class has none. Later objects of a class already seen cost one dictionary lookup. The scripts are let go with
the add-on's own, and an editor rebuild still unloads the game's assembly.

**What remains exposed.** Each of these can still abort:

- **Your game's own C# classes** that derive from `RefCounted` or `Resource` but not from an add-on class.
- **Add-on objects made on another thread while the first one is still loading the scripts**, a fraction of a second
  once per session. Such an object does not wait for the load, so that no resource load can deadlock against it.

A game can protect a class of its own the same way. Keep a
reference to the class's script for as long as instances may be created and dropped, for example
`static readonly Script Keep = GD.Load<Script>("res://MyClass.cs");`. This is a workaround, and it is the game's
choice to make.

If the first add-on object of a session is made while Godot loads a resource on a background thread
(`ResourceLoader.LoadThreadedRequest`), the scripts are loaded on that thread. Godot then reports some tens more
"ObjectDB instances were leaked at exit" than it would without the hold (40 to 90 more in our runs). They are
engine records of the nested loads (plain reference-counted objects with no references left), not add-on objects,
and Godot reports the same, with no add-on at all, for any resource that loads others while it is itself loaded on
a thread. The number is fixed once per session: it does not grow with later loads. The scripts themselves are let
go, and nothing else changes. Making any add-on object on the main thread first avoids the message.

**How it is checked.** The tests cannot show the defect, because their fixture keeps every script loaded.
`tools/script-lifetime/run.sh` plays ordinary gameplay with the add-on as shipped in the official Godot binary, and
fails if the game aborts. `tools/script-lifetime/monitor.sh` runs a Godot-only reproduction with no add-on, and
reports whether the engine defect is still present. When it reports the defect as no longer reproduced, the
workaround can be reviewed for removal.

## Saving files

Every file the plugin saves (profiles, recordings, touch layouts, profiler traces, input captures, diagnostics
reports, the debugger tab's exports, the editor's generated classes) is written to a new temporary file beside the
target, read back and compared byte for byte, and only then moved over the old file. A save that cannot be completed
(a full disk, a folder that cannot be written) returns an error and leaves the old file as it was, with no temporary
file behind. What this does not promise:

- **Power loss**: saves are not flushed to the disk device, so a power cut or crash of the operating system right after
  a save may still lose it.
- **One atomic step everywhere**: where a rename cannot replace a file in one step, the old file is first moved aside,
  then the new one put in its place; if that fails the old one is moved back, and if even that fails it is left beside
  the target under a `.old` name (reported as an error), never deleted.
- **Platforms**: this has been verified on Linux. Windows and macOS (replacing a file, a file another program holds
  open, permissions, a failed replace, an interrupted save, backups, temporary files) must be verified before 1.0.0-rc.1.

The editor dock's saves of Godot resources (`.tres`, `.res`: actions, mapping contexts, configurations, device
profiles, exported layouts) use Godot's own saver, which writes over its target. So the dock first copies the existing
file beside it and verifies the copy before overwriting. If making the copy fails, the dock refuses the save. The dock
saves in place and reloads the result to compare its stored properties. A failed save returns an error and attempts
to restore the original bytes or remove an incomplete new file. If restoration fails, the editor Output names the
retained `<file>.<8 hex digits>.gei-save-backup` so the user can recover it. When the backup cannot be renamed back but the
file still holds its original bytes (on Windows, a lock or the read-only attribute refuses the save and the rename
alike), the backup is removed and Output says the file was left unchanged. Every failure says that the resource as the
editor holds it is not saved: the dock does not undo the edit, and Godot's own temporary files are left to Godot.
Output also reports failed cleanup.
Power-loss durability is deferred. The dock does not flush saves to the disk device, and a crash can leave the backup
beside the resource for manual recovery.

A file the current version cannot read (written by a newer version, or damaged) is never saved over unseen: before a
profile, recording, touch layout or profiler trace replaces it, it is kept, byte for byte, as `<file>.format<N>.bak`
(a newer format `N`) or `<file>.unreadable.bak`. When that name holds a different backup, the next free one of
`.2.bak` ... `.100.bak` is used; the same content is kept only once; backups are never overwritten or deleted. A
backup that cannot be written refuses the save, and so do 100 backups of other content (the limit is provisional).

### Size budgets

Each file the plugin reads back has a size budget (provisional desktop defaults, not format guarantees): profiles and
touch layouts 4 MiB, recordings and profiler traces 32 MiB.

- **Reading**: a larger file is refused (a warning, or `ProfileLoadStatus.Unreadable` for profiles) before it is parsed.
  At most the budget and one more byte are read from the file, whatever length the system reports, so a file that grows
  while it is read is refused too. A file within the budget is still parsed whole: a 32 MiB recording or trace can take
  about 1 GB of memory while it is read (about 30 times its size, measured).
- **Saving**: a save larger than the budget is refused with `Error.ParameterRangeError` and an error, and the file at
  the path stays as it was, so the plugin never writes a file it would not read back. The size checked is that of the
  whole text as it is about to be written, measured before any backup is kept or any file is written or replaced. A file at the path that is itself
  over the budget is not saved over either (it is too large to keep a backup of; move it away to save there).
- **Recordings** stop growing at their budget. The size counted is an upper bound of the saved text, measured with the
  writer's own encoding of each entry as it is recorded. It keeps the whole ticks recorded until then (never part of a
  tick), records nothing more until it is stopped, and warns once. A recording also stops, the same way, at an entry
  it cannot write: a custom payload whose `TypeId` or `ToJson()` throws, or whose JSON cannot be written. The tick
  being recorded is dropped whole, the ticks before it are kept, an error naming the payload's type says why once,
  and input goes on as without a recording.
  The entries are written again when the recording is saved. So the count bounds the save only when each custom
  payload writes the same record then as when it was recorded (make payloads immutable). A payload that grew or
  changed since is saved as it writes itself now, and a save it makes too large is refused as above, with nothing
  written. A payload
  that can no longer write itself is refused with `Error.InvalidData`
  ([custom values](structured-values.md#custom-values)). Notes set after recording started are not counted until
  the save. Filesystem failures (a folder that cannot be written, a full disk) are reported by the save and are not
  covered by the count.
- **Profiler traces** write every traced action every frame: about 240 bytes per action per frame (measured), so 32 MiB
  holds the editor's 3,000 frames for about 45 actions, or the default 600 frames for about 230. A larger trace is
  refused when saved; profile fewer frames (a smaller capacity) to save it.
- Text is decoded as Godot does: a UTF-8 byte order mark is skipped and the text ends at the first NUL byte. Bytes that
  are not valid UTF-8 become replacement characters (.NET's rules, which can differ from Godot's in how many).

## Files saved by earlier releases

From 1.0.0-rc.1 on, files saved by a release keep loading in every later version:

- **Resources and scenes** (actions, contexts, configurations, modifiers, triggers, layouts, sequences, touch
  controls...): every stored property keeps its name, or a renamed property is still read under its old name; a
  renamed or moved class keeps a script at its old path and its old uid, so both files saved at run time (scripts
  named by path) and files saved by the editor (scripts named by uid) load; an enum number keeps its meaning; a
  default does not change unnoticed (Godot leaves a property at its default out of a file).
- **JSON files** (profiles, recordings, touch layouts, profiler traces): every file has a format number. A file of a
  newer format than the running version reads is refused, never guessed at. When a format changes after rc.1, its
  number is raised and the new version still reads the old number, tested on a committed file of it.
- **Dropping** support for an old file format, or a property's old name, happens only in a major release, and is
  listed in the changelog.

How it is enforced:

- A generated snapshot of everything a file can hold, with each property's default
  (`GodotEnhancedInput.Tests/Compatibility/SavedSchema.txt`), shows every change in review; rewrite it with
  `GEI_WRITE_API=1` and review its diff. A change that would stop an old file from loading must be listed in
  `Compatibility/SavedSchemaChanges.cs` and still read.
- Committed fixtures (`Compatibility/Fixtures`): `current-format/` holds reviewed files of every saved type and
  format as they are now, and from rc.1 each release adds a folder of what its own code saved
  (`tools/compat/capture-fixtures.sh v<version>`). Every test run loads all of them with the current code: resources
  and scenes with every value, by path and by uid; scenarios with their whole tree of sub-resources; readable JSON
  files without a warning and writing back byte for byte while their format number is unchanged; written-only JSON
  (input captures, diagnostics reports) equal to what the current code writes from the same input. Each folder's
  `SHA256SUMS` locks it: a fixture is never edited, and a folder is never captured over. `current-format/` changes only
  in an approved format-change commit.
- Each release run captures what the tagged code saves (`tools/compat/capture-fixtures.sh`, with the release's own
  capture code) as the `compat-fixtures-<version>` artifact, which is reviewed and committed as
  `Compatibility/Fixtures/<version>` after the release. From rc.1 on, a later release cannot be prepared until every
  earlier release's folder is in (`SupportPolicyTests`); the release being prepared is never asked for its own.
- Hand-written damaged files (`Compatibility/MalformedJson`, with the outcome each must have in `expected.tsv`) are
  read on every run.

Files saved by pre-releases (alphas and betas) are not kept compatible: a pre-release may change any saved format
without a migration, and the plugin does not read files of an earlier pre-release format.

## Where the API stands

- **Alpha 6** finalizes the foundations: the approved API corrections, generated GDScript bindings, safe saving and
  reading, and the checks above. The API is not frozen yet.
- **The API freeze** is intended at beta 1 (beta 2 at the latest, if something was missed). After the freeze, a
  breaking change to the public API needs the project owner's approval; pre-releases then bring bug fixes and
  performance work.
- **Saved-file compatibility** starts at 1.0.0-rc.1, as described above.
