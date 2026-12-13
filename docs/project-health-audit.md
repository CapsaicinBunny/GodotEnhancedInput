# Historical project health audit

This audit records the state at the revision below. Its findings and API names predate the shipped input user API. See the [current architecture](architecture.md) and [public input API design](api-proposal.md) for the current implementation.

**Revision `4d82a91` (main after PR #18) · 253 plugin source files, 59,127 lines · tests 19,957 lines**

Scope: the plugin (`addons/godot_enhanced_input`), its tests and docs. Method: a reference scan of every declared
member against all code, tests, scenes, resources and docs; a scan for repeated code blocks; a list of method names
declared in several files; then each candidate read by hand. Nothing was changed.

## Overall

The codebase is in good shape: no TODO/FIXME debt, 2 compiler warnings (both one bug, below), very little
copy-paste (13 short repeated blocks in 59k lines), and every superseded type is marked and still loads. The real
issues are a handful of **settings that do nothing**, **one latent property clash**, and **families of small helpers
re-implemented per file**, mostly in the diagnostics screens.

## 1. Bugs and features that do nothing (fix first)

| What | Where | Why it matters |
|---|---|---|
| The hysteresis trigger's `ReleaseThreshold` hides the newer `InputTrigger.ReleaseThreshold` (CS0108) | `Triggers/` (the type was removed later) | Two properties with one name: code holding the trigger as `InputTrigger` reads the base one, the Inspector and saves the subclass one. Rename the old one's storage or map it onto the base property. |
| `EnhancedInputConfig.PromptIcons` is exported but never read | `Resources/EnhancedInputConfig.cs:59` | Setting icons on a config has no effect; players use `PromptIconSet` only when given one in code. Wire it into `LoadConfiguration`, or remove it. |
| `EnhancedInputConfig.ProfilePresets` is exported but never read | `Resources/EnhancedInputConfig.cs:77` | Presets listed on a config are not offered anywhere (`ImportPreset` takes a path). Wire it (e.g. `player.GetPresets()`), or remove it. |
| `InputControlScheme.OptionalDevices` is documented but never used | `Resources/InputControlScheme.cs:42`, `docs/modes-and-accessibility.md` | Mode switching ignores it, so the doc promises behaviour that does not exist. |
| Two `DeviceKindOf` disagree | `Prompts/InputPrompts.cs:21`, `Runtime/BindingEditing.cs:158` | An InputMap-action source (and any kind not listed) is *Other* for prompts but *Keyboard & mouse* for the dock's icons and filters. Keep one. |

## 2. Dead code (safe to delete)

Nothing references these (code, tests or docs):

- Editor: `EnhancedInputDock.ErrorColor`, `WarningColor`, `IconFor`, `Badge` (`Editor/EnhancedInputDock.cs:184-205`) — leftovers from before `DockUi`.
- Runtime: `InputPlayer._readSilenced` (`Runtime/InputPlayer.cs:358`), `InputSource.InputMapActionName` (`Resources/InputSource.cs:245`).
- Public members with no caller and no test: `InputPlayer.GetOrientation`, `InputPlayer.LastDelta`, `InputProfile.SettingNames`,
  `TouchLayout.LoadJson`, `EnhancedInputConfig.FindControlScheme`, `FindTouchLayout`, `CalibrationWizard.CorrectedHistoryView`,
  `InputScopeView.AddToolbarItem`, `EnhancedInputAction.OnCanceled`. Some are deliberate public API (keep and add a
  test) — decide per item; the config `Find…` helpers pair with the unused settings above.

Superseded types (14: 6 modifiers, 8 triggers incl. Combo) are not dead: they load old saves. Worth planning a
1.0 cut-off where saves are migrated and they go. (Later removed before any release, with no migration: see the
changelog's *Removed* section.)

## 3. The same job implemented several times

| Family | Copies | Suggestion |
|---|---|---|
| Number formatting `F(…)` | 15 private copies with 5 formats (`0.###`, `0.000`, `0.00`, `0.0000`, …) across `Diagnostics/*`, `Editor/EnhancedInputDock.Timeline.cs`; plus `V(…)` ×5, `Signed`, `Percent` ×2 | One `Fmt` helper (`Fmt.Num(v, digits)`, `Fmt.Vec(v)`, `Fmt.Percent`), invariant culture in one place. |
| Two UI kits | `Editor/Ui/DockUi` (editor) and `Diagnostics/DiagnosticsUi` + `DiagnosticsPalette` (runtime) both provide `Px`, `Box`, `Gap`, `Spacer`, `Card`/text roles | Justified split (diagnostics run in a game), but `DockUi` could build on `DiagnosticsPalette` so colours and sizes come from one source. |
| Styling passes | `CalibrationWizard` and `InputScopeView` each have `ApplyPalette`, `StyleTree`, `Style`, `EnsureLayout` | One `DiagnosticsUi.StyleTree(root, palette)`. |
| Dock vs DockUi | `EnhancedInputDock.Icon`, `EditorColor`, `Heading` duplicate `DockUi.Icon`, `EditorColor`, `Heading` | Use `_ui.…`; delete the dock's copies (plus the dead ones in §2). |
| Search-list helpers | `PickSelectedOrFirst`, `IsChoice`, `FirstChoice` copied between `Editor/EnhancedInputDock.InputPicker.cs` and `Editor/TypeListPicker.cs` | Have the input picker use `TypeListPicker`'s tree helpers (or a shared static). |
| Cycle searches | Same depth-first walk 4× (`ConditionGraph.FindCycle`, `BranchModifier.FindCycle`, `InputSource.FindPartCycle`, `InputSequence.FindNestedCycle`) and `WouldCycle` 3× | One generic `ResourceGraph.FindCycle<T>(root, childrenOf)`; each type supplies its children. |
| "Strongest" | `InputPlayer.Strongest` and `CombineModifier.Stronger` (identical); `InputProfilerView.Strongest` and `InputPipelineView` repeat a "strongest firing binding" loop | One static for the float rule; one for picking the strongest traced binding. |
| Name/id helpers | `Snake` ×2 (`InputDeviceLayout`, `InputPrompts`), `Spaced` ×2 (`EnhancedInputDock.Devices`, `InputControlCatalog`), `Friendly` ×2, `ButtonName`/`AxisName` ×2 (`DeviceProfile`, `InputCapture`) | A `Names` utility. |
| Identity block | `Name`/`Id`/`FormerIds`/`Matches` copied between `EnhancedInputAction` and `EnhancedInputMappingContext` (and partly `EnhancedInputConfig`, `InputBindingLayout`) | Move to the shared `EnhancedInputResource` base (exists, nearly empty). |
| Save dialogs | The same `EditorFileDialog` set-up 3× (`EnhancedInputDock.cs:901`, `EnhancedInputDock.Tools.cs:240, 329, 517`) | One `SaveDialog(title, file, filter, onPicked)`. |
| Macro undo snapshot | Nodes/Links/ValueLinks do/undo block in `SequenceWorkspace.cs:630` and `SequenceWorkspace.Actions.cs:813` | One `AddSequenceUndo(u, sequence, nodes, links, values)`. |
| Macro step boilerplate | `ReadsOtherActions`/`CollectActions`/`CollectInputs` identical in `PressNode` and `MotionNode` (and almost in `TriggerNode`) | A base `InputStepNode` (Source/Input/Action) for the three. |

### Status of §3

Done on `fix/health-audit`, behaviour unchanged, each batch built, tested and reviewed:

- **Number formatting**: `Diagnostics/Fmt.cs`, with named formats (`Brief` "0.###", `Brief2`, `Brief1`, `Fixed2/3/4`)
  used at every former `F`/`V`/`Percent` site; invariant culture in one place. JSON `V(...)` helpers in
  `DiagnosticsReport`/`InputProfiler` build arrays, not text, and stay.
- **Name helpers**: `Runtime/NameStyle.cs` (`Snake`, `SnakeSeparateNumbers`, `TitleWords`, `SentenceWords`). The copies
  were not identical, so each difference is a named method. Not merged, because they share a name but not a job:
  `Friendly` ×2 (`ConditionGraph` strips a "Condition" suffix; the inspector maps three asset classes to nouns) and
  `ButtonName`/`AxisName` ×2 (`DeviceProfile` looks up user-set names; `InputCapture` gives the enum name or "button N").
- **Strongest**: `ActionValue.StrongerPerComponent`; the deciding binding is `ProfiledAction.DecidingBinding()`
  (`InputPipelineView.Deciding` forwards to it).
- **Cycle searches**: `Runtime/ResourceGraph.cs` (`FindCycle`, `Reaches`, `WouldCycle`, by identity).
- **Dock vs DockUi**: the dock's `Icon`, `EditorColor`, `Accent`, `Heading` removed; `DimColor` stays (raw theme
  colour, unlike `DockUi.Muted`).
- **Picker helpers**: `Editor/Ui/TreeChoices.cs`, parameterised by the metadata type each list uses.
- **Save dialogs**: one `SaveDialog(...)` for New context/action, report, calibration, capture and layout export.
  Open-file dialogs are a different job and stay.
- **Macro undo snapshot**: `SequenceWorkspace.AddSequenceUndo`. The modifier-removal and recording undo blocks set
  different lists and stay.
- **Styling passes**: `DiagnosticsUi.StyleTree` and `ClearStaleLayout`. `ApplyPalette`, the screen-specific `Style`
  roles and the rebuild half of `EnsureLayout` differ per screen and stay.
- **Identity block**: `EnhancedInputResource.FallbackName` and `MatchesIdentity`. The exported `Name`/`Id`/`FormerIds`
  stay on each type: Godot lists a base script's exported properties *after* the derived type's, so moving them would
  reorder the Inspector and every re-saved file. Config (no name fallback, no former ids) and `InputBindingLayout`
  (computed name, different matching) keep their own.
- **Macro step boilerplate**: abstract `Sequences/InputStepNode.cs` (what a step reads, the Input/Action hide rule)
  for press, motion and trigger steps; their exported `Source`/`Input`/`Action` stay on each node for the same reason.
- **Not done**: making `DockUi` build on `DiagnosticsPalette` (the split is justified, above).

Found while reviewing, not fixed (outside this refactor): after a C# assembly reload the dock's `_ui` is null, and
`Refresh` throws (`Revalidate` already did before this work; dock helpers now reach `_ui` sooner).

Thin facades are **not** duplication and should stay: `action.WasPressed()` etc. (`EnhancedInputAction.Shortcuts.cs`)
over `InputPlayer`, `InputFrameView`, and `SourceKey.ForX` beside `InputSource.ForX` (key vs resource).

## 4. Size hotspots

Files over 1,000 lines, each mixing several jobs: `SequenceWorkspace.Actions.cs` (1,635), `InputScopeView.cs` (1,602),
`CalibrationWizard.cs` (1,592), `EnhancedInputDock.Layouts.cs` (1,589), `BindingValidator.cs` (1,122),
`EnhancedInputDock.cs` (1,121), `InputBindingLayout.cs` (1,069), `SequenceWorkspace.cs` (1,033). Natural splits:
the validator by rule family (contexts, actions, sequences, structured, cycles); `InputBindingLayout` into resolve /
edit / validate / migrate partials; the wizard's UI from its measurement logic.

## 5. Project hygiene

- **CI**: tests run on Windows, Linux and macOS for PRs; `main` has no required checks, so a red PR can be merged.
  Make the three test jobs required.
- **Build**: the test project builds only in Debug (it uses editor-only types such as `LayoutSnapshot`); moving
  those few types out of `#if TOOLS` would let Release CI catch runtime-only compile errors.
- **Engine pin**: Godot 4.8 stable: `Godot.NET.Sdk` 4.8.0 and the 2dog 4.8.0.233 packages for the tests (done in 1.0.0-alpha.3).
- `Dummy.tscn` is the project's main scene only so the project runs; harmless, but say so in it or the README.
- Editor code (`Editor/*`, ~14k lines) is excluded from coverage and has no automated tests; the recent UI fixes
  were verified only by hand.

## Suggested order

1. §1 (one clash, three settings that do nothing, one disagreement) — small, user-visible.
2. §2 dead code — minutes.
3. §3 `Fmt`, dock helpers, picker helpers, cycle search — mechanical, low risk.
4. §3 identity base, step-node base — touch serialized types: keep property names so saves still load.
5. §4 splits and §5 CI/build when convenient.
