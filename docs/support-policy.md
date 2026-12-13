# Support and compatibility policy

What each release of Godot Enhanced Input runs on, and what it promises about files saved by earlier releases. The
table below is checked by a test (`SupportPolicyTests`) against the project file, the test project, the CI setup
and the README, so it cannot drift from what the build really uses.

## Godot and .NET

<!-- support-policy: checked by GodotEnhancedInput.Tests/Compatibility/SupportPolicyTests.cs -->
```text
godot-minimum = 4.8
godot-tested = 4.8
dotnet = net10.0
dotnet-sdk = 10.0.405
platforms = linux, windows, macos
```

- **Godot**: the minimum is Godot 4.8 (.NET edition only) for every 1.x release. The add-on is built against
  GodotSharp of the minimum version, which is what lets one build load on that version and every later one. When a
  newer Godot (4.9, ...) comes out, later releases test on it too (`godot-tested` lists them) and may use what it adds
  only behind a check, so 4.8 keeps working. An earlier version than the minimum cannot load the add-on. Raising the
  minimum is a major release.
- **.NET**: the target framework is the one that Godot version's GodotSharp requires. The SDK version is the one CI
  pins (`.github/actions/setup-dotnet`); a later SDK of the same major version builds the add-on too.
- **Platforms**: every test runs on the platforms listed, in CI (macOS on every push to a ready pull request).
- **Exported games**: each release, and main every week, installs the packaged add-on in a fresh project, exports it
  as a Linux release game and runs the C# and GDScript smoke tests in the exported game, loading the resources the
  last captured release saved (from rc.1 on) (`.github/consumer-smoke/run.sh`). Mobile and web exports are not tested in CI; see
  [platforms and hardware](platforms-and-hardware.md).

## Files saved by earlier releases

From 1.0.0-rc.1 on, files saved by a release keep loading in every later version:

- **Resources and scenes** (actions, contexts, configurations, modifiers, triggers, layouts, sequences, touch
  controls...): every stored property keeps its name, or a renamed property is still read under its old name; a
  renamed or moved class keeps a script at its old path and its old uid, so both files saved at run time (scripts
  named by path) and files saved by the editor (scripts named by uid) load; an enum number keeps its meaning.
- **JSON files** (profiles, recordings, touch layouts, profiler traces): a file of an older format is migrated when
  it is read. A file of a newer format than the running version reads is refused, never guessed at, and saving over
  it keeps it first as `<file>.format<N>.bak` (a damaged file as `<file>.unreadable.bak`), so running an older build
  never destroys what a newer one saved. When a different backup already has that name, the next free `.2.bak`,
  `.3.bak`... is used (up to 100; past that the save is refused), and a file that cannot be read is not overwritten. Files larger than 256 MiB are not read.
- **Dropping** support for an old file format, or a property's old name, happens only in a major release, and is
  listed in the changelog.

How it is enforced: `tools/compat/capture-fixtures.sh <tag>` runs a released version's own code to save one file of
every type and format (`GodotEnhancedInput.Tests/Compatibility/Fixtures/<version>`), and every test run loads all of
them with the current code and compares every value. A generated snapshot of everything a file can hold
(`Compatibility/SavedSchema.txt`) shows each change in review; a change that would stop an old file from loading
fails the tests until it is migrated and listed in `Compatibility/SavedSchemaChanges.cs`. The snapshot holds each
property's default too: Godot leaves a property that has its default out of a file, so changing a default changes
every file saved with it, and fails until listed in `SavedSchemaChanges.ChangedDefaults`. JSON files store enum members
by name, so the fixtures hold an override of every source kind; and a file of an older JSON format must keep every
value it held through the migrations (`SavedSchemaChanges.MigratedJsonKeys` lists the keys a migration may change).
A save that cannot be written completely (a full disk) is an error and leaves the file that was there as it was.

When a change fails those tests:

1. A rename: read the old name in the class's `_Set` (or keep a script at the old path), and list the rename in
   `SavedSchemaChanges.cs`.
2. A change to what a JSON format writes: raise its number, add the migration from the number before in
   `Runtime/SavedJson.cs`, and add a file of the old number to `Compatibility/FormatFixtures`.
3. Then rewrite the snapshot with `GEI_WRITE_API=1` and review its diff.

At each release, capture that release's fixtures (`tools/compat/capture-fixtures.sh v<version>`) and commit them; from
rc.1 on, the next release cannot be prepared until they are in (`SupportPolicyTests`).

Files saved by pre-releases (alphas and betas) are not kept compatible: a pre-release may change any saved format
without a migration, and the plugin does not read files of an earlier pre-release format. The public API is frozen
from beta.1 (beta.2 at the latest); after that, pre-releases bring only bug fixes and performance work. Until rc.1 is captured, the same tests run on files the current code saves, so a property that
does not load back, or a JSON format that does not write back the same, still fails.
