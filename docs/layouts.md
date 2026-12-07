# Binding layouts

> [!NOTE]
> The code below uses the player API on main. For PR #23, see
> [Resolving bindings through a user](users-features.md#build-a-controls-menu).

A binding layout is an alternate set of bindings for the same actions: *Southpaw*, *Bumper jumper*,
*One-handed*, a junior layout with holds turned into toggles. Gameplay code does not change: it reads
`jump` and `move` whatever the layout. A player picks a layout; the contexts stay active and their
bindings are resolved through it.

A layout stores only what it changes. Everything else is inherited from its parent layout, or from the
bindings themselves (the *base*, the default layout, which needs no resource). Edit a base binding, and
every layout that does not override that property gets the change.

| | Changes | Chosen by |
|---|---|---|
| Binding layout | any binding's input, modifiers, triggers, glyph, modes, controllers, rebind slot; bindings on or off, or added; the actions' own modifiers, triggers, events and accumulation | the game or the player (`player.SetLayout`) |
| [Rebinding](rebinding.md) | the input of rebindable bindings, one at a time | the player, saved in their profile |
| [Input mode](modes-and-accessibility.md) | which bindings are used (by their groups) | the device in use, or the player |

The three combine: a player's rebind applies on top of their layout, and a layout can move a binding to
other input modes.

## What a layout can change

Each property is overridden on its own, so a layout that only moves Jump to a bumper inherits Jump's
modifiers, triggers and everything else.

| Binding property | |
|---|---|
| Input | what it reads |
| Modifiers | its modifier chain (an empty chain that is overridden differs from one that is inherited) |
| Triggers | its triggers, macros included (a macro is copied whole on its first edit in the layout) |
| On / off | a disabled binding is not used in the layout; it stays in the base and in other layouts |
| Glyph | the glyph its prompts show |
| Modes | the input modes it belongs to (its groups) |
| Controllers | the controllers it works on |
| Rebind ID | the slot players rebind it by: give the layout a slot of its own to keep its players' rebinds apart from the base's |

A layout can also **add** a binding that exists only in it (and the layouts inheriting from it). Deleting
an added binding and disabling an inherited one are different operations; neither ever touches the
context.

| Action setting | |
|---|---|
| Modifiers, triggers, events | the action's own, after its bindings add up: a hold that becomes a toggle in an accessibility layout |
| Accumulation | whether its bindings' values take the strongest or are summed |

What the action *is* (its id, value kind, evaluation) is the same in every layout.

## In the editor

The **Layout** picker in the dock's top bar is the layout you edit. Mappings, Actions & Layouts and Graph
all show and edit it; it never changes the layout a running game uses.

- **+ Layout** opens *Create Input Layout*: a name, an id, and whether it **inherits** from the base or
  another layout (it follows its parent and stores only its own changes) or **duplicates** one (an
  independent sibling with a copy of that layout's own changes).
- The menu beside the picker renames, duplicates, resets, imports, exports and deletes the layout.
  *Separate shared binding ids* gives bindings of one context that share an id (two actions on one rebind
  slot, saved by an earlier version) ids of their own; every override that applied to both is copied, so
  nothing plays differently, and each can then be changed alone. New overrides never pin an id another binding
  of the context goes by.
  *Compare with parent* lists every change the layout makes, one row per property, with its parent's value
  next to the layout's; double-click a row to open its action.
- **Actions & Layouts** is a matrix: every action, with its input in the base and in each layout,
  coloured by what the layout does. *Changed only* hides the rest; the device filter shows one kind of
  input. Click a cell for the action in that layout: a card for the action itself (accumulation, its own
  modifiers, triggers and events) and one per binding (input, glyph, modes, controllers, rebind ID, on /
  off, override modifiers or triggers, reset), and *Add binding in …*.
- **Mappings** shows the layout's input on each row with a tag, and the inspector shows the same layout
  card above the base fields.
- **Graph** draws the action in the layout. Outlines say what the layout does: grey inherited, blue
  overridden, green added, dimmed disabled, red an invalid override (with the problem under the node).
  Edits go to the layout (copied on the first edit, so the base's resources are never changed).
  Right-click a binding for *Change input*, *Override entire binding*, *View inherited binding*, *Reset to
  inherited*, *Disable*, *Copy to another layout* and *Delete local binding*. *Changed only* hides the
  bindings the layout leaves alone, and the button on the action node switches layouts.
- **Problems** lists layout issues; the **Profiler** runs the editing layout (or one you choose).

Everything is undoable and saved into the config.

## In code

Layouts belong to the config (`EnhancedInputConfig.Layouts`). An override belongs to one context and one
binding id (`ActionBinding.Id`, given automatically the first time a layout overrides a binding): a binding
resource that several contexts hold is overridden in each context on its own, and changing it in one never
changes another. To change several contexts, edit each. To share a player's rebind across them, give the
bindings the same rebind ID.

# [C#](#tab/csharp)

```csharp
var southpaw = new InputBindingLayout { Id = "southpaw", DisplayName = "Southpaw" };
southpaw.SetSource(gameplay, moveStick, InputSource.ForJoyAxis(JoyAxis.RightX));   // and the others: SetModifiers, SetTriggers,
southpaw.SetEnabled(gameplay, sprintClick, false);                                 // SetGlyph, SetGroups, SetControllers, SetRebindId
southpaw.AddBinding(gameplay, ActionBinding.Create(sprint, InputSource.ForJoyButton(JoyButton.LeftShoulder)));
var junior = new InputBindingLayout { Id = "junior", Parent = southpaw };
junior.SetActionTriggers(charge, new InputTrigger[] { new ToggleTrigger() });       // SetActionModifiers, SetActionEvents, SetActionAccumulation
config.Layouts.Add(southpaw);
config.Layouts.Add(junior);
```

# [GDScript](#tab/gdscript)

Create a Southpaw layout resource in the dock and override the stick source. Disable the sprint-click binding and add a shoulder-button binding in the same context. Create a Junior layout with Southpaw as its parent, add the Toggle trigger override for Charge, and register both layouts in the config. GDScript selects these resources by ID.

---

If a binding shares an ID with another binding in its context, call
`InputBindingLayout.PinId(context, binding, affectedLayouts)` before editing it. Include the layouts
of every config that uses the context. The method copies applicable overrides to the new ID so other
layouts keep their behavior. For a batch repair, call `InputBindingLayout.SeparateSharedIds(config, otherLayouts)`.
Pass an empty sequence when only that config uses the contexts. Editing or repairing a shared ID without
the required scope throws before changing the binding.

`Reset(context, binding, fields)`, `ResetAction(action, fields)` and `ResetAll()` inherit again;
`Resolve(context, binding)` and `ResolveAction(action)` say what a layout makes of something and where each
property comes from.

# [C#](#tab/csharp)

```csharp
player.SetLayout("southpaw");      // by id or display name; false when there is none
player.ResetLayout();              // the base bindings
player.LayoutChanged += id => SaveSetting("layout", id);
```

# [GDScript](#tab/gdscript)

```gdscript
EnhancedInput.set_layout("southpaw")
# Return to the base bindings:
EnhancedInput.set_layout("")
```

---

The layout a player chooses is kept in their profile (`player.Profile.Layout`) and saved with their rebinds
(`player.SaveProfile()`; see [Rebinding](rebinding.md#5-save-and-load)). Loading the profile, or giving it
to the player, switches back to it once the configuration has that layout.

Switching compiles the bindings once, before the next tick. A binding whose input, modifiers and triggers
are the same in both layouts keeps its state (a hold under way goes on); one that changed starts afresh and
ends as `InputEndReason.LayoutChanged`. Prompts, rebind slots, conflicts and modes all follow the layout:
`player.GetBindings(context)`, `ResolveBinding`, `GetEffectiveRebindId`, `GetEffectiveGroups`,
`GetEffectiveControllers` and `GetEffectiveActionSettings` give what the player's layout makes of them.

What a binding reads, in order: the player's own rebind, then the nearest layout that overrides it, then
the binding.

GDScript: `EnhancedInput.set_layout("southpaw")`, `get_layout()` ([GDScript](gdscript.md)).

## Validation

`InputBindingLayout.Validate(config)` (and the dock's Problems tab) reports:

- layouts without an id, or two with the same id;
- a layout that inherits from itself, or from a layout outside the config;
- overrides of a context, binding or action that no longer exists;
- an added binding without an action;
- a binding the layout leaves with no input (and no macro to fire it);
- a rebind slot the layout gives a binding when another action's binding uses it;
- two bindings of a context with the same id (a layout overriding one would change both).

## Limits

A macro (or any nested resource: a condition tree, a branch modifier) is overridden whole: its first edit in
a layout copies it, and from then on the layout has its own. Single steps of a macro are not inherited one
by one.
