# Rebinding

> [!NOTE]
> The code below uses the player API on main. For PR #23, see
> [User rebinding and profiles](users-features.md#build-a-controls-menu).

Players can change which input drives a binding. The binding resources are never modified: each
player has an `InputProfile` that replaces the source of chosen bindings, so defaults stay intact
and a profile can be reset or swapped at any time.

## 1. Make bindings rebindable

Give a binding a **rebind id** (Inspector: *Rebinding* group on the `ActionBinding`):

| Field | Meaning |
|---|---|
| `RebindId` | Stable id, e.g. `jump_key`. Empty means the binding is fixed. |
| `RebindDisplayName` | Name for your menu (falls back to the action's display name). |
| `RebindCategory` | Group, e.g. *Keyboard*, *Gamepad*, *Combat*. |
| `RebindFormerIds` | Ids this binding used to have, so old saved profiles still apply after a rename. |

Bindings that share an id are rebound together — across contexts too. In the demo, Jump and Dash
both use Space and share `jump_key`; Pause (gameplay context) and Resume (menu context) share
`pause_key`.

In code:

# [C#](#tab/csharp)

```csharp
gameplay.Add(jump, InputSource.ForKey(Key.Space), new PressedTrigger()).Rebindable("jump_key", "Jump", "Keyboard");
gameplay.Add(jump, InputSource.ForJoyButton(JoyButton.A), new PressedTrigger()).Rebindable("jump_pad", "Jump", "Gamepad");
```

# [GDScript](#tab/gdscript)

Set the two bindings' rebind IDs to `jump_key` and `jump_pad` in the Inspector. Set the display name to Jump and the categories to Keyboard and Gamepad.

---

For a "secondary key" slot, add a second binding whose source has kind *None*: it does nothing until
the player binds it.

## 2. List the slots

# [C#](#tab/csharp)

```csharp
player.RegisterRebindContext(gameplay);   // list it even while a menu context is on top or it is inactive
foreach (RebindSlot slot in player.GetRebindSlots())
    GD.Print($"{slot.Category} {slot.DisplayName}: {slot.CurrentSource?.Describe() ?? "—"} {(slot.IsOverridden ? "*" : "")}");
```

# [GDScript](#tab/gdscript)

In the PR #23 preview:

```gdscript
user.rebinding.register_context(gameplay)
var slots := user.rebinding.get_slots()
```

---

A slot has its id, display name, category, action, default source, current source, whether it is
overridden, and every binding (with its context) that shares the id. Slots come from the active
contexts (by priority) and the registered ones.

## 3. Rebind

# [C#](#tab/csharp)

```csharp
RebindResult r = player.Rebind("jump_key", InputSource.ForKey(Key.J), RebindConflictPolicy.Swap);
player.ClearRebind("jump_pad");      // no source
player.ResetRebind("jump_key");      // back to the default
player.ResetAllRebinds();
```

# [GDScript](#tab/gdscript)

Use the PR #23 user's `rebind`, `clear`, `reset` and `reset_all` methods. `rebind` takes the slot ID, a source resource or input path, the conflict policy value, and the scope value.

---

Changes apply from the next tick, to every binding with the id. If the slot's input is held at that
moment, its action is canceled (`EndReason` `BindingChanged`, no release), and half-done holds or
smoothing on that binding start over. Assigning the default source removes the override, so profiles
only store what differs.

### Conflicts

Before changing anything, `Rebind` looks for other bindings whose current source reads any of the
same input channels (`player.FindConflicts` does the same without changing anything). Opposite
halves of one joypad axis do not conflict.

| `ConflictScope` | Looks in |
|---|---|
| `SameContext` (default) | contexts that contain the slot |
| `AllContexts` | every active or registered context |

| `RebindConflictPolicy` | Effect |
|---|---|
| `Allow` (default) | rebind; conflicts are reported in `RebindResult.Conflicts` |
| `Reject` | do nothing if there is any conflict |
| `Swap` | rebind; the first conflicting rebindable slot gets this slot's old source |
| `ClearOthers` | rebind; conflicting rebindable slots are cleared |

Fixed bindings are reported but never changed.

## 4. Capture the next press

# [C#](#tab/csharp)

```csharp
player.StartCapture("jump_key", new CaptureOptions
{
    ConflictPolicy = RebindConflictPolicy.Swap,
    Joypad = false,               // keyboard and mouse only for this slot
});
player.RebindCaptured += (id, source) => GD.Print($"{id} = {source.Describe()}");
player.RebindCaptureCanceled += id => GD.Print("canceled");
player.RebindCompleted += result => UpdateMenu(result);   // C# event with the full result
```

# [GDScript](#tab/gdscript)

In PR #23, use `-1` for the whole binding. The capture dictionary controls
device filtering and axis threshold. Handle the result through the feature
object's signals.

```gdscript
user.rebinding.RebindCaptured.connect(func(id, source): update_menu(id, source))
user.rebinding.RebindCaptureCanceled.connect(func(id): show_canceled(id))
user.rebinding.start_capture("jump_key", {"joypad": false}, -1)
```

---

The next press the player receives becomes the slot's source: a key (physical position by default),
a mouse button or wheel notch, a joypad button, or a joypad axis pushed past `AxisThreshold` (bound as
the half axis in that direction). Escape cancels (`CancelKeys`, `CancelJoyButtons`). Joypad input is
bound to any of the player's joypads unless `AnyJoypad` is off.

The captured press never reaches an action, and the autoload marks it **handled** so the focused
button does not also react to it — the only time the plugin marks an event handled. Releases,
mouse motion and other input pass through as usual. `InputSource.FromEvent(event)` gives the same
conversion if you capture input yourself.

## 5. Save and load

# [C#](#tab/csharp)

```csharp
player.LoadProfile();          // user://input/<ProfileId>.json, if it exists
player.BindingsChanged += () => player.SaveProfile();
```

# [GDScript](#tab/gdscript)

In the PR #23 preview:

```gdscript
user.profiles.load("")
user.rebinding.BindingsChanged.connect(func(): user.profiles.save(""))
```

---

`SaveProfile(path)` / `LoadProfile(path)` accept any path; `InputProfile.ToJson()` /
`InputProfile.FromJson(text, warnings)` work with strings (cloud saves, settings files). A file
looks like this:

```json
{
  "format": 1,
  "name": "default",
  "overrides": [
    { "id": "jump_key", "source": { "kind": "Key", "key": "J", "keyMatch": "Physical" } },
    { "id": "jump_pad", "source": { "kind": "None" } }
  ],
  "layout": "southpaw"
}
```

- Enum values are stored by name.
- Entries for ids no current binding uses are kept (their contexts may not be loaded yet).
- An entry saved under one of a binding's `RebindFormerIds` moves to its current id.
- Malformed entries are skipped with a warning; a file with a newer `format` is refused and the
  current profile kept.
- `layout` is the [binding layout](layouts.md) the player chose with `player.SetLayout` (`""`: the base
  bindings; left out when they never chose one). A player given the profile switches to it once its
  configuration has that layout, and a preset that names one switches to it too.
- Profiles are plain JSON, never Godot resources, so loading one cannot run code.

Each player has its own profile (`player.Profile`, never null). Assign a different `InputProfile`
to switch presets.

## 6. More capture options

| `CaptureOptions` | Effect |
|---|---|
| `ExcludedKeys`, `ExcludedJoyButtons` | inputs that never bind (keys the menu uses); pressing them does nothing |
| `Filter` | a function that accepts or ignores each captured source (e.g. "triggers only") |
| `WaitForRelease` (on) | inputs already held — and sticks off-centre — when the capture starts are ignored until released, so the button that opened the prompt is not captured |
| `AllowChords` | holding Ctrl and pressing S binds "Ctrl + S"; a modifier released alone binds itself |
| `TimeoutSeconds` | give up after this long without a usable press (counted in ticks); `LastCaptureTimedOut` tells a timeout from a cancel |

A slot whose mappings are all limited to some controllers (`ActionBinding.Controllers`: a PlayStation slot) takes
only those pads' input: another make's press is ignored, and keys and mouse are taken as usual.

## Composite parts

A slot whose source is made of parts — four movement keys, a two-key axis, "Ctrl + S" — can be
rebound one part at a time, keeping the others:

# [C#](#tab/csharp)

```csharp
player.RebindPart("move", part: 0, InputSource.ForKey(Key.I));   // up of keys:w/s/a/d
player.StartCapture("move", part: 2);                              // capture "left"
```

# [GDScript](#tab/gdscript)

In the PR #23 preview, use `user.rebinding.rebind_part` for a known source. Use `user.rebinding.start_capture("move", null, 2)` to capture the left part.

---

`InputSource.GetParts()` lists the parts in order (for a four-key source: up, down, left, right);
`CapturePart` reports the part being captured. To label them in a menu, `CompoundLayout.Of(source)` names each
part (`Slots[i].Name`: "−X (left)") and where the source keeps it (`Stored`).

## Named profiles and presets

Each player can keep several profiles — "default", "left-handed", "couch" — in
`ProfileFolder` (`user://input/<ProfileId>/`):

# [C#](#tab/csharp)

```csharp
player.SaveProfileAs("left-handed");
List<string> names = player.ListProfiles();
player.LoadProfileNamed("left-handed");
player.DeleteProfile("couch");

player.ExportProfile("user://shared/my_layout.json");            // share it
player.ImportPreset("res://input/presets/southpaw.json");         // apply on top of the current one
player.ImportPreset("res://input/presets/southpaw.json", replace: true);
player.GetPresets();                                               // the config's ProfilePresets, by name: ["southpaw", …]
player.ApplyPreset("southpaw");                                    // one of them by name (or any preset by path)
```

# [GDScript](#tab/gdscript)

In the PR #23 preview:

```gdscript
user.profiles.save_as("left-handed")
var names := user.profiles.list()
user.profiles.load_named("left-handed")
user.profiles.delete("couch")
user.profiles.export("user://shared/my_layout.json")
user.profiles.import_preset("res://input/presets/southpaw.json", false)
```

---

Profiles hold player settings as well as rebinding choices ([modes and accessibility](modes-and-accessibility.md)).
Several changes made inside `player.Profile.Batch(() => { … })` raise `BindingsChanged` once.

Files are written to a temporary file first and then moved over the old one, so a crash or power
loss mid-save leaves the previous profile intact. Entries that cannot be read (an unknown source, say) are
skipped with a warning instead of failing the whole load; a file in a newer format version is refused.
