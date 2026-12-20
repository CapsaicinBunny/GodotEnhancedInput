# Samples

Small games written against the public API the way a project would use it, each with headless tests that play it
through real engine frames and Godot's own input path (`GodotEnhancedInput.Tests/Samples`). They were written from the
docs first; where the docs were not enough, the test or the code says so in a comment.

| Folder | Language | Shows |
|---|---|---|
| `platformer_cs` | C# | `InputUserNode`, reading the physics frame, a jump buffer (`TryConsumeBufferedTrigger`), short hops (`WasReleased`), tap and hold on one key, a hold with a progress bar, a pause context that blocks gameplay, prompts in the HUD, picking up a pad mid-game |
| `platformer_gd` | GDScript | the same game in GDScript only, with editor-made resources (`input/`); every test runs against both versions |
| `couch_coop` | C# | press-to-join (`InputJoinAdapter`), one menu per player (`InputUIAdapter`) on screen at once, ready up, per-pad characters, unplug and replug |
| `controls_menu_gd` | GDScript | a controls screen: capture the next key, conflicts swap, a rebinding session with undo, back and apply, the profile saved and loaded on the next run |
| `touch_kart` | C# | `VirtualJoystick` and `VirtualButton` (two fingers at once, mouse on desktop), an engine rumble whose strength follows speed, a one-off crash effect, `scope.PlayHaptic` |
| `brawler_replay` | C# | a custom trigger (mash to escape, with progress) and a custom modifier, recording a session to a file and replaying it into the same game, and an `InputTester` determinism check |

Run one scene with F6 in the editor, or the tests with
`dotnet run --project GodotEnhancedInput.Tests/GodotEnhancedInput.Tests.csproj -- --filter-namespace "GodotEnhancedInput.Tests.Samples"`.

The C# samples build their actions in code so each fits in a file or two; a game would usually make them as `.tres`
files in the editor. The GDScript samples can't build them in code (the factories are C#), so their resources are
saved by Godot from C# definitions in `SampleResourceWriter`: run the tests with `GEI_WRITE_SAMPLES=1` after changing
one.

The C# samples are in the `GodotEnhancedInput.Demo.*` namespaces so the API tiers treat them like the demo (not part of
the plugin's API). They compile into the game's assembly with the plugin, so the plugin's rule for what Godot registers
for scripts applies to them too: a nonpublic member, or a public property with a private setter, is marked
`[IgnoreMember]`, since Godot would otherwise let any script call or write it (`SB052`, see CONTRIBUTING.md).
