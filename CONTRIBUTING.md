# Contributing

How to build, test and change Godot Enhanced Input. The user documentation is in `docs/`; this page is for people
working on the add-on itself.

## Ground rule

Nothing in the repository (code, comments, docs, commit messages, pull request text) may mention, quote or copy code
from other engines' input systems. Describe behavior in this project's own terms.

## Setup

- .NET SDK 10 (CI pins the exact version in `.github/actions/setup-dotnet`; any 10.0 SDK builds locally).
- Godot 4.8 .NET edition, only to open the project in the editor. The tests bring a headless Godot through NuGet
  (`2dog.engine`), so they need no editor install.
- Once per clone: `git config core.hooksPath .githooks` (formatting check on staged C# files, actionlint on workflow
  files when it is installed).

## Build and test

```shell
# Build as CI does (warnings are errors, except the rules still being phased in: PHASE_IN in .github/workflows/tests.yml)
dotnet build GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj -c Debug -p:TreatWarningsAsErrors=true "-p:WarningsNotAsErrors=CA2231"

# Run every test (about 30 s). On Linux without a display, prefix with: xvfb-run --auto-servernum
dotnet run --project GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj -c Debug --no-build

# One class or method
dotnet run --project GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj -c Debug --no-build -- --filter-class "GodotEnhancedInput.Tests.Pipeline.ContextTests"
dotnet run --project GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj -c Debug --no-build -- --filter-method "*EveryBuiltInStage*"

# Formatting, as the Lint job checks it
dotnet format whitespace --folder --verify-no-changes --exclude .godot bin obj GodotEnhancedInput.Tests/bin GodotEnhancedInput.Tests/obj
```

Wrap long local runs in `timeout`: a test that hangs blocks the run with no output. The test log is long because many
tests check error paths on purpose; search it for `failed` rather than `ERROR`.

### Files the tests write

Several tests compare against checked-in files and rewrite them only when asked. Run the tests with the variable set,
then review the diff:

| Variable | Rewrites |
|---|---|
| `GEI_WRITE_API=1` | the public API snapshots (`GodotEnhancedInput.Tests/Api/PublicApi.<Tier>.txt`) and the GDScript enum class `addons/godot_enhanced_input/Scripting/gei.gd` |
| `GEI_WRITE_GENERATED=1` | the code generator's expected output (`*.generated.cs` in the tests) |
| `GEI_WRITE_GOLDEN=1` | trace golden files |
| `GEI_WRITE_DEMO=1` | the demo's resources |
| `GEI_WRITE_SAMPLES=1` | the GDScript samples' resources (`samples/*_gd/input/`) |
| `GEI_DIFFERENTIAL_WRITE=1` | the differential trace baseline |

## Checklists

Most of these are enforced by a test that fails with a message saying what is missing; the list is here so you can do
them up front.

### Any public type or member

- Classify it: Gameplay types are listed in `Runtime/ApiTier.Gameplay.cs`, other tiers in `Runtime/ApiTier.cs`, and a
  member can take its own tier with `[ApiTier]`. Unclassified public types are Unsupported, and a test fails until the
  type is classified (`docs/api-tiers.md`).
- Regenerate the API snapshots (`GEI_WRITE_API=1`) and check the diff is what you meant.
- Give it a reference category: `docs/group-api.mjs` fails the docs build on a public type it cannot place (add a
  `docs/reference/<category>/<Type>.md` page or extend the patterns in `categories`).
- XML comments: `<see cref>` targets must resolve. The docs check builds with CS1574, CS1734 and CS1735 as errors.

### A GDScript-facing method

- snake_case wrapper on the C# type, validated arguments (no C# exception may escape to GDScript:
  `GdscriptValidationTests` calls every method).
- Name it in `docs/gdscript.md` (a test reads that page).
- A new handle type also goes in `UserApiTypes` in `GodotEnhancedInput.Tests/Api/GdscriptParityTests.cs`; a C#-only or
  renamed member goes in the baseline in `GdscriptMemberParityTests`.
- A new enum the GDScript API takes or returns: regenerate `gei.gd` (`GEI_WRITE_API=1`).

### A built-in modifier, trigger or condition

- An entry in `Runtime/StackEntryInfo.cs`, and the count in `ContextTests.EveryBuiltInStage_IsMarked_AndNothingElseCounts`.
- Modifiers: say how it treats the fourth component (the lists in `ModifierAuthoringTests` and `docs/modifiers.md`,
  section "Four components").
- A reference page in `docs/reference/<category>/`, its index entry, then regenerate the navigation:
  `dotnet tool restore && dotnet DocFxTocGenerator -d docs/reference -s -r --folderRef Index --ordering FilesFirst`.
- A new enum may need a pattern in `docs/group-api.mjs`.
- If it reads another action, a plan entry in `Runtime/InputPlayer.Tick.cs`.

### Saved data and renames

- Never renumber `InputUserNodeRoute` values: scenes store them by number.
- Never rename `TraceOpKind` members: trace archives store their names.
- Renaming a resource type or property: keep the old name loading (`_Set` mappings, as `EnhancedInputConfig` and
  `BranchModifier` do) and keep the script's `.cs.uid` file so scenes that point at it still resolve.

### Every change

- A line under `## [Unreleased]` at the top of `CHANGELOG.md` (create the heading if the top section is a version).
- Draft pull requests run Lint and Tests on Linux and Windows only. macOS, the documentation check and the editor
  smoke test run when the pull request is marked ready; run the docs and editor steps locally
  (`.github/workflows/docs.yml`, `.github/workflows/editor-smoke.yml`) before asking for review if you touched them.
- CI runs only on pull requests into `main`. A pull request into another branch gets no checks: run the commands above.

## Releases

Maintainers only. Move `[Unreleased]` to `[version] — Title` with a summary paragraph, set the same version in
`addons/godot_enhanced_input/plugin.cfg`, merge, then push the `v<version>` tag. `release.yml` checks the two match,
runs every gate and publishes the zip; `docs.yml` publishes the versioned documentation from the tag.
