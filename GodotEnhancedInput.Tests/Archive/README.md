# Archived tests (not compiled)

Tests kept as evidence of behavior the plugin no longer has. Files here end in `.cs.txt`, so neither the test project
nor Godot compiles them; they are not part of any suite.

- `alpha-shims/RenamedSettingsTests.cs.txt`: the loading shims for names used before 1.0.0-alpha.6
  (`EnhancedInputConfig` `Modes`/`DefaultMode`, `BranchModifier` `InputMode`, the recording end reason `ModeChanged`),
  removed in alpha 6 recovery Step 5 by the owner's decision S5-6: files saved by alphas and betas are not kept
  readable; compatibility starts at 1.0.0-rc.1. `DirectionTrigger`'s old `Once` property had no test of its own here.
  The archived file is unchanged from its last compiled version.
