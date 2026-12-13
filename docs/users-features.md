# Rebinding, profiles and diagnostics

Each feature
belongs to the user whose bindings, settings and devices it operates on.

## Build a controls menu

1. Mark the relevant bindings rebindable and give each setting a stable rebind ID.
2. List `user.Rebinding.GetSlots()` and show the current binding or
   `user.Prompts.Text(action)` alongside the action name.
3. Call `user.Rebinding.BeginCapture(slotId)`, keep the `RebindCapture` it returns and show the waiting state. Handle
   capture completion, cancellation and conflicts so the user can retry. For a
   direct assignment, call `Rebind` with your chosen conflict policy and scope.
4. Save the user's profile after confirming changes. Set a stable `ProfileId` when
   creating the user so you can load it again in a later session. Without one the id is made from the user's slot
   (`user.Profiles.IsIdPersistent` is false), and saving under it warns once. After a load,
   `user.Profiles.LastLoadStatus` says whether it loaded, found no file, could not read it, found something that is
   not a profile, found a newer format, or (for `LoadNamed`) was given a name no profile can have; `LastLoadWarnings`
   lists the entries it skipped.

# [C#](#tab/csharp)

```csharp
user.Profiles.Load();
var slots = user.Rebinding.GetSlots();
string jumpPrompt = user.Prompts.Text(jump);
// After confirming a successful edit:
Error saveResult = user.Profiles.Save();
```

# [GDScript](#tab/gdscript)

```gdscript
user.profiles.load("")
var slots := user.rebinding.get_slots()
var jump_prompt := user.prompts.text(jump)
# After confirming a successful edit:
var save_result := user.profiles.save("")
```

---

Layout overrides apply to a context and binding together. Pass both to
`user.Layouts.ResolveEffectiveBinding(binding, context)` (the binding as the user
reads it, rebind applied) or `user.Rebinding.GetEffectiveSource(binding, context)`
when showing effective bindings; `user.Layouts.ResolveBinding(binding, context)`
is the layout's binding before the user's rebinds. Use a shared rebind ID when the same setting should change bindings in
several contexts. See [binding layouts](layouts.md) for the resource model.

## Choose the feature for the job

| Task | User API |
|---|---|
| Choose a binding layout | `user.Layouts.Set(idOrName)`, `user.Layouts.UseBase()` |
| Set a user preference or accessibility option | `user.Settings.SetValue(name, value)`, `user.Settings.SetHoldToToggle(action, enabled)` |
| Show device-aware text and glyphs | `user.Prompts.Text(action)`, `user.Prompts.Icon(action)` |
| Save, load and export profiles | `user.Profiles.Save()`, `user.Profiles.Load()`, `user.Profiles.Export(path)` |
| Inspect live action state | `user.GetAllStates()`, `user.Diagnostics.DescribeState()` |
| Profile a problem | `user.Diagnostics.StartProfiling()`, `user.Diagnostics.StopProfiling()` |
| Record and replay input | `user.Recording.Start()`, `user.Recording.Stop()`, `user.Recording.StartReplay(recording)` |

GDScript exposes the same feature objects as snake_case properties and methods.
For example, `user.prompts.text(jump)` returns prompt text and
`user.profiles.save("")` saves to the default path. The demo's F3 overlay is an
`InputDebugOverlay` showing every user of its host ([overlay](prompts-and-debugging.md#overlay)).
