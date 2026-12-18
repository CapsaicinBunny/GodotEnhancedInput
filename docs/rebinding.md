# Rebinding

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

Bindings that share an id are rebound together, including bindings in separate contexts.
For example, give the Pause binding in Gameplay and the Resume binding in Pause Menu
the same `pause_key` ID to change both through one settings entry.

Set the Space binding's rebind ID to `jump_key` and the gamepad A binding's to `jump_pad`. Use Jump as both display names, with Keyboard and Gamepad as their respective categories. Apply a Pressed trigger to each binding. In C#, `ActionBinding.Rebindable(id, displayName, category)` sets those slot fields.

For a "secondary key" slot, add a second binding whose source has kind *None*: it does nothing until
the player binds it.

## 2. List the slots

A [`RebindSlot`](xref:GodotEnhancedInput.RebindSlot) supplies the slot ID,
display information, and the default and current sources for a controls menu.

Use the `Rebinding` feature on the user whose bindings you want to edit.

# [C#](#tab/csharp)

```csharp
user.Rebinding.RegisterContext(gameplay);
var slots = user.Rebinding.GetSlots();
```

# [GDScript](#tab/gdscript)

```gdscript
user.rebinding.register_context(gameplay)
var slots: Array = user.rebinding.get_slots()
```

---

A slot has its id, display name, category, action, default source, current source, whether it is
overridden, and every binding (with its context) that shares the id. Slots come from the active
contexts (by priority) and the registered ones.

## 3. Rebind

Both examples rebind in the same context scope and swap the first conflicting slot. GDScript passes the same choices as named values of the `GEI` class (`addons/godot_enhanced_input/Scripting/gei.gd`), which lists every enum the GDScript API takes or returns.

# [C#](#tab/csharp)

```csharp
var result = user.Rebinding.Rebind("jump_key", InputSource.ForKey(Key.J),
    RebindConflictPolicy.Swap, ConflictScope.SameContext);
user.Rebinding.Clear("jump_pad");
user.Rebinding.Reset("jump_key");
user.Rebinding.ResetAll();
```

# [GDScript](#tab/gdscript)

```gdscript
var result: Dictionary = user.rebinding.rebind("jump_key", "key:j", GEI.ConflictPolicy.SWAP, GEI.ConflictScope.SAME_CONTEXT)
user.rebinding.clear("jump_pad")
user.rebinding.reset("jump_key")
user.rebinding.reset_all()
```

---

Changes apply from the next tick, to every binding with the id. If the slot's input is held at that
moment, its action is canceled (`EndReason` `BindingChanged`, no release), and half-done holds or
smoothing on that binding start over. Assigning the default source removes the override, so profiles
only store what differs.

### Conflicts

A [`RebindConflict`](xref:GodotEnhancedInput.RebindConflict) identifies the
binding and context that already use the requested source.

Before changing anything, `Rebind` (and `RebindPart`, and a capture) looks for other bindings whose current
source conflicts with the new one (`user.Rebinding.FindConflicts` does the same without changing anything). Two
sources conflict when they are the same input, or when one press fires both. A chord ("Ctrl + S",
`CompositeMode.WithModifiers`) is its main input, its last part, held with its modifiers, the other parts:

| Bound | Given | Conflict | Why |
|---|---|---|---|
| Ctrl | Ctrl + S | no | Ctrl is only the chord's modifier; pressing S with Ctrl held is another press |
| Ctrl + S | Shift + S | no | the modifiers differ: neither press fires the other |
| S | Ctrl + S | yes | in one context every binding whose inputs are held fires, so Ctrl + S fires S too |
| Ctrl + S | Ctrl + Shift + S | yes | Ctrl + Shift + S fires Ctrl + S too |
| Ctrl + Shift | Shift + Ctrl | yes | the same keys in another order |
| W/S/A/D | Ctrl + S | yes | a composite conflicts where one of its parts does |

Plain sources conflict when they read one of the same input channels; opposite halves of one joypad axis do not.

A rebind conflict says whether one press would fire two slots; it does not say which actions are active together
at run time. In one context every binding whose inputs are held is evaluated, and nothing suppresses one binding
because a chord fired: with Ctrl + S held, an action bound to Ctrl alone is active too (Ctrl is held), as are the
chord's action and an action bound to S alone. So "Ctrl" and "Ctrl + S" are no rebind conflict, yet both actions
run while the chord is held; give the Ctrl action a condition (or put it in another context) when that matters.

Across contexts, an action that consumes its input (`ConsumeInput`) in a higher-priority context takes the input a
binding of it is using, only while it uses it ([consumption](concepts.md)): Ctrl + S there takes Ctrl and S from the
contexts below while both are held, and leaves Ctrl alone and S alone to them. `AllContexts` reports what the table
says, not what consumption takes at run time.

| `ConflictScope` | Looks in |
|---|---|
| `SameContext` (default) | contexts that contain the slot |
| `AllContexts` | every active or registered context |

| `RebindConflictPolicy` | Effect |
|---|---|
| `Reject` (default) | do nothing if there is any conflict; the conflicts are reported in `RebindResult.Conflicts` |
| `Allow` | rebind; conflicts are reported in `RebindResult.Conflicts` and both slots keep the source |
| `Swap` | rebind; the first conflicting rebindable slot gets this slot's old source |
| `ClearOthers` | rebind; conflicting rebindable slots are cleared |

Fixed bindings are reported but never changed.

## 4. Capture the next press

Capture the whole slot with keyboard and mouse enabled and joypad input disabled. `BeginCapture` returns the
capture's own handle, a `RebindCapture`: connect to it rather than to the user, so a menu reacts only to the
capture it began.

# [C#](#tab/csharp)

```csharp
var capture = user.Rebinding.BeginCapture("jump_key", new CaptureOptions { Joypad = false, TimeoutSeconds = 5 });
capture.Completed += source => UpdateMenu(capture.Id, source);
capture.Canceled += reason => ShowCanceled(capture.Id, reason);   // Canceled, TimedOut or Replaced
```

# [GDScript](#tab/gdscript)

```gdscript
var capture = user.rebinding.begin_capture("jump_key", {"joypad": false, "timeout_seconds": 5.0}, -1)
capture.Completed.connect(func(source): update_menu(capture.get_id(), source))
capture.Canceled.connect(func(reason): show_canceled(capture.get_id(), reason))   # GEI.RebindCaptureStatus.TIMED_OUT, ...
```

---

The handle says how the capture stands (`Status`: waiting, captured, canceled, timed out, or replaced when another
capture began on the same user), what it captured (`Source`, a copy) and what the rebind did (`Result`: applied or
refused by the conflict policy, and the conflicts). `Elapsed` and `Remaining` drive a countdown. `Cancel()` ends it
and is false once it has ended, so it never cancels another screen's capture. One capture runs per user at a time.
The user's `RebindCaptured` and `RebindCaptureCanceled` signals still report every capture, for code that watches
all of them.

A capture that ends without a press says how, on both its handle's `Canceled(reason)` and the user's
`RebindCaptureCanceled(rebindId, reason)`: the `RebindCaptureStatus` it ended with (`GEI.RebindCaptureStatus` in
GDScript), the same value its handle's `Status` reads. Each way of ending maps onto one status:

| Ended by | Status |
|---|---|
| a cancel key or button (`CancelKeys`, `CancelJoyButtons`) | `Canceled` |
| `Cancel()` on its handle, or `ForceCancelCapture()` | `Canceled` |
| the rebinding session it ran in ending (commit, cancel, the profile replaced) | `Canceled` |
| its user closing (only the handle's `Canceled` is raised: the user is closing) | `Canceled` |
| its `TimeoutSeconds` running out | `TimedOut` |
| another capture beginning on the same user | `Replaced` |

A listener that must tell the `Canceled` ways apart knows which it started itself (a cancel key it set, a `Cancel()`
it called, a session it ended).
Everything a listener reads is final before any of these signals: the capture is over (`CurrentCapture` is null) and
the handle's `Status` reads how it ended. Likewise when a press is captured: the slot, the handle's `Status`, `Source`
and `Result` are final before the user's `RebindCaptured`, then `RebindCompleted`, then the handle's `Completed`. `ForceCancelCapture()` ends whichever capture runs, for code that owns the whole user (a pause menu
closing every screen).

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
user.Profiles.Load();
user.Rebinding.BindingsChanged += () => user.Profiles.Save();
```

# [GDScript](#tab/gdscript)

```gdscript
user.profiles.load("")
user.rebinding.BindingsChanged.connect(func(): user.profiles.save(""))
```

---

`user.Profiles.Save(path)` / `user.Profiles.Load(path)` accept any path. `Save`, `SaveAs` and `Delete`
return Godot's `Error`; `Load`, `LoadNamed` and `ApplyPreset` return a `ProfileLoadStatus` (`Loaded`,
or why the current profile was kept: `Missing` on a first run, `Unreadable`, `NotAProfile`, `UnsupportedFormat`,
`InvalidName`), the same values in GDScript as integers. `InputProfile.ToJson()` /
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
- `layout` is the [binding layout](layouts.md) the player chose with `user.Layouts.Set` (`""`: the base
  bindings; left out when they never chose one). A player given the profile switches to it once its
  configuration has that layout, and a preset that names one switches to it too.
- Profiles are plain JSON, never Godot resources, so loading one cannot run code.

Each player has its own profile (`user.Profiles.Current`, never null). Assign a different `InputProfile`
to switch presets.

A profile owns its overrides. `SetOverride` stores a copy of the source it is given, and everything that hands one
out gives a copy: `TryGetOverride`, a slot's `CurrentSource`, `Layouts.Resolve`,
the sources of `FindConflicts` and of a `RebindResult`'s conflicts, and a prompt's `Source` (`Prompts.List`). Changing
one changes nothing until it is stored again with `SetOverride` or a rebind, which raises `Changed` and rebuilds the
bindings. A source the game authored (a binding's, a layout's) is handed out as it is: it is the game's own resource. Users that are given the same
`InputProfile` share its rebinds on purpose (one player on two users, a couch profile); give each user its own
profile otherwise.

## Settings screens: apply, undo, cancel

A settings screen usually lets the player try bindings, step back and leave without keeping anything.
`user.Rebinding.BeginSession(screen)` (GDScript `user.rebinding.begin_session(screen)`) opens an
`InputRebindSession` around the user's rebinds. Rebind as above while it is open, with rebinds, captures, clears
and resets. Each change applies at once, so the slots, conflicts and prompts on the screen show it, and each one is a step:

- `Undo()` takes back the latest change. A conflict swap or clear made by a policy goes with the rebind that caused
  it, and a capture is one step. A canceled capture is none.
- `Commit()` keeps the rebinds; save them as usual (`user.Profiles.Save()`).
- `Cancel()` puts back the rebinds the user had when the session began.
- `HasChanges`, `UndoCount` and `GetChangedSlots()` drive the screen's *Apply* and *Revert* buttons.

# [C#](#tab/csharp)

```csharp
public override void _Ready() => _session = user.Rebinding.BeginSession(this);   // closing the screen cancels it

private void OnApplyPressed()
{
    _session.Commit();
    user.Profiles.Save();
    QueueFree();
}

private void OnBackPressed() => QueueFree();   // leaves the tree: the session is canceled
```

# [GDScript](#tab/gdscript)

```gdscript
func _ready() -> void:
    session = user.rebinding.begin_session(self)   # closing the screen cancels it

func _on_apply_pressed() -> void:
    session.commit()
    user.profiles.save("")
    queue_free()

func _on_back_pressed() -> void:
    queue_free()   # leaves the tree: the session is canceled
```

---

A session covers the rebinds of the user's profile, not its settings or its [layout](layouts.md). Given a node, it is
canceled when that node leaves the tree, unless it was committed first; disposing it in C# cancels it too. It ends by
itself, keeping what was done, the moment the user closes or another profile replaces the user's (`Profiles.Load`,
`Profiles.Current = ...`). `Ended(committed)` is raised once when it ends, however it ends.

However it ends, a capture still waiting for a key is canceled first (`RebindCaptureCanceled` is raised, as
`Canceled`; on the handle alone when the user closes), so a key
pressed after *Back* or *Apply* changes nothing.

A user has one open session at a time (`user.Rebinding.Session`), and so does a profile: users who share one
`InputProfile` share its rebinds, so a session covers every change made to it, whoever makes it, and another user
cannot begin a session on it until that one ends. Beginning a second session throws in C# and returns null with an
error in GDScript. While `Undo()` or `Cancel()` puts rebinds back, the profile raises `Changed`; a handler of it that
calls `Undo()`, `Commit()` or `Cancel()` gets an `InvalidOperationException`.

The changes reach gameplay as they are made. Pause the game behind the screen, or push a menu context, if a
half-finished rebind must not drive the player.

## 6. More capture options

| `CaptureOptions` | Effect |
|---|---|
| `ExcludedKeys`, `ExcludedJoyButtons` | inputs that never bind (keys the menu uses); pressing them does nothing |
| `Filter` | a function that accepts or ignores each captured source (e.g. "triggers only") |
| `WaitForRelease` (on) | inputs already held — and sticks off-centre — when the capture starts are ignored until released, so the button that opened the prompt is not captured |
| `AllowChords` | modifier keys (Ctrl, Shift, Alt, Meta) wait for what they go with: holding Ctrl and pressing S (or clicking) binds "Ctrl + S" (or "Ctrl + click"), the modifiers in the order pressed; the first modifier released before that binds every modifier held then: one alone binds itself, Ctrl and Shift held bind "Ctrl + Shift", whichever is released first |
| `TimeoutSeconds` | give up after this long without a usable press (counted in ticks); the capture's `Status` (`TimedOut`) tells a timeout from a cancel |

A slot whose mappings are all limited to some controllers (`ActionBinding.Controllers`: a PlayStation slot) takes
only those pads' input: another make's press is ignored, and keys and mouse are taken as usual.

## Composite parts

A slot whose source is made of parts — four movement keys, a two-key axis, "Ctrl + S" — can be
rebound one part at a time, keeping the others:

Set the Up part to I without changing the other parts, then capture a new source for the Left part. GDScript passes the named values in `GEI`.

# [C#](#tab/csharp)

```csharp
user.Rebinding.RebindPart("move", 0, InputSource.ForKey(Key.I),
    RebindConflictPolicy.Allow, ConflictScope.SameContext);
var capture = user.Rebinding.BeginCapture("move", part: 2);
```

# [GDScript](#tab/gdscript)

```gdscript
user.rebinding.rebind_part("move", 0, "key:i", GEI.ConflictPolicy.ALLOW, GEI.ConflictScope.SAME_CONTEXT)
var capture: RebindCapture = user.rebinding.begin_capture("move", null, 2)
```

---

`InputSource.GetParts()` lists the parts in order (for a four-key source: up, down, left, right);
The capture handle's `Part` reports the part being captured. To label them in a menu, `CompoundLayout.Of(source)` names each
part (`Slots[i].Name`: "−X (left)") and where the source keeps it (`Stored`).

## Named profiles and presets

Each player can keep several profiles — "default", "left-handed", "couch" — in
`user.Profiles.Folder` (`user://input/<ProfileId>/`). A name cannot be blank or hold a folder separator or colon,
so `SaveAs`, `LoadNamed` and `Delete` stay in that folder; to read or write a file elsewhere, use `Load` or `Save`
with a path:

# [C#](#tab/csharp)

```csharp
user.Profiles.SaveAs("left-handed");
var names = user.Profiles.List();
user.Profiles.LoadNamed("left-handed");
user.Profiles.Delete("couch");
user.Profiles.Save("user://shared/my_layout.json");     // share or back up
user.Profiles.ApplyPreset("res://input/presets/southpaw.json", replace: false);
```

# [GDScript](#tab/gdscript)

```gdscript
user.profiles.save_as("left-handed")
var names: PackedStringArray = user.profiles.list()
user.profiles.load_named("left-handed")
user.profiles.delete("couch")
user.profiles.save("user://shared/my_layout.json")     # share or back up
user.profiles.apply_preset("res://input/presets/southpaw.json", false)
```

---

Profiles hold player settings as well as rebinding choices ([control schemes and accessibility](modes-and-accessibility.md)).
Several changes made inside `user.Profiles.Current.Batch(() => { … })` raise `BindingsChanged` once.

Files are written to a new temporary file first, checked, and then moved over the old one, so a save that fails (a
full disk, a crash mid-write) leaves the previous profile intact and returns an error. The file is not flushed to the
disk device, so a power loss right after a save is not covered. Saving over a file this version cannot read (one a later version
saved, or a damaged one) keeps it first, byte for byte, as `<file>.format<N>.bak` or `<file>.unreadable.bak` (then
`.2.bak` ... `.100.bak` for other content; the same content is kept once). If the backup cannot be written, or all 100
names hold other files, the save is refused and the file is left as it was. Backups are never deleted by the plugin.
The same holds for recordings, touch layouts and profiler traces. Entries that cannot be read (an unknown source, say) are
skipped with a warning instead of failing the whole load (an override id given twice keeps its last entry, also with a warning); a file in a newer format version is refused.
